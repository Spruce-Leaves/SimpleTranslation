using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Xml.Linq;
using Jundroo.Juicy;
using Jundroo.Juicy.Widgets;
using UnityEngine;
using UnityEngine.UI;

namespace SimpleTranslation
{
    /// <summary>
    /// Translation backend picker.
    ///
    /// GravyMenu renders an <c>AcceptableValueList</c> entry as a Spinner (one
    /// click = next value). Seven backends made that unusable, so the Provider
    /// row is replaced by a single button that opens this list ("click to
    /// expand"). Uses the native Juicy panel when possible and a small IMGUI
    /// window otherwise, the same pattern as <see cref="LanguageMenu"/>.
    /// </summary>
    internal static class BackendMenu
    {
        private const int ImGuiWindowId = 0x53544C42;

        // Canvas units; the panel width is fixed, its height is sized by the
        // VerticalLayout.
        private const float PanelWidth = 300f;

        /// <summary>
        /// Dropdown order: Google first, then the other keyless backends
        /// (IndexTranslate, MyMemory), then the ones that need an account/key.
        /// </summary>
        internal static readonly string[] Ids =
        {
            "google", "indextranslate", "mymemory", "deepl", "baidu", "tencent", "openai", "custom",
        };

        private static readonly Dictionary<string, string> Captions =
            new Dictionary<string, string>
        {
            { "indextranslate", "IndexTranslate(免密钥免登录)" },
            { "google", "谷歌翻译(免密钥免登录)" },
            { "mymemory", "MyMemory(免密钥免登录)" },
            { "deepl", "DeepL" },
            { "baidu", "百度翻译" },
            { "tencent", "腾讯翻译" },
            { "openai", "OpenAI 兼容" },
            { "custom", "自定义 HTTP" },
        };

        private static readonly Handler Callbacks = new Handler();

        private static Widget _panel;
        private static bool _openImGui;
        private static Rect _window = new Rect(240f, 160f, 220f, 320f);
        private static object _gravyBuilder;

        internal static Widget Panel
        {
            get { return _panel; }
        }

        /// <summary>True while the native panel or the IMGUI fallback is showing.</summary>
        internal static bool IsOpen
        {
            get { return _panel != null || _openImGui; }
        }

        /// <summary>
        /// Mixed-case name for the IMGUI window and logs (the config value and
        /// the dropdown ids stay lower case).
        /// </summary>
        internal static string DisplayName(string id)
        {
            switch ((id ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "indextranslate":
                    return "IndexTranslate";
                case "google":
                    return "Google";
                case "mymemory":
                    return "MyMemory";
                case "deepl":
                    return "DeepL";
                case "baidu":
                    return "Baidu";
                case "tencent":
                    return "Tencent";
                case "openai":
                    return "OpenAI";
                case "custom":
                    return "Custom";
                default:
                    return id;
            }
        }

        internal static string Caption(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return id;
            }

            return Captions.TryGetValue(id, out var caption) ? caption : id;
        }

        /// <param name="gravyBuilder">
        /// GravyMenu MenuBuilder that owns the row. Kept so the menu can be
        /// rebuilt after a pick (the row label shows the new backend).
        /// </param>
        public static void Open(IWidgetContext context, object gravyBuilder)
        {
            Open(
                context,
                gravyBuilder,
                new Vector2(Screen.width * 0.5f, Screen.height * 0.4f));
        }

        /// <param name="screenPosition">
        /// Top-left corner of the panel in screen pixels (top-left origin), so
        /// the list can hang under the GravyMenu row that opened it.
        /// </param>
        public static void Open(IWidgetContext context, object gravyBuilder, Vector2 screenPosition)
        {
            _gravyBuilder = gravyBuilder;
            CloseNative();
            _openImGui = false;

            try
            {
                var loadMethod = context.GetType().GetMethod(
                    "LoadWidgetFromXml",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(XElement), typeof(Widget) },
                    null);

                if (loadMethod == null)
                {
                    SimpleTranslationPlugin.Log?.LogWarning(
                        "backend menu: XElement overload of LoadWidgetFromXml not found, using IMGUI fallback.");
                    OpenImGuiFallback();
                    return;
                }

                _panel = TryCreate(context, loadMethod, screenPosition);
                if (_panel == null)
                {
                    SimpleTranslationPlugin.Log?.LogWarning(
                        "backend menu: native panel was not created, using IMGUI fallback.");
                    OpenImGuiFallback();
                    return;
                }

                _panel.EventHandler = Callbacks;
                _panel.SetVisible(true);
                AddBackground(_panel);
                AddButtonLabels(_panel);
                SimpleTranslationPlugin.DebugLog("backend menu: native panel opened");
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "backend menu: native open failed: " + ex);
                OpenImGuiFallback();
            }
        }

        private static Widget TryCreate(
            IWidgetContext context,
            MethodInfo loadMethod,
            Vector2 screenPosition)
        {
            try
            {
                var element = XElement.Parse(BuildXml(screenPosition));
                return loadMethod.Invoke(context, new object[] { element, context.Root }) as Widget;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "backend menu: creating panel failed: "
                    + (ex.InnerException != null ? ex.InnerException.Message : ex.Message));
                return null;
            }
        }

        public static void Draw()
        {
            if (!_openImGui)
            {
                return;
            }

            var oldSkin = GUI.skin;
            try
            {
                _window = GUI.Window(ImGuiWindowId, _window, DrawImGui, "Translation backend");
            }
            finally
            {
                GUI.skin = oldSkin;
            }
        }

        internal static void Select(string id)
        {
            var settings = SimpleTranslationPlugin.Settings;
            if (settings == null || string.IsNullOrEmpty(id))
            {
                return;
            }

            id = id.Trim().ToLowerInvariant();
            if (!IsKnown(id))
            {
                return;
            }

            if (!string.Equals(settings.Provider.Value, id, StringComparison.OrdinalIgnoreCase))
            {
                // Store the mixed-case name so the native GravyMenu spinner
                // shows "IndexTranslate" instead of "indextranslate".
                settings.Provider.Value = DisplayName(id);
                try
                {
                    settings.File.Save();
                }
                catch
                {
                    // ignored
                }
            }

            // The label in GravyMenu shows the backend name, so rebuild the
            // page; the config change also marks the provider for reload.
            GravyBackendPatch.Rebuild(_gravyBuilder);

            CloseNative();
            _openImGui = false;
        }

        internal static void CloseNative()
        {
            if (_panel == null)
            {
                return;
            }

            try
            {
                _panel.Destroy();
            }
            catch
            {
                // ignored
            }

            _panel = null;
        }

        private static bool IsKnown(string id)
        {
            for (var i = 0; i < Ids.Length; i++)
            {
                if (string.Equals(Ids[i], id, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Opaque black backdrop behind the list. Built as a plain UGUI Image
        /// stretching over the panel rect: the XML `&lt;Image&gt;` element ends up
        /// with a zero-sized rect in this layout, so the panel looked transparent.
        /// </summary>
        private static void AddBackground(Widget panel)
        {
            if (panel == null || panel.Rect == null)
            {
                return;
            }

            try
            {
                if (panel.Rect.Find("SimpleTranslationBackendBg") != null)
                {
                    return;
                }

                var go = new GameObject("SimpleTranslationBackendBg");
                var rect = go.AddComponent<RectTransform>();
                rect.SetParent(panel.Rect, false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;

                var image = go.AddComponent<Image>();
                image.color = Color.black;
                image.raycastTarget = true;

                // Behind the list.
                rect.SetAsFirstSibling();
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "backend menu: background failed: " + ex);
            }
        }

        /// <summary>
        /// TextWidget only parses TextAttributes (no anchor/width/height), and a
        /// label nested in a Button keeps a zero-sized rect. Add the TMP labels
        /// ourselves, same as the language picker.
        /// </summary>
        private static void AddButtonLabels(Widget panel)
        {
            if (panel == null)
            {
                return;
            }

            try
            {
                AddButtonLabelsRecursive(panel);
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "backend menu: adding button labels failed: " + ex);
            }
        }

        private static void AddButtonLabelsRecursive(Widget widget)
        {
            if (widget == null)
            {
                return;
            }

            var children = widget.Widgets;
            if (children == null)
            {
                return;
            }

            foreach (var child in children)
            {
                if (child == null)
                {
                    continue;
                }

                if (child is ButtonWidget button)
                {
                    AddButtonLabel(button);
                }

                AddButtonLabelsRecursive(child);
            }
        }

        private static void AddButtonLabel(ButtonWidget button)
        {
            var text = LabelFor(button.Id);
            if (string.IsNullOrEmpty(text) || button.Rect == null)
            {
                return;
            }

            var go = new GameObject("SimpleTranslationBackendLabel");
            var rect = go.AddComponent<RectTransform>();
            rect.SetParent(button.Rect, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var label = go.AddComponent<TMPro.TextMeshProUGUI>();
            label.font = TMPro.TMP_Settings.defaultFontAsset;
            label.fontSize = 16f;
            label.color = Color.white;
            label.alignment = TMPro.TextAlignmentOptions.Center;
            label.raycastTarget = false;
            label.text = text;
        }

        private static string LabelFor(string id)
        {
            if (string.Equals(id, "close-menu", StringComparison.Ordinal))
            {
                return "关闭";
            }

            return string.IsNullOrEmpty(id) ? null : Caption(id);
        }

        private static string BuildXml(Vector2 screenPosition)
        {
            var current = SimpleTranslationPlugin.Settings?.ResolveProviderId() ?? string.Empty;

            // MiddleCenter anchor: the widget's pivot is top-left, so the
            // position is the panel's top-left corner measured from the screen
            // centre (same convention as LanguageMenu). Adding half the panel
            // size here shifted the list down by ~120px.
            var canvas = SimpleTranslationPlugin.ChatCanvas;
            var scale = canvas != null ? Mathf.Max(0.01f, canvas.scaleFactor) : 1f;
            var offsetX = (screenPosition.x - Screen.width * 0.5f) / scale;
            var offsetY = (Screen.height * 0.5f - screenPosition.y) / scale;

            var builder = new StringBuilder(4096);
            builder.Append("<Xml>");
            // Base stylesheet supplies the btn/btn-primary/btn-default classes.
            builder.Append("<Stylesheets><Stylesheet path=\"Xml/Styles\" /></Stylesheets>");
            builder.Append("<Widgets>");
            builder.Append("<Empty id=\"simpletranslation-backendmenu\" anchor=\"MiddleCenter\" position=\"")
                .Append(Mathf.RoundToInt(offsetX)).Append(' ').Append(Mathf.RoundToInt(offsetY))
                .Append("\" width=\"").Append(Mathf.RoundToInt(PanelWidth)).Append("\" sizeFitter=\"Vertical\">");
            // 75% opaque black (BF = 191/255).
            builder.Append("<VerticalLayout id=\"backend-list\" spacing=\"2\" padding=\"8\" anchor=\"TopStretch\" sizeFitter=\"Vertical\">");

            for (var i = 0; i < Ids.Length; i++)
            {
                var active = string.Equals(Ids[i], current, StringComparison.OrdinalIgnoreCase);
                builder.Append("<Button id=\"").Append(Ids[i])
                    .Append("\" class=\"btn ").Append(active ? "btn-primary" : "btn-default")
                    .Append("\" height=\"26\" onClick=\"OnBackendClicked\" />");
            }

            builder.Append("<Button id=\"close-menu\" class=\"btn btn-default\" height=\"26\" onClick=\"OnCloseClicked\" />");
            builder.Append("</VerticalLayout>");
            builder.Append("</Empty>");
            builder.Append("</Widgets>");
            builder.Append("</Xml>");
            return builder.ToString();
        }

        private static void OpenImGuiFallback()
        {
            _openImGui = true;
            _window = new Rect(
                Mathf.Clamp(Screen.width * 0.5f - 110f, 0f, Mathf.Max(0f, Screen.width - 220f)),
                Mathf.Clamp(Screen.height * 0.5f - 160f, 0f, Mathf.Max(0f, Screen.height - 320f)),
                220f,
                320f);
        }

        private static void DrawImGui(int id)
        {
            GUILayout.BeginVertical();

            var current = SimpleTranslationPlugin.Settings?.ResolveProviderId() ?? string.Empty;
            for (var i = 0; i < Ids.Length; i++)
            {
                var active = string.Equals(Ids[i], current, StringComparison.OrdinalIgnoreCase);
                var oldColor = GUI.backgroundColor;
                if (active)
                {
                    GUI.backgroundColor = new Color(0.45f, 0.8f, 1f);
                }

                if (GUILayout.Button(Ids[i], GUILayout.Height(24f)))
                {
                    Select(Ids[i]);
                }

                GUI.backgroundColor = oldColor;
            }

            GUILayout.Space(4f);
            if (GUILayout.Button("Close"))
            {
                _openImGui = false;
            }

            GUILayout.EndVertical();
            GUI.DragWindow(new Rect(0f, 0f, _window.width, 22f));
        }

        private sealed class Handler
        {
            public void OnBackendClicked(Widget widget)
            {
                if (widget != null && !string.IsNullOrEmpty(widget.Id))
                {
                    Select(widget.Id);
                }
            }

            public void OnCloseClicked(Widget widget)
            {
                BackendMenu.CloseNative();
            }
        }
    }
}
