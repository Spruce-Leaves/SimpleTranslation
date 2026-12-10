using System;
using System.Collections.Generic;
using Assets.Scripts.Flight.UI;
using Jundroo.Juicy.Widgets;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SimpleTranslation
{
    /// <summary>
    /// Chat input helpers (read/write the native chat input) plus the round
    /// reverse-translation language button that sits right of the send button.
    /// </summary>
    internal static class ChatUi
    {
        private const string ButtonName = "SimpleTranslationLangButton";

        private static MultiplayerChatScript _script;
        private static TextMeshProUGUI _label;
        private static Scrollbar _inputScrollbar;
        private static RectTransform _langButtonRect;
        private static RectTransform _sendButtonRect;
        private static Vector2 _sendButtonSize = new Vector2(40f, 40f);
        private static Image _sendButtonImage;
        private static readonly List<Image> InputBackgrounds = new List<Image>();
        private static Sprite _inputBackgroundSprite;
        private static float _inputBackgroundMultiplier = 1f;

        /// <summary>Corner radius of the input row, in canvas units.</summary>
        private const float InputCornerRadius = 20f;

        /// <summary>
        /// Corner radius of the generated input sprite, in texels. The sprite is
        /// supersampled 4x (radius 80 on a 256 canvas) so the 20 canvas-unit
        /// radius is drawn from 4 texels per unit instead of 1; the old 64px
        /// sprite showed visible stair-steps at non-100% UI scales.
        /// </summary>
        private const int InputCornerRadiusPixels = 80;

        /// <summary>Right inset that keeps the text clear of both buttons.</summary>
        internal const int DesiredRightPadding = 100;

        private static int _padLeft;
        private static int _padTop;
        private static int _padBottom;

        /// <summary>Distance from the input row's top edge to each button centre.</summary>
        private const float ButtonTopOffset = -24f;

        public static Scrollbar GetInputScrollbar()
        {
            return _inputScrollbar;
        }

        public static void SetScrollbarVisible(bool visible)
        {
            if (_inputScrollbar != null && _inputScrollbar.gameObject != null)
            {
                _inputScrollbar.gameObject.SetActive(visible);
            }
        }

        public static void Install(MultiplayerChatScript script)
        {
            if (script == null || script.Widget == null)
            {
                return;
            }

            _script = script;

            try
            {
                CreateLanguageButton(script);
                PrepareInputBackground();
                PrepareInputViewport();
                CreateInputScrollbar();
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "SimpleTranslation: language button failed: " + ex);
            }
        }

        /// <summary>
        /// The TMP input viewport keeps the rect it had when the input row was
        /// resized; on a 1-line row that leaves the text sitting above the box.
        /// Anchor it to the input rect with the widget padding as insets so it
        /// always matches the row.
        /// </summary>
        private static void PrepareInputViewport()
        {
            var input = GetInput();
            var field = input != null ? input.Input : null;
            if (field == null)
            {
                SimpleTranslationPlugin.DebugLog("input viewport: no TMP_InputField");
                return;
            }

            var viewport = field.textViewport;
            if (viewport == null)
            {
                SimpleTranslationPlugin.DebugLog("input viewport: null");
                return;
            }

            var padding = input.Padding;
            var left = padding != null ? (float)padding.left : 0f;
            var right = padding != null ? (float)padding.right : 0f;
            var top = padding != null ? (float)padding.top : 0f;
            var bottom = padding != null ? (float)padding.bottom : 0f;

            SimpleTranslationPlugin.DebugLog(
                "input viewport: anchor=" + viewport.anchorMin.ToString("F2") + ".."
                + viewport.anchorMax.ToString("F2") + " pivot=" + viewport.pivot.ToString("F2")
                + " offset=" + viewport.offsetMin.ToString("F1") + ".." + viewport.offsetMax.ToString("F1")
                + " rect=" + viewport.rect + " padding=" + left + "," + right + "," + top + "," + bottom);

            // InputWidget.Padding already writes these insets onto
            // TMP_InputField.ChildLayout (see InputWidget.set_Padding), so the
            // viewport must stay at offset 0 or the padding is applied twice
            // and the text is pushed out of the row.
        }

        /// <summary>
        /// Keeps the language and send buttons pinned to the top edge of the
        /// input row. Style refreshes re-apply their MiddleRight anchor, so the
        /// position is re-asserted every frame.
        /// </summary>
        public static void EnsureFloatingButtons()
        {
            EnsurePinned(_langButtonRect, new Vector2(40f, 40f));
            EnsurePinned(_sendButtonRect, _sendButtonSize);
            EnsureSendButtonShape();
        }

        /// <summary>
        /// The native send button is the only round flight button that does not
        /// declare <c>type="Simple"</c> in the chat XML, so its "circle" sprite
        /// is rendered as a 9-slice whose border is scaled by the style's
        /// <c>ppuTarget="Height"</c>. The corners end up flatter than the other
        /// flight buttons (all four sides look clipped, a rounded square).
        /// Draw the background with the same procedural circle as the EN button
        /// instead, and re-assert it in case a hover/press style pass restores
        /// the native sprite.
        /// </summary>
        private static void EnsureSendButtonShape()
        {
            var image = _sendButtonImage;
            if (image == null)
            {
                return;
            }

            var circle = CircleSprite;
            if (circle != null && !ReferenceEquals(image.sprite, circle))
            {
                image.sprite = circle;
            }

            if (image.type != Image.Type.Simple)
            {
                image.type = Image.Type.Simple;
            }

            if (image.preserveAspect)
            {
                image.preserveAspect = false;
            }
        }

        private static Sprite _circleSprite;

        /// <summary>Shared white circle used by the EN and send buttons.</summary>
        private static Sprite CircleSprite
        {
            get
            {
                if (_circleSprite == null)
                {
                    _circleSprite = CreateCircleSprite();
                }

                return _circleSprite;
            }
        }

        private static void EnsurePinned(RectTransform rect, Vector2 size)
        {
            if (rect == null)
            {
                return;
            }

            // Style passes can shrink the button (it used to turn into a
            // squashed ellipse); force the original square size back.
            if (Vector2.Distance(rect.sizeDelta, size) > 0.1f)
            {
                rect.sizeDelta = size;
            }

            var anchor = new Vector2(1f, 1f);
            if (Vector2.Distance(rect.anchorMin, anchor) > 0.001f)
            {
                rect.anchorMin = anchor;
            }

            if (Vector2.Distance(rect.anchorMax, anchor) > 0.001f)
            {
                rect.anchorMax = anchor;
            }

            var pivot = new Vector2(1f, 0.5f);
            if (Vector2.Distance(rect.pivot, pivot) > 0.001f)
            {
                rect.pivot = pivot;
            }

            var pos = rect.anchoredPosition;
            if (Mathf.Abs(pos.y - ButtonTopOffset) > 0.1f)
            {
                rect.anchoredPosition = new Vector2(pos.x, ButtonTopOffset);
            }
        }

        private static void PinToTop(RectTransform rect, float x)
        {
            rect.anchorMin = new Vector2(1f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 0.5f);
            rect.anchoredPosition = new Vector2(x, ButtonTopOffset);
        }

        /// <summary>
        /// Drives TMP_InputField.ChildLayout insets directly. Reading/writing
        /// InputWidget.Padding raced with style refreshes (the XML
        /// padding-right kept resetting it) and relaid the text every frame.
        /// </summary>
        public static void EnsureInputPadding(InputWidget input)
        {
            if (input == null || input.Input == null)
            {
                return;
            }

            var child = input.Input.ChildLayout;
            if (child == null)
            {
                return;
            }

            var rect = child.GetComponent<RectTransform>();
            if (rect == null)
            {
                return;
            }

            var min = new Vector2(_padLeft, _padBottom);
            var max = new Vector2(-DesiredRightPadding, -_padTop);
            if (Vector2.Distance(rect.offsetMin, min) > 0.1f ||
                Vector2.Distance(rect.offsetMax, max) > 0.1f)
            {
                rect.offsetMin = min;
                rect.offsetMax = max;
            }
        }

        /// <summary>
        /// Replaces the input background texture with a procedurally drawn
        /// rounded rectangle. The native sprite's 9-slice border is scaled by
        /// <c>ppuTarget="Height"</c>, so the corner radius follows the row
        /// height (a one-line row looks like a capsule, a taller row keeps
        /// growing). The generated sprite has a fixed 20px border and the
        /// multiplier below turns that border into a constant radius in canvas
        /// units, whatever the row height is.
        /// </summary>
        private static void PrepareInputBackground()
        {
            var input = GetInput();
            var background = input != null ? input.Background as Image : null;
            if (background == null)
            {
                SimpleTranslationPlugin.DebugLog("input bg: not an Image widget");
                return;
            }

            SimpleTranslationPlugin.DebugLog(
                "input bg: type=" + background.type
                + " color=" + background.color
                + " sprite=" + (background.sprite != null ? background.sprite.name : "null")
                + " border=" + (background.sprite != null ? background.sprite.border : Vector4.zero)
                + " ppuMult=" + background.pixelsPerUnitMultiplier
                + " sameAsWidgetImage=" + ReferenceEquals(background, input.Image));

            var rounded = CreateRoundedRectSprite();
            if (rounded == null)
            {
                return;
            }

            _inputBackgroundSprite = rounded;

            InputBackgrounds.Clear();
            InputBackgrounds.Add(background);
            var widgetImage = input.Image;
            if (widgetImage != null && !ReferenceEquals(widgetImage, background))
            {
                InputBackgrounds.Add(widgetImage);
                SimpleTranslationPlugin.DebugLog(
                    "input bg: widget Image is a separate component; applying to both");
            }

            // Image draws a 9-slice border of `borderPixels / (pixelsPerUnit *
            // multiplier)` canvas units, where pixelsPerUnit is
            // sprite.pixelsPerUnit / canvas.referencePixelsPerUnit. Pick the
            // multiplier that makes the border exactly InputCornerRadius units.
            var canvas = background.canvas;
            var referencePpu = canvas != null && canvas.referencePixelsPerUnit > 0f
                ? canvas.referencePixelsPerUnit
                : 100f;
            var pixelsPerUnit = rounded.pixelsPerUnit / referencePpu;
            _inputBackgroundMultiplier = pixelsPerUnit > 0.0001f
                ? InputCornerRadiusPixels / (pixelsPerUnit * InputCornerRadius)
                : 1f;

            // The XML declares sprite + ppuTarget on chat-input itself; drop
            // them from the instance style, otherwise every style refresh
            // restores the native capsule sprite and recomputes the border
            // from the current row height again.
            ChatLayout.DetachImageStyle(input);

            EnsureInputBackground();

            SimpleTranslationPlugin.DebugLog(
                "input bg: applied radius=" + InputCornerRadius.ToString("F1")
                + " refPpu=" + referencePpu.ToString("F1")
                + " spritePpu=" + rounded.pixelsPerUnit.ToString("F1")
                + " mult=" + _inputBackgroundMultiplier.ToString("F3"));
        }

        /// <summary>
        /// Keeps the generated background applied. Style passes re-apply the
        /// XML sprite/type/ppuTarget, so re-assert the rounded sprite and the
        /// fixed multiplier every frame (all writes are guarded, so a clean
        /// frame costs three comparisons).
        /// </summary>
        public static void EnsureInputBackground()
        {
            var sprite = _inputBackgroundSprite;
            if (sprite == null || InputBackgrounds.Count == 0)
            {
                return;
            }

            for (var i = 0; i < InputBackgrounds.Count; i++)
            {
                var background = InputBackgrounds[i];
                if (background == null)
                {
                    InputBackgrounds.RemoveAt(i);
                    i--;
                    continue;
                }

                if (!ReferenceEquals(background.sprite, sprite))
                {
                    background.sprite = sprite;
                }

                if (background.type != Image.Type.Sliced)
                {
                    background.type = Image.Type.Sliced;
                }

                if (Mathf.Abs(background.pixelsPerUnitMultiplier - _inputBackgroundMultiplier) > 0.001f)
                {
                    background.pixelsPerUnitMultiplier = _inputBackgroundMultiplier;
                }

                if (background.preserveAspect)
                {
                    background.preserveAspect = false;
                }
            }
        }

        private static Sprite CreateRoundedRectSprite()
        {
            // 4x supersampling of the 20-unit radius (see
            // InputCornerRadiusPixels). The 9-slice border and the
            // pixelsPerUnitMultiplier are scaled by the same factor, so the
            // rendered radius stays 20 canvas units while the antialiased
            // corner gets 4 texels per unit.
            const int size = 256;
            const int radius = InputCornerRadiusPixels;

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "SimpleTranslationRoundedRect",
            };

            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var fx = x + 0.5f;
                    var fy = y + 0.5f;
                    var cx = Mathf.Clamp(fx, radius, size - radius);
                    var cy = Mathf.Clamp(fy, radius, size - radius);
                    var dx = fx - cx;
                    var dy = fy - cy;

                    // One-texel feather instead of a hard inside/outside test:
                    // at 4x this lands on sub-canvas-unit width and keeps the
                    // corner smooth when the sprite is filtered down.
                    var distance = Mathf.Sqrt(dx * dx + dy * dy);
                    var alpha = Mathf.Clamp01(radius - distance);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);

            var border = new Vector4(radius, radius, radius, radius);
            return Sprite.Create(
                texture,
                new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f),
                100f,
                0,
                SpriteMeshType.FullRect,
                border);
        }

        internal static RectTransform LangButtonRect
        {
            get { return _langButtonRect; }
        }

        public static void ShowReverseFailure(string error)
        {
            ChatStatusOverlay.ShowReverseFailure(_langButtonRect, error);
        }

        public static void HideReverseStatus()
        {
            ChatStatusOverlay.HideReverse();
        }

        public static string ReadInput()
        {
            var input = GetInput();
            return input != null ? input.Text : null;
        }

        public static void WriteInput(string text)
        {
            var input = GetInput();
            if (input != null)
            {
                input.Text = text ?? string.Empty;
            }
        }

        public static void TranslateInput()
        {
            var text = ReadInput();
            if (string.IsNullOrWhiteSpace(text))
            {
                SimpleTranslationPlugin.DebugLog("reverse translate: input is empty");
                return;
            }

            SimpleTranslationPlugin.DebugLog("reverse translate input: '" + text + "'");
            ChatStatusOverlay.ShowReverseSpinner(_langButtonRect);
            SimpleTranslationPlugin.Translations?.EnqueueReverse(text);
        }

        public static void RefreshLabel()
        {
            if (_label != null)
            {
                _label.text = ShortLanguage();
            }
        }

        /// <summary>
        /// Re-resolves the chat script after a scene change rebuilt the chat
        /// bar. The cached script (and the language button) can be destroyed
        /// without a new OnWidgetInitialized, which made the reverse hotkey and
        /// the language menu silently stop working mid-session.
        /// </summary>
        public static void EnsureAlive()
        {
            if (_script != null && _script.Widget != null)
            {
                return;
            }

            try
            {
                var all = Resources.FindObjectsOfTypeAll<MultiplayerChatScript>();
                for (var i = 0; i < all.Length; i++)
                {
                    var script = all[i];
                    if (script != null && script.Widget != null &&
                        script.gameObject.activeInHierarchy)
                    {
                        SimpleTranslationPlugin.DebugLog(
                            "chat ui: re-installing on a rebuilt chat bar");
                        Install(script);
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "chat ui: alive check failed: " + ex);
            }
        }

        public static void CacheCanvas(Canvas canvas)
        {
            if (canvas != null)
            {
                SimpleTranslationPlugin.ChatCanvas = canvas;
            }
        }

        public static Jundroo.Juicy.IWidgetContext GetContext()
        {
            var root = _script != null ? _script.Widget : null;
            return root != null ? root.Context : null;
        }

        private static InputWidget GetInput()
        {
            var root = _script != null ? _script.Widget : null;
            return root != null ? root.FindWidget("chat-input") as InputWidget : null;
        }

        private static string ShortLanguage()
        {
            var lang = SimpleTranslationPlugin.Settings?.ReverseTargetLanguage?.Value;
            if (string.IsNullOrWhiteSpace(lang))
            {
                return "EN";
            }

            lang = lang.Trim();
            var dash = lang.IndexOf('-');
            var shortCode = dash > 0 ? lang.Substring(0, dash) : lang;
            return shortCode.ToUpperInvariant();
        }

        private static void CreateLanguageButton(MultiplayerChatScript script)
        {
            var inputForPanel = GetInput();
            if (inputForPanel == null)
            {
                SimpleTranslationPlugin.DebugLog("lang btn: chat-input not found");
                return;
            }

            var inputPanel = inputForPanel.Parent;
            if (inputPanel == null || inputPanel.Rect == null)
            {
                SimpleTranslationPlugin.DebugLog("lang btn: chat-input parent not found");
                return;
            }

            if (inputPanel.Rect.Find(ButtonName) != null)
            {
                return;
            }

            var inputWidget = GetInput();
            if (inputWidget != null && inputWidget.Padding != null)
            {
                var p = inputWidget.Padding;
                _padLeft = p.left;
                _padTop = p.top;
                _padBottom = p.bottom;
                inputWidget.Padding = new RectOffset(
                    _padLeft, DesiredRightPadding, _padTop, _padBottom);
            }

            // Make room: move the send button left, language button goes at the
            // far right of the input row. Both are pinned to the row's top edge
            // so growing the row taller does not drag them down.
            var sendButtons = inputPanel.FindWidgetsByClass("btn-flight");
            if (sendButtons != null && sendButtons.Count > 0 && sendButtons[0] != null &&
                sendButtons[0].Rect != null)
            {
                var sendWidget = sendButtons[0];
                var sendRect = sendWidget.Rect;
                // Keep the native x (the send button stays the right-most
                // control); only pin it to the top edge.
                var sendX = sendRect.anchoredPosition.x;
                _sendButtonSize = sendRect.sizeDelta;
                if (_sendButtonSize.x < 8f || _sendButtonSize.y < 8f)
                {
                    _sendButtonSize = new Vector2(40f, 40f);
                }

                // Drop the anchor/position entries so a style refresh cannot
                // yank the button back to MiddleRight and force a relayout.
                ChatLayout.DetachRectStyle(sendWidget);
                PinToTop(sendRect, sendX);
                _sendButtonRect = sendRect;

                // The XML omits type="Simple" for this one button, so its
                // circle sprite renders as a 9-slice with a compressed border
                // (rounded square instead of a circle). Take over the type.
                var sendImage = sendRect.GetComponent<Image>();
                if (sendImage != null)
                {
                    _sendButtonImage = sendImage;
                    SimpleTranslationPlugin.DebugLog(
                        "send button: type=" + sendImage.type
                        + " sprite=" + (sendImage.sprite != null ? sendImage.sprite.name : "null")
                        + " border=" + (sendImage.sprite != null ? sendImage.sprite.border : Vector4.zero)
                        + " ppuMult=" + sendImage.pixelsPerUnitMultiplier
                        + " size=" + sendRect.rect.size);
                    EnsureSendButtonShape();
                }
            }

            var go = new GameObject(ButtonName);
            var rect = go.AddComponent<RectTransform>();
            rect.SetParent(inputPanel.Rect, false);
            // Top-right anchor: the button keeps its distance from the top of
            // the input row when the row grows downward.
            rect.anchorMin = new Vector2(1f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 0.5f);
            rect.sizeDelta = new Vector2(40f, 40f);
            rect.anchoredPosition = new Vector2(-48f, ButtonTopOffset);
            _langButtonRect = rect;

            CacheCanvas(rect.GetComponentInParent<Canvas>());

            var image = go.AddComponent<Image>();
            image.sprite = CircleSprite;
            image.color = new Color(1f, 1f, 1f, 0.22f);
            image.raycastTarget = true;

            var button = go.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => LanguageMenu.Open(GetContext(), ButtonScreenPosition(rect)));

            var textGo = new GameObject("Label");
            var textRect = textGo.AddComponent<RectTransform>();
            textRect.SetParent(rect, false);
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            _label = textGo.AddComponent<TextMeshProUGUI>();
            _label.font = TMP_Settings.defaultFontAsset;
            _label.fontSize = 16f;
            _label.alignment = TextAlignmentOptions.Center;
            _label.color = Color.white;
            _label.raycastTarget = false;
            _label.text = ShortLanguage();

            SimpleTranslationPlugin.Log?.LogInfo(
                "SimpleTranslation: language button installed (panel width="
                + Mathf.RoundToInt(inputPanel.Rect.rect.width) + ")");
        }

        /// <summary>
        /// TMP_InputField only scrolls when it has a vertical scrollbar. Build a
        /// slim UGUI scrollbar on the input row's right edge (styled like the
        /// chat scrollbar: translucent track + brighter handle).
        /// </summary>
        private static void CreateInputScrollbar()
        {
            var input = GetInput();
            if (input == null || input.Input == null || input.Rect == null)
            {
                return;
            }

            var parent = input.Rect;
            if (parent.Find("SimpleTranslationInputScrollbar") != null)
            {
                return;
            }

            var scrollbarGo = new GameObject("SimpleTranslationInputScrollbar");
            var scrollbarRect = scrollbarGo.AddComponent<RectTransform>();
            scrollbarRect.SetParent(parent, false);
            scrollbarRect.anchorMin = new Vector2(1f, 0f);
            scrollbarRect.anchorMax = new Vector2(1f, 1f);
            scrollbarRect.pivot = new Vector2(1f, 0.5f);
            scrollbarRect.sizeDelta = new Vector2(8f, 0f);
            scrollbarRect.anchoredPosition = new Vector2(-2f, 0f);

            var track = scrollbarGo.AddComponent<Image>();
            track.color = new Color(0f, 0f, 0f, 0.25f);
            track.raycastTarget = true;

            var handleGo = new GameObject("Handle");
            var handleRect = handleGo.AddComponent<RectTransform>();
            handleRect.SetParent(scrollbarRect, false);
            handleRect.anchorMin = Vector2.zero;
            handleRect.anchorMax = Vector2.one;
            handleRect.offsetMin = Vector2.zero;
            handleRect.offsetMax = Vector2.zero;

            var handleImage = handleGo.AddComponent<Image>();
            handleImage.color = new Color(1f, 1f, 1f, 0.45f);
            handleImage.raycastTarget = true;

            var scrollbar = scrollbarGo.AddComponent<Scrollbar>();
            scrollbar.handleRect = handleRect;
            scrollbar.targetGraphic = handleImage;
            scrollbar.direction = Scrollbar.Direction.BottomToTop;

            _inputScrollbar = scrollbar;
            scrollbar.gameObject.SetActive(false);
            input.Input.verticalScrollbar = scrollbar;
            input.Input.scrollSensitivity = 20f;

            SimpleTranslationPlugin.DebugLog("input scrollbar installed");
        }

        private static Vector2 ButtonScreenPosition(RectTransform rect)
        {
            if (rect == null)
            {
                return new Vector2(Screen.width - 120f, Screen.height - 120f);
            }

            var world = rect.position;
            var screen = RectTransformUtility.WorldToScreenPoint(null, world);
            // IMGUI is top-left origin; clamp so a stale button rect can never
            // place the native panel off screen.
            return new Vector2(
                Mathf.Clamp(screen.x, 60f, Screen.width - 60f),
                Mathf.Clamp(Screen.height - screen.y, 60f, Screen.height - 60f));
        }

        private static Sprite CreateCircleSprite()
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };

            var pixels = new Color32[size * size];
            var radius = size / 2f;
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var dx = x - radius + 0.5f;
                    var dy = y - radius + 0.5f;
                    var inside = dx * dx + dy * dy <= radius * radius;
                    pixels[y * size + x] = inside
                        ? new Color32(255, 255, 255, 255)
                        : new Color32(255, 255, 255, 0);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}
