using System;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using Jundroo.Juicy.Widgets;
using UnityEngine;

namespace SimpleTranslation
{
    /// <summary>
    /// GravyMenu renders the config entry tagged with an AcceptableValueList as
    /// a Spinner (click = next value). With eight translation backends that is
    /// unusable, so this class opens <see cref="BackendMenu"/> when the Provider
    /// row is clicked.
    ///
    /// <b>No Harmony patches on GravyMenu.</b> Patching ConfigTab.AddEntry/Build
    /// (0.1.8-0.2.8) made the first open of the config page freeze for ~12s:
    /// the WarThunder stats page has the same freeze and whichever page is
    /// opened first pays it, i.e. it is a one-time global initialisation, not
    /// widget count. Polling avoids touching GravyMenu at all: once a second the
    /// visible GravyPanelScript is scanned for the row whose label is
    /// "翻译后端" (the gravy:label of the Provider entry), and clicks on that
    /// rect are polled in <see cref="Tick"/>.
    ///
    /// The native Spinner still receives the same click and advances by one;
    /// the value captured before opening the list is restored on the following
    /// frames so the picker always wins.
    /// </summary>
    internal static class GravyBackendPatch
    {
        private const string RowLabel = "翻译后端";

        private static Type _panelType;
        private static FieldInfo _visibleField;
        private static PropertyInfo _widgetProperty;
        private static MethodInfo _rebuildMethod;

        private static RectTransform _rowRect;
        private static Canvas _rowCanvas;
        private static object _panelInstance;

        private static string _providerBeforeClick;
        private static int _restoreFrames;

        private static bool _resolved;
        private static bool _gaveUp;
        private static int _attempts;
        private static float _nextTry;
        private static float _nextScan;

        internal static void Install(Harmony harmony)
        {
            Tick();
        }

        /// <summary>
        /// Called every frame by the plugin. Resolves GravyMenu lazily, scans
        /// for the Provider row and polls clicks on it.
        /// </summary>
        internal static void Tick()
        {
            ResolveTypes();
            if (!_resolved)
            {
                return;
            }

            ScanRow();
            PollClick();
        }

        // ------------------------------------------------------------- lookup

        private static void ResolveTypes()
        {
            if (_resolved || _gaveUp)
            {
                return;
            }

            if (Time.unscaledTime < _nextTry)
            {
                return;
            }

            _nextTry = Time.unscaledTime + 2f;
            _attempts++;

            _panelType = FindType("GravyMenu.GravyPanelScript");
            if (_panelType == null)
            {
                if (_attempts >= 30)
                {
                    _gaveUp = true;
                    SimpleTranslationPlugin.DebugLog(
                        "backend picker: GravyMenu not found after " + _attempts
                        + " tries; the native spinner is used.");
                }

                return;
            }

            _visibleField = _panelType.GetField(
                "_visible",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            _widgetProperty = _panelType.GetProperty(
                "Widget",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            _rebuildMethod = AccessTools.Method(_panelType, "Rebuild", Type.EmptyTypes);

            if (_widgetProperty == null)
            {
                _gaveUp = true;
                SimpleTranslationPlugin.DebugLog(
                    "backend picker: GravyPanelScript.Widget not found; keeping the native spinner.");
                return;
            }

            _resolved = true;
            SimpleTranslationPlugin.Log?.LogInfo(
                "SimpleTranslation: backend picker ready (no GravyMenu patches; row found by polling).");
        }

        /// <summary>Refreshes the cached row rect once per second while a panel is open.</summary>
        private static void ScanRow()
        {
            var settings = SimpleTranslationPlugin.Settings;
            if (settings == null || !settings.BackendPicker.Value)
            {
                _rowRect = null;
                _panelInstance = null;
                return;
            }

            if (Time.unscaledTime < _nextScan)
            {
                return;
            }

            _nextScan = Time.unscaledTime + 1f;
            RefreshRow();
        }

        private static void RefreshRow()
        {
            if (_panelType == null)
            {
                return;
            }

            try
            {
                var panels = Resources.FindObjectsOfTypeAll(_panelType);
                for (var i = 0; i < panels.Length; i++)
                {
                    var panel = panels[i];
                    if (panel == null || !IsVisible(panel))
                    {
                        continue;
                    }

                    var widget = _widgetProperty.GetValue(panel, null) as Widget;
                    if (widget == null || widget.Rect == null)
                    {
                        continue;
                    }

                    var row = FindRow(widget.Rect, 0);
                    if (row == null)
                    {
                        continue;
                    }

                    _rowRect = row;
                    _rowCanvas = row.GetComponentInParent<Canvas>();
                    _panelInstance = panel;
                    return;
                }

                _rowRect = null;
                _panelInstance = null;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog(
                    "backend picker: row scan failed: " + ex.Message);
            }
        }

        private static bool IsVisible(object panel)
        {
            if (_visibleField == null)
            {
                // Older/newer GravyMenu builds: assume visible and let the row
                // lookup decide.
                return true;
            }

            try
            {
                var value = _visibleField.GetValue(panel);
                return value is bool visible && visible;
            }
            catch
            {
                return true;
            }
        }

        /// <summary>
        /// Depth-first search for the row whose text label is the Provider label.
        /// Returns the row container (the parent whose height looks like a row),
        /// falling back to the label's own rect.
        /// </summary>
        private static RectTransform FindRow(RectTransform root, int depth)
        {
            if (root == null || depth > 16)
            {
                return null;
            }

            var labelText = ReadLabel(root);
            if (IsProviderLabel(labelText))
            {
                // Return the row container, not the first tall ancestor: the
                // section container also includes the group header, and using
                // it made clicks on the header open the picker (unstable,
                // because whichever node the scan hit first decided the rect).
                var labelHeight = Mathf.Max(1f, root.rect.height);
                var parent = root.parent as RectTransform;
                while (parent != null)
                {
                    var height = parent.rect.height;
                    if (height >= 1f)
                    {
                        if (height >= labelHeight * 0.8f &&
                            height <= labelHeight * 2.5f + 8f)
                        {
                            return parent;
                        }

                        if (height > labelHeight * 2.5f + 8f)
                        {
                            break;
                        }
                    }

                    parent = parent.parent as RectTransform;
                }

                return root;
            }

            var count = root.childCount;
            for (var i = 0; i < count; i++)
            {
                var found = FindRow(root.GetChild(i) as RectTransform, depth + 1);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        /// <summary>
        /// True for the Provider row's own label. The config description also
        /// contains "翻译后端" and GravyMenu puts it in a tooltip, so a plain
        /// Contains() used to match the tooltip (whose rect covers the whole
        /// panel) and made clicks on group headers open the picker.
        /// </summary>
        private static bool IsProviderLabel(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            var trimmed = text.Trim();
            if (string.Equals(trimmed, RowLabel, StringComparison.Ordinal))
            {
                return true;
            }

            // Tolerate short rich-text/formatting wrappers, but never a
            // sentence-long description.
            return trimmed.Length <= RowLabel.Length + 8 &&
                   trimmed.IndexOf(RowLabel, StringComparison.Ordinal) >= 0;
        }

        /// <summary>
        /// Text shown by a widget node. GravyMenu rows can be built from a
        /// TextWidget or from a control that only owns a TMP_Text, so both are
        /// checked (the row label is "翻译后端" for any of them).
        /// </summary>
        private static string ReadLabel(RectTransform root)
        {
            try
            {
                var textWidget = root.GetComponent<TextWidget>();
                if (textWidget != null)
                {
                    var tmp = textWidget.TextMeshPro;
                    if (tmp != null)
                    {
                        return tmp.text;
                    }

                    return textWidget.Text;
                }

                var tmpText = root.GetComponent<TMPro.TMP_Text>();
                return tmpText != null ? tmpText.text : null;
            }
            catch
            {
                return null;
            }
        }

        // -------------------------------------------------------------- click

        private static void PollClick()
        {
            var settings = SimpleTranslationPlugin.Settings;
            if (settings == null || !settings.BackendPicker.Value)
            {
                return;
            }

            if (_restoreFrames > 0)
            {
                _restoreFrames--;
                if (!string.IsNullOrEmpty(_providerBeforeClick) &&
                    !string.Equals(
                        settings.Provider.Value, _providerBeforeClick, StringComparison.Ordinal))
                {
                    settings.Provider.Value = _providerBeforeClick;
                    try
                    {
                        settings.File.Save();
                    }
                    catch
                    {
                        // ignored
                    }
                }

                if (_restoreFrames == 0)
                {
                    _providerBeforeClick = null;
                }
            }

            if (!Input.GetMouseButtonDown(0))
            {
                return;
            }

            // Always re-scan: after a Rebuild the cached rect can point at a
            // destroyed row (or an old position), which made the hit test fire
            // on the wrong element.
            RefreshRow();

            if (_rowRect == null || _rowRect.gameObject == null)
            {
                return;
            }

            Camera camera = null;
            if (_rowCanvas != null && _rowCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
            {
                camera = _rowCanvas.worldCamera;
            }

            if (!RectTransformUtility.RectangleContainsScreenPoint(
                    _rowRect, Input.mousePosition, camera))
            {
                return;
            }

            if (BackendMenu.IsOpen)
            {
                return;
            }

            _providerBeforeClick = settings.Provider.Value;
            _restoreFrames = 2;
            OpenPicker();
        }

        private static void OpenPicker()
        {
            var widget = _rowRect != null ? _rowRect.GetComponentInParent<Widget>() : null;
            var context = widget != null ? widget.Context : null;
            if (context == null)
            {
                SimpleTranslationPlugin.DebugLog(
                    "backend picker: widget context missing, using IMGUI fallback");
            }

            BackendMenu.Open(context, null, GetRowAnchor());
        }

        /// <summary>
        /// Top-left corner (screen pixels, top-left origin) of the provider row.
        /// The horizontal edge comes from the cached row rect (aligns with the
        /// row's left edge), while the vertical position comes from the mouse.
        /// </summary>
        private static Vector2 GetRowAnchor()
        {
            var left = float.NaN;
            try
            {
                var rect = _rowRect;
                if (rect != null && rect.gameObject != null)
                {
                    var corners = new Vector3[4];
                    rect.GetWorldCorners(corners); // 0 = bottom-left, 1 = top-left
                    left = RectTransformUtility.WorldToScreenPoint(null, corners[1]).x;
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog(
                    "backend picker: row anchor failed: " + ex.Message);
            }

            try
            {
                var mouse = Input.mousePosition; // bottom-left origin
                if (mouse.x >= 0f && mouse.x <= Screen.width &&
                    mouse.y >= 0f && mouse.y <= Screen.height &&
                    (mouse.x > 0f || mouse.y > 0f))
                {
                    var top = Screen.height - mouse.y + 8f;
                    if (float.IsNaN(left))
                    {
                        left = Mathf.Clamp(
                            mouse.x - 150f, 0f, Mathf.Max(0f, Screen.width - 300f));
                    }

                    left = Mathf.Clamp(left + 150f, 0f, Mathf.Max(0f, Screen.width - 300f));
                    return new Vector2(left, top);
                }
            }
            catch
            {
                // Active Input Handling may be the new Input System only.
            }

            if (!float.IsNaN(left))
            {
                return new Vector2(left, Screen.height * 0.4f);
            }

            return new Vector2(Screen.width * 0.5f, Screen.height * 0.4f);
        }

        /// <summary>Rebuilds the GravyMenu page so the row shows the new value.</summary>
        internal static void Rebuild(object builder)
        {
            if (_panelInstance == null)
            {
                // The cache may have been cleared by a scan while the panel was
                // closed; look the panel up once more before giving up.
                RefreshRow();
            }

            var panel = _panelInstance;
            if (panel == null || _rebuildMethod == null)
            {
                return;
            }

            try
            {
                _rebuildMethod.Invoke(panel, null);
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog(
                    "backend picker: rebuilding GravyMenu failed: " + ex.Message);
            }
        }

        // ---------------------------------------------------------- reflection

        /// <summary>
        /// Looks a type up per loaded assembly with Assembly.GetType. Avoids
        /// AccessTools.TypeByName, whose first call builds a cache over every
        /// type of every assembly (~12s here).
        /// </summary>
        private static Type FindType(string fullName)
        {
            try
            {
                var assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (var i = 0; i < assemblies.Length; i++)
                {
                    var assembly = assemblies[i];
                    if (assembly == null)
                    {
                        continue;
                    }

                    try
                    {
                        var type = assembly.GetType(fullName, false, false);
                        if (type != null)
                        {
                            return type;
                        }
                    }
                    catch
                    {
                        // Dynamic/reflection-only assemblies may throw.
                    }
                }
            }
            catch
            {
                // ignored
            }

            return null;
        }
    }
}
