using System;
using System.Diagnostics;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using Jundroo.Juicy.Widgets;
using UnityEngine;

namespace SimpleTranslation
{
    /// <summary>
    /// GravyMenu renders the config entry tagged with an AcceptableValueList as
    /// a Spinner (click = next value). With seven translation backends that is
    /// unusable, so patch <c>GravyMenu.ConfigTab.AddEntry</c> as a <b>postfix</b>:
    /// the native Spinner row is left exactly as GravyMenu builds it, and a
    /// transparent UGUI click layer is stacked on top which opens
    /// <see cref="BackendMenu"/>. Replacing the row added a control template the
    /// normal page never creates, and that first-time template creation froze
    /// the menu for ~12s (0.1.8-0.2.6).
    ///
    /// GravyMenu is an optional dependency and its types are not referenced at
    /// compile time, so everything here goes through reflection. If GravyMenu
    /// is missing (or its shape changes) the patch is never installed and the
    /// original spinner keeps working.
    /// </summary>
    internal static class GravyBackendPatch
    {
        private static Harmony _harmony;
        private static Type _configTabType;
        private static Type _builderType;
        private static Type _panelType;
        private static PropertyInfo _parentProperty;
        private static MethodInfo _rebuildMethod;
        private static RectTransform _rowRect;
        private static object _rowBuilder;
        private static Canvas _rowCanvas;
        private static string _providerBeforeClick;
        private static int _restoreFrames;
        private static bool _installed;
        private static bool _gaveUp;
        private static int _attempts;
        private static float _nextTry;

        internal static void Install(Harmony harmony)
        {
            _harmony = harmony;
            Tick();
        }

        /// <summary>
        /// GravyMenu may load after this plugin, so retry for a while instead of
        /// failing once at startup.
        /// </summary>
        internal static void Tick()
        {
            PollClick();

            if (_installed || _gaveUp || _harmony == null)
            {
                return;
            }

            if (Time.unscaledTime < _nextTry)
            {
                return;
            }

            _nextTry = Time.unscaledTime + 2f;
            _attempts++;

            if (TryInstall())
            {
                _installed = true;
                SimpleTranslationPlugin.Log?.LogInfo(
                    "SimpleTranslation: backend picker installed (GravyMenu spinner replaced).");
                return;
            }

            if (_attempts >= 15)
            {
                _gaveUp = true;
                SimpleTranslationPlugin.DebugLog(
                    "backend picker: GravyMenu not found after " + _attempts
                    + " tries; keeping the native spinner.");
            }
        }

        private static bool TryInstall()
        {
            var watch = Stopwatch.StartNew();
            try
            {
                // Assembly.GetType per loaded assembly: AccessTools.TypeByName
                // builds an all-assembly type cache on first use, which costs
                // ~12s on this game and also hits other plugins (the war-thunder
                // UI page froze the same way).
                _configTabType = FindType("GravyMenu.ConfigTab");
                if (_configTabType == null)
                {
                    return false;
                }

                _builderType = FindType("GravyMenu.MenuBuilder");
                _panelType = FindType("GravyMenu.GravyPanelScript");
                var addEntry = AccessTools.Method(_configTabType, "AddEntry");
                _parentProperty = AccessTools.Property(_builderType, "Parent");
                _rebuildMethod = _panelType != null
                    ? AccessTools.Method(_panelType, "Rebuild", Type.EmptyTypes)
                    : null;

                if (_builderType == null || _panelType == null ||
                    addEntry == null || _parentProperty == null)
                {
                    SimpleTranslationPlugin.DebugLog(
                        "backend picker: GravyMenu members missing (AddEntry/Parent)");
                    return false;
                }

                // Postfix, not Prefix: the original Spinner row stays exactly as
                // GravyMenu builds it and we only add a transparent click layer
                // on top. Replacing the row (MenuBuilder.Text) added a control
                // template that was never created by the native page and made
                // the first open freeze for ~12s.
                var postfix = typeof(GravyBackendPatch).GetMethod(
                    nameof(AddEntryPostfix),
                    BindingFlags.Static | BindingFlags.NonPublic);
                _harmony.Patch(addEntry, postfix: new HarmonyMethod(postfix));

                // Diagnostics for the "first open of the tab freezes" report:
                // GravyMenu builds one widget per ConfigEntry in a single frame.
                var buildMethod = AccessTools.Method(_configTabType, "Build");
                if (buildMethod != null)
                {
                    var buildPrefix = typeof(GravyBackendPatch).GetMethod(
                        nameof(BuildPrefix),
                        BindingFlags.Static | BindingFlags.NonPublic);
                    var buildPostfix = typeof(GravyBackendPatch).GetMethod(
                        nameof(BuildPostfix),
                        BindingFlags.Static | BindingFlags.NonPublic);
                    _harmony.Patch(
                        buildMethod,
                        prefix: new HarmonyMethod(buildPrefix),
                        postfix: new HarmonyMethod(buildPostfix));
                }

                SimpleTranslationPlugin.Log?.LogInfo(
                    "SimpleTranslation: patched GravyMenu.ConfigTab.AddEntry (provider dropdown, "
                    + watch.ElapsedMilliseconds + "ms).");
                return true;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "backend picker: install failed: " + ex.Message);
                return false;
            }
        }

        private static Stopwatch _buildWatch;

        /// <summary>
        /// GravyMenu's ConfigTab.Build creates every row of the tab in one
        /// frame, so its duration is the cold-load freeze the user sees.
        /// </summary>
        private static void BuildPrefix()
        {
            _buildWatch = Stopwatch.StartNew();
        }

        private static void BuildPostfix()
        {
            var watch = _buildWatch;
            _buildWatch = null;
            if (watch == null)
            {
                return;
            }

            var ms = watch.ElapsedMilliseconds;
            if (ms >= 250)
            {
                SimpleTranslationPlugin.Log?.LogInfo(
                    "SimpleTranslation: gravy page build took " + ms + "ms");
            }
        }

        /// <summary>
        /// The Provider row stays exactly the native Spinner row (no extra
        /// widget, no template). We only remember its rect here; the click is
        /// polled in <see cref="Tick"/>, so opening the config page creates zero
        /// new Unity UI objects (creating one there was what made the first open
        /// freeze for ~12s).
        /// </summary>
        private static void AddEntryPostfix(object __0, ConfigEntryBase __1)
        {
            if (!_installed || __0 == null || __1 == null)
            {
                return;
            }

            var settings = SimpleTranslationPlugin.Settings;
            if (settings == null || !ReferenceEquals(__1, settings.Provider))
            {
                return;
            }

            if (!settings.BackendPicker.Value)
            {
                return;
            }

            try
            {
                var watch = Stopwatch.StartNew();
                DrawBackendRow(__0);
                watch.Stop();
                if (watch.ElapsedMilliseconds >= 50)
                {
                    SimpleTranslationPlugin.Log?.LogInfo(
                        "SimpleTranslation: backend picker row took "
                        + watch.ElapsedMilliseconds + "ms");
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog(
                    "backend picker: remembering the spinner row failed: " + ex.Message);
            }
        }

        private static void DrawBackendRow(object builder)
        {
            var row = GetLastChildRect(builder);
            if (row == null)
            {
                SimpleTranslationPlugin.DebugLog(
                    "backend picker: provider spinner row not found");
                return;
            }

            _rowRect = row;
            _rowBuilder = builder;
            _rowCanvas = row.GetComponentInParent<Canvas>();
        }

        /// <summary>
        /// Opens the list when the provider row is clicked. Polled from Tick:
        /// a UGUI click layer (Image/Button) created inside ConfigTab.Build was
        /// the other candidate for the 12s freeze, and polling needs no widget.
        /// The native Spinner still receives the same click and advances by one
        /// value; the value captured before opening is restored on the next
        /// frames so picking from the list always wins.
        /// </summary>
        private static void PollClick()
        {
            if (!_installed)
            {
                return;
            }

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

            if (_rowRect == null || _rowRect.gameObject == null)
            {
                return;
            }

            if (!Input.GetMouseButtonDown(0))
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

            if (BackendMenu.IsOpen || _rowBuilder == null)
            {
                return;
            }

            _providerBeforeClick = settings.Provider.Value;
            _restoreFrames = 2;
            OpenPicker(_rowBuilder);
        }

        private static void OpenPicker(object builder)
        {
            var parent = _parentProperty != null
                ? _parentProperty.GetValue(builder, null) as Widget
                : null;
            var context = parent != null ? parent.Context : null;
            BackendMenu.Open(context, builder, GetRowAnchor());
        }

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

        /// <summary>
        /// Top-left corner (screen pixels, top-left origin) of the provider row.
        /// The horizontal edge comes from the captured row rect (aligns with the
        /// row's left edge), while the vertical position comes from the mouse,
        /// because the row rect can still be a frame behind the layout and used
        /// to place the list far too low.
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
                        left = Mathf.Clamp(mouse.x - 150f, 0f, Mathf.Max(0f, Screen.width - 300f));
                    }

                    // The panel is left-aligned with the row; shift it right by
                    // half its width so it sits under the row's centre/left half
                    // as the user prefers.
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

        /// <summary>
        /// The row MenuBuilder.Buttons just appended is the last child. Other
        /// widgets (containers) are rejected by their height, otherwise the whole
        /// content area would be used and the list would open far below the row.
        /// </summary>
        private static RectTransform GetLastChildRect(object builder)
        {
            try
            {
                var parent = _parentProperty != null
                    ? _parentProperty.GetValue(builder, null) as Widget
                    : null;
                if (parent == null)
                {
                    return null;
                }

                var widgets = parent.Widgets;
                if (widgets == null || widgets.Count == 0)
                {
                    return null;
                }

                var last = widgets[widgets.Count - 1];
                var rect = last != null ? last.Rect : null;
                if (rect == null)
                {
                    return parent.Rect;
                }

                var height = rect.rect.height;
                if (height > 8f && height < 200f)
                {
                    return rect;
                }

                return null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Rebuilds the GravyMenu page so the row shows the new value.</summary>
        internal static void Rebuild(object builder)
        {
            if (builder == null || _parentProperty == null ||
                _panelType == null || _rebuildMethod == null)
            {
                return;
            }

            try
            {
                var parent = _parentProperty.GetValue(builder, null) as Widget;
                var rect = parent != null ? parent.Rect : null;
                if (rect == null)
                {
                    return;
                }

                var panel = rect.GetComponentInParent(_panelType);
                if (panel != null)
                {
                    _rebuildMethod.Invoke(panel, null);
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog(
                    "backend picker: rebuilding GravyMenu failed: " + ex.Message);
            }
        }
    }
}
