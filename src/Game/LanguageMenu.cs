using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Xml.Linq;
using Jundroo.Juicy;
using Jundroo.Juicy.Widgets;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SimpleTranslation
{
    /// <summary>
    /// Reverse-translation target language picker. Tries to build a native Juicy
    /// dialog (same look as the game's own dialogs) through
    /// IWidgetContext.LoadWidgetFromXml; if that fails it falls back to a small
    /// IMGUI window so the feature never becomes unusable.
    /// </summary>
    internal static class LanguageMenu
    {
        private const int ImGuiWindowId = 0x53544C32;

        private static readonly string[] Common =
        {
            "en-US", "zh-CN", "zh-TW", "ja", "ko", "ru",
            "fr", "de", "es", "pt", "it", "tr", "ar", "hi",
        };

        /// <summary>Chinese labels shown next to the language identifiers.</summary>
        private static readonly Dictionary<string, string> Captions =
            new Dictionary<string, string>
        {
            { "en-US", "美式英语" },
            { "zh-CN", "简体中文" },
            { "zh-TW", "繁体中文" },
            { "ja", "日语" },
            { "ko", "韩语" },
            { "ru", "俄语" },
            { "fr", "法语" },
            { "de", "德语" },
            { "es", "西班牙语" },
            { "pt", "葡萄牙语" },
            { "it", "意大利语" },
            { "tr", "土耳其语" },
            { "ar", "阿拉伯语" },
            { "hi", "印地语" },
        };

        private static readonly Handler Callbacks = new Handler();

        private static Widget _panel;
        private static float _openedAt;
        private static readonly Dictionary<string, TMPro.TextMeshProUGUI> ButtonLabels =
            new Dictionary<string, TMPro.TextMeshProUGUI>(StringComparer.Ordinal);
        private static bool _openImGui;
        private static Rect _window = new Rect(200f, 160f, 220f, 440f);
        private static string _custom = string.Empty;

        internal static Widget Panel
        {
            get { return _panel; }
        }

        public static void Open(IWidgetContext context)
        {
            Open(context, new Vector2(Screen.width * 0.5f, Screen.height * 0.4f));
        }

        public static void Open(IWidgetContext context, Vector2 screenPosition)
        {
            CloseNative();
            ButtonLabels.Clear();
            _openImGui = false;

            if (context == null || context.Root == null)
            {
                OpenImGuiFallback(new Vector2(Screen.width * 0.5f, Screen.height * 0.4f));
                return;
            }

            try
            {
                // The string overload treats its argument as a resource PATH
                // (calls IResourceLoader.LoadXml). The XElement overload is the
                // one that parses an inline layout, but IWidgetContext only
                // exposes the string overload, so invoke the concrete method.
                var loadMethod = context.GetType().GetMethod(
                    "LoadWidgetFromXml",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(XElement), typeof(Widget) },
                    null);

                if (loadMethod == null)
                {
                    SimpleTranslationPlugin.Log?.LogWarning(
                        "language menu: XElement overload of LoadWidgetFromXml not found, using IMGUI fallback.");
                    OpenImGuiFallback(new Vector2(Screen.width * 0.5f, Screen.height * 0.4f));
                    return;
                }

                // Preferred: two columns. The GridLayout prefab may be missing
                // in some builds, so fall back to the single-column layout
                // instead of dropping straight to the IMGUI window.
                _panel = TryCreate(context, loadMethod, screenPosition, true);
                if (_panel == null)
                {
                    _panel = TryCreate(context, loadMethod, screenPosition, false);
                }

                if (_panel == null)
                {
                    SimpleTranslationPlugin.Log?.LogWarning(
                        "language menu: native panel was not created, using IMGUI fallback.");
                    OpenImGuiFallback(new Vector2(Screen.width * 0.5f, Screen.height * 0.4f));
                    return;
                }

                _panel.EventHandler = Callbacks;
                _panel.SetVisible(true);
                ApplyBackground(_panel);
                AddButtonLabels(_panel);
                RefreshModeLabels();
                _openedAt = Time.unscaledTime;
                SimpleTranslationPlugin.DebugLog("language menu: native panel opened");
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "language menu: native open failed: " + ex);
                OpenImGuiFallback(new Vector2(Screen.width * 0.5f, Screen.height * 0.4f));
            }
        }

        private static Widget TryCreate(
            IWidgetContext context,
            MethodInfo loadMethod,
            Vector2 screenPosition,
            bool twoColumns)
        {
            try
            {
                var element = XElement.Parse(BuildXml(screenPosition, twoColumns));
                return loadMethod.Invoke(context, new object[] { element, context.Root }) as Widget;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "language menu: creating panel (twoColumns=" + twoColumns + ") failed: "
                    + (ex.InnerException != null ? ex.InnerException.Message : ex.Message));
                return null;
            }
        }

        /// <summary>
        /// Gives the panel the same rounded, translucent look as the chat input
        /// (sprite from the input row, colour sampled from chat-background).
        /// </summary>
        private static void ApplyBackground(Widget panel)
        {
            if (panel == null || panel.Rect == null)
            {
                return;
            }

            try
            {
                var widget = panel.FindWidget("langmenu-background");
                var image = widget != null ? widget.GetComponent<Image>() : null;
                if (image == null)
                {
                    var images = panel.Rect.GetComponentsInChildren<Image>(true);
                    if (images.Length > 0)
                    {
                        image = images[0];
                    }
                }

                if (image == null)
                {
                    return;
                }

                var rounded = ChatUi.RoundedPanelSprite();
                if (rounded != null)
                {
                    image.sprite = rounded;
                    image.type = Image.Type.Sliced;
                }

                var chatImage = ChatBackgroundImage();
                image.color = chatImage != null
                    ? chatImage.color
                    : new Color(0f, 0f, 0f, 0.82f);

                if (image.color.a < 0.35f)
                {
                    image.color = new Color(0f, 0f, 0f, 0.82f);
                }

                var canvas = panel.Rect.GetComponentInParent<Canvas>();
                var referencePpu = canvas != null && canvas.referencePixelsPerUnit > 0f
                    ? canvas.referencePixelsPerUnit
                    : 100f;
                var pixelsPerUnit = rounded != null
                    ? rounded.pixelsPerUnit / referencePpu
                    : 1f;
                image.pixelsPerUnitMultiplier = pixelsPerUnit > 0.0001f
                    ? 80f / (pixelsPerUnit * 20f)
                    : 4f;
                image.preserveAspect = false;
                image.raycastTarget = true;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "language menu: background style failed: " + ex);
            }
        }

        private static Image ChatBackgroundImage()
        {
            var script = ChatUi.GetScript();
            var widget = script != null && script.Widget != null
                ? script.Widget.FindWidget("chat-background")
                : null;
            return widget != null ? widget.GetComponent<Image>() : null;
        }

        /// <summary>
        /// Closes the native dropdown when the player clicks outside it. The
        /// click on the EN button itself is ignored (it reopens the menu).
        /// </summary>
        public static void Tick()
        {
            if (_openImGui || _panel == null || _panel.Rect == null)
            {
                return;
            }

            // Give the panel a moment to lay out; the root rect is invalid on
            // its first frames and used to make every click look like an
            // outside click (the menu closed before any button could fire).
            if (Time.unscaledTime - _openedAt < 0.15f)
            {
                return;
            }

            if (!Input.GetMouseButtonDown(0))
            {
                return;
            }

            // Decide by what the pointer actually hits, not by the panel's root
            // rect: buttons and the background are the reliable hit targets.
            var eventSystem = EventSystem.current;
            if (eventSystem == null)
            {
                return;
            }

            var pointer = new PointerEventData(eventSystem) { position = Input.mousePosition };
            var hits = new List<RaycastResult>();
            eventSystem.RaycastAll(pointer, hits);

            var rect = _panel.Rect;
            for (var i = 0; i < hits.Count; i++)
            {
                var target = hits[i].gameObject;
                if (target != null && target.transform.IsChildOf(rect))
                {
                    return;
                }
            }

            // Clicking the EN button reopens the menu; do not close on it.
            var button = ChatUi.LangButtonRect;
            if (button != null &&
                RectTransformUtility.RectangleContainsScreenPoint(
                    button, Input.mousePosition, null))
            {
                return;
            }

            CloseNative();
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
                _window = GUI.Window(ImGuiWindowId, _window, DrawImGui, "Reverse target language");
            }
            finally
            {
                GUI.skin = oldSkin;
            }
        }

        internal static void Select(string language)
        {
            var settings = SimpleTranslationPlugin.Settings;
            if (settings == null || string.IsNullOrEmpty(language))
            {
                return;
            }

            settings.ReverseTargetLanguage.Value = language.Trim();
            try
            {
                settings.File.Save();
            }
            catch
            {
                // ignored
            }

            ChatUi.RefreshLabel();
            CloseNative();
            ButtonLabels.Clear();
            _openImGui = false;
        }

        internal static void SetMode(bool auto)
        {
            var settings = SimpleTranslationPlugin.Settings;
            if (settings == null)
            {
                return;
            }

            settings.ReverseMode.Value = auto ? "auto" : "manual";
            try
            {
                settings.File.Save();
            }
            catch
            {
                // ignored
            }

            RefreshModeLabels();
            SimpleTranslationPlugin.DebugLog(
                "language menu: reverse mode = " + (auto ? "auto" : "manual"));

            // Picking a mode closes the dropdown (the IMGUI fallback is a
            // normal window and stays open).
            if (!_openImGui)
            {
                CloseNative();
            }
        }

        private static void RefreshModeLabels()
        {
            var settings = SimpleTranslationPlugin.Settings;
            var auto = settings != null && settings.ResolveReverseAuto();
            SetButtonLabel("mode-auto", auto ? "● 自动" : "自动");
            SetButtonLabel("mode-manual", auto ? "手动" : "● 手动");
        }

        private static void SetButtonLabel(string id, string text)
        {
            if (ButtonLabels.TryGetValue(id, out var label) &&
                label != null && label.gameObject != null)
            {
                label.text = text;
            }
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

        /// <summary>
        /// TextWidget only resolves attributes from TextAttributes, which has no
        /// anchor/width/height entries. A label placed inside a Button (not a
        /// layout group) therefore keeps a zero-sized rect and never renders.
        /// Build the TMP labels ourselves: same approach as the round language
        /// button, which is known to render.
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
                    "language menu: adding button labels failed: " + ex);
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
            var caption = CaptionFor(button.Id);
            if (string.IsNullOrEmpty(caption) || button.Rect == null)
            {
                return;
            }

            var go = new GameObject("SimpleTranslationLabel");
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
            label.text = caption;
            ButtonLabels[button.Id] = label;
        }

        private static string CaptionFor(string id)
        {
            switch (id)
            {
                case "apply-custom":
                    return "应用自定义";
                case "close-menu":
                    return "关闭";
                case "mode-auto":
                    return "自动";
                case "mode-manual":
                    return "手动";
            }

            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            return Captions.TryGetValue(id, out var name)
                ? id + "(" + name + ")"
                : id;
        }

        private static string BuildXml(Vector2 screenPosition, bool twoColumns)
        {
            // Convert top-left screen coords to the root canvas space, offset
            // from the screen centre (the panel anchors at MiddleCenter).
            var canvas = SimpleTranslationPlugin.ChatCanvas;
            var scale = canvas != null ? Mathf.Max(0.01f, canvas.scaleFactor) : 1f;
            var offsetX = (screenPosition.x - Screen.width * 0.5f) / scale;
            var offsetY = (Screen.height * 0.5f - screenPosition.y) / scale;

            // The mode header/buttons sit at the very top of the panel. Lower
            // the panel centre by half their height so the top edge keeps its
            // position and the existing rows are pushed down instead.
            const float ModeHeaderHeight = 52f;

            var builder = new StringBuilder(8192);
            builder.Append("<Xml>");
            // Base stylesheet supplies the btn/btn-primary/btn-default classes;
            // LoadWidgetFromXml starts from an empty stylesheet otherwise.
            builder.Append("<Stylesheets><Stylesheet path=\"Xml/Styles\" /></Stylesheets>");
            builder.Append("<Widgets>");
            builder.Append("<Empty id=\"simpletranslation-langmenu\" anchor=\"MiddleCenter\" position=\"")
                .Append(Mathf.RoundToInt(offsetX)).Append(' ').Append(Mathf.RoundToInt(offsetY - ModeHeaderHeight * 0.5f))
                .Append("\" width=\"340\" sizeFitter=\"Vertical\">");
            builder.Append("<Image id=\"langmenu-background\" color=\"#000000D0\" raycastTarget=\"true\" ignoreLayout=\"true\" />");
            builder.Append("<VerticalLayout id=\"lang-list\" spacing=\"2\" padding=\"8\" anchor=\"TopStretch\" sizeFitter=\"Vertical\">");
            // Reverse-translation mode header (auto/manual are mutually exclusive).
            builder.Append("<Text text=\"反向翻译模式\" fontSize=\"16\" alignment=\"Center\" />");
            builder.Append("<GridLayout id=\"mode-grid\" constraint=\"FixedColumnCount\" constraintCount=\"2\" cellSize=\"158 26\" spacing=\"2\" padding=\"0\" childAlignment=\"MiddleCenter\" sizeFitter=\"Vertical\">");
            builder.Append("<Button id=\"mode-auto\" class=\"btn btn-default\" onClick=\"OnLanguageClicked\" />");
            builder.Append("<Button id=\"mode-manual\" class=\"btn btn-default\" onClick=\"OnLanguageClicked\" />");
            builder.Append("</GridLayout>");
            builder.Append("<Text text=\"反向翻译目标语言\" fontSize=\"18\" alignment=\"Center\" />");
            if (twoColumns)
            {
                // Two columns inside the same 340px panel: 158px cells +
                // 2px spacing + 16px padding = 334px.
                builder.Append("<GridLayout id=\"lang-grid\" constraint=\"FixedColumnCount\" constraintCount=\"2\" cellSize=\"158 22\" spacing=\"2\" padding=\"0\" childAlignment=\"MiddleCenter\" sizeFitter=\"Vertical\">");
            }

            for (var i = 0; i < Common.Length; i++)
            {
                // Labels are added as TMP components after loading (see
                // AddButtonLabels); a <Text> child of a Button has no layout
                // parent and renders at zero size.
                builder.Append("<Button id=\"").Append(Common[i])
                    .Append("\" class=\"btn btn-default\"")
                    .Append(twoColumns ? string.Empty : " height=\"22\"")
                    .Append(" onClick=\"OnLanguageClicked\" />");
            }

            if (twoColumns)
            {
                builder.Append("</GridLayout>");
            }
            builder.Append("<Input id=\"custom-lang\" placeholderText=\"Custom code (en-US, zh-CN...)\" height=\"26\" />");
            builder.Append("<Button id=\"apply-custom\" class=\"btn btn-primary\" height=\"26\" onClick=\"OnCustomClicked\" />");
            builder.Append("<Button id=\"close-menu\" class=\"btn btn-default\" height=\"26\" onClick=\"OnCloseClicked\" />");
            builder.Append("</VerticalLayout>");
            builder.Append("</Empty>");
            builder.Append("</Widgets>");
            builder.Append("</Xml>");
            return builder.ToString();
        }

        private static void OpenImGuiFallback(Vector2 position)
        {
            _openImGui = true;
            _window = new Rect(
                Mathf.Clamp(position.x - 110f, 0f, Mathf.Max(0f, Screen.width - 220f)),
                Mathf.Clamp(position.y - 120f, 0f, Mathf.Max(0f, Screen.height - 440f)),
                220f,
                440f);
            _custom = SimpleTranslationPlugin.Settings?.ReverseTargetLanguage?.Value ?? string.Empty;
        }

        private static void DrawImGui(int id)
        {
            GUILayout.BeginVertical();

            var settings = SimpleTranslationPlugin.Settings;
            var auto = settings != null && settings.ResolveReverseAuto();
            GUILayout.Label("反向翻译模式");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(auto ? "● 自动" : "自动", GUILayout.Height(22f)))
            {
                SetMode(true);
            }

            if (GUILayout.Button(auto ? "手动" : "● 手动", GUILayout.Height(22f)))
            {
                SetMode(false);
            }

            GUILayout.EndHorizontal();
            GUILayout.Space(4f);

            var current = settings?.ReverseTargetLanguage?.Value ?? string.Empty;
            for (var i = 0; i < Common.Length; i++)
            {
                var active = string.Equals(Common[i], current, StringComparison.OrdinalIgnoreCase);
                var oldColor = GUI.backgroundColor;
                if (active)
                {
                    GUI.backgroundColor = new Color(0.45f, 0.8f, 1f);
                }

                if (GUILayout.Button(Common[i], GUILayout.Height(22f)))
                {
                    Select(Common[i]);
                }

                GUI.backgroundColor = oldColor;
            }

            GUILayout.Space(4f);
            _custom = GUILayout.TextField(_custom ?? string.Empty);
            if (GUILayout.Button("Apply custom"))
            {
                if (!string.IsNullOrWhiteSpace(_custom))
                {
                    Select(_custom);
                }
            }

            if (GUILayout.Button("Close"))
            {
                _openImGui = false;
            }

            GUILayout.EndVertical();
            GUI.DragWindow(new Rect(0f, 0f, _window.width, 22f));
        }

        private sealed class Handler
        {
            public void OnLanguageClicked(Widget widget)
            {
                if (widget == null || string.IsNullOrEmpty(widget.Id))
                {
                    return;
                }

                if (string.Equals(widget.Id, "mode-auto", StringComparison.Ordinal))
                {
                    SetMode(true);
                    return;
                }

                if (string.Equals(widget.Id, "mode-manual", StringComparison.Ordinal))
                {
                    SetMode(false);
                    return;
                }

                Select(widget.Id);
            }

            public void OnCustomClicked(Widget widget)
            {
                var input = LanguageMenu.Panel != null
                    ? LanguageMenu.Panel.FindWidget("custom-lang") as InputWidget
                    : null;

                if (input != null && !string.IsNullOrWhiteSpace(input.Text))
                {
                    Select(input.Text);
                }
            }

            public void OnCloseClicked(Widget widget)
            {
                CloseNative();
            }
        }
    }
}
