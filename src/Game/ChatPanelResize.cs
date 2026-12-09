using System;
using System.Collections.Generic;
using Assets.Scripts.Flight.UI;
using Jundroo.Juicy.Widgets;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SimpleTranslation
{
    /// <summary>
    /// Adds a bottom-right resize grip to the native multiplayer chat panel.
    /// The chat box is an Empty (TopLeft anchor, 495x300) that contains the
    /// ScrollView + VerticalLayout "chat-messages"; the input row is a second
    /// Empty (MiddleLeft anchor, 450 wide). Dragging the grip changes the box
    /// width/height and the input row width; the size is saved to config and
    /// re-applied every time the chat panel is opened.
    /// </summary>
    internal static class ChatPanelResize
    {
        internal const string GripName = "SimpleTranslationResizeGrip";
        internal const string GripCornerName = "SimpleTranslationResizeCorner";
        internal const float GripCornerSize = 30f;
        internal const float MinWidth = 260f;
        internal const float MaxWidth = 2400f;
        internal const float MinHeight = 120f;
        internal const float MaxHeight = 1600f;

        private static readonly Dictionary<MultiplayerChatScript, ChatResizeHandle> Handles =
            new Dictionary<MultiplayerChatScript, ChatResizeHandle>();

        public static void Install(MultiplayerChatScript script)
        {
            try
            {
                var settings = SimpleTranslationPlugin.Settings;
                if (settings == null || !settings.ResizeEnabled.Value || script == null)
                {
                    return;
                }

                var root = script.Widget;
                if (root == null || root.Rect == null)
                {
                    return;
                }

                var panels = root.FindWidgetsByClass("chat-open-visible");
                if (panels == null || panels.Count < 2)
                {
                    SimpleTranslationPlugin.DebugLog("resize: chat panels not found");
                    return;
                }

                // Identify the input panel through chat-input's parent instead
                // of by pixel width: a narrow saved ChatWidth makes the input
                // panel thinner than 400px and the width heuristic would skip
                // the whole resize installation.
                var chatInput = root.FindWidget("chat-input");
                var inputPanelWidget = chatInput != null ? chatInput.Parent : null;
                Widget messagePanel = null;
                for (var i = 0; i < panels.Count; i++)
                {
                    var widget = panels[i];
                    if (widget == null || widget.Rect == null || ReferenceEquals(widget, inputPanelWidget))
                    {
                        continue;
                    }

                    messagePanel = widget;
                    break;
                }

                if (messagePanel == null || inputPanelWidget == null || inputPanelWidget.Rect == null)
                {
                    SimpleTranslationPlugin.DebugLog(
                        "resize: chat panels not found (count=" + panels.Count + ")");
                    return;
                }

                if (messagePanel.Rect.Find(GripName) != null)
                {
                    return; // already installed
                }

                // Stop the instance style from re-applying the prefab anchor /
                // size / position on every refresh.
                ChatLayout.DetachRectStyle(messagePanel);
                ChatLayout.DetachRectStyle(inputPanelWidget);

                var canvas = messagePanel.Rect.GetComponentInParent<Canvas>();
                var backgroundRect = FindPanelBackground(messagePanel);

                var go = new GameObject(GripName);
                var rect = go.AddComponent<RectTransform>();
                rect.SetParent(messagePanel.Rect, false);
                rect.anchorMin = new Vector2(1f, 0f);
                rect.anchorMax = new Vector2(1f, 0f);
                rect.pivot = new Vector2(1f, 0f);
                rect.sizeDelta = new Vector2(30f, 30f); // 4/3 of the old 22px grip
                rect.anchoredPosition = Vector2.zero; // right-angle sides flush with the panel edges

                var image = go.AddComponent<Image>();
                image.sprite = CreateTriangleSprite();
                image.color = new Color(1f, 1f, 1f, 0.18f);
                image.raycastTarget = true;

                // Background-coloured square drawn UNDER the chat background, so
                // the rounded bottom-right corner becomes square before the
                // translucent triangle is drawn on top. It has to sit below the
                // background: a patch on top blends with the background's own
                // alpha and shows up as a dark block in bright scenes.
                var cornerGo = new GameObject(GripCornerName);
                var cornerRect = cornerGo.AddComponent<RectTransform>();
                var cornerParent = backgroundRect != null && backgroundRect.parent != null
                    ? backgroundRect.parent as RectTransform
                    : messagePanel.Rect;
                cornerRect.SetParent(cornerParent, false);
                cornerRect.anchorMin = new Vector2(1f, 0f);
                cornerRect.anchorMax = new Vector2(1f, 0f);
                cornerRect.pivot = new Vector2(1f, 0f);
                cornerRect.sizeDelta = new Vector2(GripCornerSize, GripCornerSize);
                cornerRect.anchoredPosition = Vector2.zero;
                if (backgroundRect != null && cornerParent == backgroundRect.parent)
                {
                    cornerRect.SetSiblingIndex(backgroundRect.GetSiblingIndex());
                }

                if (!FillCornerPatch(cornerGo, backgroundRect, settings))
                {
                    SimpleTranslationPlugin.Log?.LogInfo(
                        "SimpleTranslation: resize corner patch skipped (no background colour; "
                        + "set Style/GripCornerColor to square the corner).");
                    UnityEngine.Object.Destroy(cornerGo);
                    cornerRect = null;
                }

                var handle = go.AddComponent<ChatResizeHandle>();
                handle.Initialize(
                    messagePanel.Rect,
                    inputPanelWidget.Rect,
                    chatInput != null ? chatInput.Rect : null,
                    backgroundRect,
                    rect,
                    cornerRect,
                    canvas,
                    settings);

                Handles[script] = handle;
                SimpleTranslationPlugin.DebugLog("resize: grip installed");
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "SimpleTranslation: installing chat resize failed: " + ex);
            }
        }

        /// <summary>
        /// Re-applies the saved size. Chat open/close runs an animation that can
        /// overwrite sizeDelta, so the handle also re-applies once after it ends.
        /// </summary>
        public static void Apply(MultiplayerChatScript script)
        {
            if (script == null)
            {
                return;
            }

            if (Handles.TryGetValue(script, out var handle) && handle != null)
            {
                handle.Reapply();
            }
        }

        /// <summary>
        /// The visible chat box is the "chat-background" image, whose style
        /// uses margin="-5 -10" and therefore sticks out past the panel rect.
        /// The grip must sit on that outer corner, otherwise its right angle
        /// floats inside the rounded corner and leaves a dark band along the
        /// right and bottom edges.
        /// </summary>
        private static RectTransform FindPanelBackground(Widget panel)
        {
            try
            {
                var images = panel != null ? panel.FindWidgetsByClass("chat-background") : null;
                if (images != null)
                {
                    for (var i = 0; i < images.Count; i++)
                    {
                        var image = images[i];
                        if (image != null && image.Rect != null)
                        {
                            return image.Rect;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog(
                    "resize: chat-background lookup failed: " + ex.Message);
            }

            return null;
        }

        /// <summary>
        /// Paints the corner patch with the chat background colour and returns
        /// false when no usable colour can be found (then no patch is drawn at
        /// all: a guessed colour looked like a dark block over the corner).
        /// </summary>
        private static bool FillCornerPatch(GameObject go, RectTransform background, PluginConfig settings)
        {
            var configured = settings != null ? settings.GripCornerColor.Value : null;
            if (!string.IsNullOrWhiteSpace(configured) &&
                ColorUtility.TryParseHtmlString(configured.Trim(), out var parsed))
            {
                parsed.a = 1f;
                var explicitImage = go.AddComponent<Image>();
                explicitImage.color = parsed;
                explicitImage.raycastTarget = false;
                SimpleTranslationPlugin.Log?.LogInfo(
                    "SimpleTranslation: resize corner patch color=" + parsed);
                return true;
            }

            var backgroundImage = background != null ? background.GetComponent<Image>() : null;
            if (backgroundImage == null)
            {
                return false;
            }

            // Tinted background: the Image.color is the visible colour.
            var tint = backgroundImage.color;
            if (tint.a > 0.05f && !(tint.r > 0.92f && tint.g > 0.92f && tint.b > 0.92f))
            {
                tint.a = 1f;
                var tintImage = go.AddComponent<Image>();
                tintImage.color = tint;
                tintImage.raycastTarget = false;
                SimpleTranslationPlugin.Log?.LogInfo(
                    "SimpleTranslation: resize corner patch tint=" + tint);
                return true;
            }

            // The colour lives in the sprite (Image.color is white): sample one
            // pixel through RawImage.uvRect, which works on non-readable
            // textures because the GPU does the sampling.
            var sprite = backgroundImage.sprite;
            if (sprite != null && sprite.texture != null)
            {
                var rect = sprite.textureRect;
                var texture = sprite.texture;
                if (rect.width >= 2f && rect.height >= 2f)
                {
                    var raw = go.AddComponent<RawImage>();
                    raw.texture = texture;
                    raw.uvRect = new Rect(
                        (rect.x + rect.width * 0.5f) / texture.width,
                        (rect.y + rect.height * 0.5f) / texture.height,
                        1f / texture.width,
                        1f / texture.height);
                    raw.color = Color.white;
                    raw.raycastTarget = false;
                    SimpleTranslationPlugin.Log?.LogInfo(
                        "SimpleTranslation: resize corner patch sampled sprite pixel");
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Right triangle, bottom-right half of the square cut by the
        /// top-right to bottom-left diagonal. Kept procedural so no asset file
        /// is needed and the color matches the old square grip.
        /// </summary>
        private static Sprite CreateTriangleSprite()
        {
            const int size = 32;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };

            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var inside = x >= y; // bottom-right half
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

    internal sealed class ChatResizeHandle : MonoBehaviour,
        IPointerDownHandler, IDragHandler, IEndDragHandler
    {
        private RectTransform _messagePanel;
        private RectTransform _inputPanel;
        private RectTransform _chatInput;
        private RectTransform _gripRect;
        private RectTransform _cornerRect;
        private RectTransform _backgroundRect;
        private Canvas _canvas;
        private PluginConfig _settings;
        private Vector2 _startSize;
        private Vector2 _startPointer;
        private bool _loggedGrip;

        // GetWorldCorners needs an array; cache it so the per-frame flush does
        // not allocate (0 = bottom-left, 3 = bottom-right).
        private readonly Vector3[] _corners = new Vector3[4];

        public void Initialize(
            RectTransform messagePanel,
            RectTransform inputPanel,
            RectTransform chatInput,
            RectTransform background,
            RectTransform grip,
            RectTransform corner,
            Canvas canvas,
            PluginConfig settings)
        {
            _messagePanel = messagePanel;
            _inputPanel = inputPanel;
            _chatInput = chatInput;
            _backgroundRect = background;
            _gripRect = grip;
            _cornerRect = corner;
            _canvas = canvas;
            _settings = settings;

            FlushGrip();
            ApplySize(new Vector2(settings.ChatWidth.Value, settings.ChatHeight.Value));
        }

        private bool _dragging;

        public void Reapply()
        {
            if (_settings == null)
            {
                return;
            }

            ApplySize(SavedSize());
        }

        // Style passes and layout animations can write the rects at any time;
        // re-assert the saved size every frame (the Ensure* helpers bail out
        // when nothing drifted). While the grip is being dragged, OnDrag owns
        // the size and the saved config is updated on release.
        private void LateUpdate()
        {
            FlushGrip();

            if (_settings == null || _messagePanel == null || _dragging)
            {
                return;
            }

            // Flag (not a timeout): while the input splitter is held the saved
            // size is stale, so re-applying it mid-drag made the box jump.
            if (ChatInputResize.InputDragging)
            {
                return;
            }

            ApplySize(SavedSize());
        }

        /// <summary>
        /// Pins the grip's right-angle corner to the bottom-right corner of the
        /// visible chat background. The background image overhangs the panel
        /// rect (the style's negative margin), and the panel corner itself is
        /// rounded, so a grip anchored to the panel rect leaves a gap on both
        /// edges. The offset is derived from the background's actual rect so it
        /// stays correct for any theme/margin.
        /// </summary>
        private void FlushGrip()
        {
            var grip = _gripRect;
            var panel = _messagePanel;
            if (grip == null || panel == null)
            {
                return;
            }

            var offset = Vector2.zero;
            if (_backgroundRect != null)
            {
                _backgroundRect.GetWorldCorners(_corners);
                var local = panel.InverseTransformPoint(_corners[3]);
                var rect = panel.rect;
                offset = new Vector2(local.x - rect.xMax, local.y - rect.yMin);
            }

            if (!_loggedGrip)
            {
                _loggedGrip = true;
                SimpleTranslationPlugin.DebugLog(
                    "resize: grip offset=" + offset.ToString("F1")
                    + " panel=" + panel.rect
                    + " background=" + (_backgroundRect != null ? _backgroundRect.rect.ToString() : "none"));
            }

            var pos = grip.anchoredPosition;
            if (Vector2.Distance(pos, offset) > 0.1f)
            {
                grip.anchoredPosition = offset;
            }

            // Keep the corner patch on the background's bottom-right corner.
            // It lives under the background (different parent is possible), so
            // the position is derived from world corners instead of the grip.
            if (_cornerRect != null && _backgroundRect != null)
            {
                var parent = _cornerRect.parent as RectTransform;
                if (parent != null)
                {
                    _backgroundRect.GetWorldCorners(_corners);
                    var local = parent.InverseTransformPoint(_corners[3]);
                    var parentRect = parent.rect;
                    var target = new Vector2(local.x - parentRect.xMax, local.y - parentRect.yMin);
                    if (Vector2.Distance(_cornerRect.anchoredPosition, target) > 0.1f)
                    {
                        _cornerRect.anchoredPosition = target;
                    }
                }
            }
        }

        private Vector2 SavedSize()
        {
            return new Vector2(_settings.ChatWidth.Value, _settings.ChatHeight.Value);
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_messagePanel == null)
            {
                return;
            }

            _dragging = true;
            // Stop the input splitter from re-asserting its own height while
            // this drag owns the message box. The two flags are mutually
            // exclusive, so a lost end-drag event cannot freeze both.
            ChatInputResize.InputDragging = false;
            ChatInputResize.CornerDragging = true;

            // The rect height already had the input-row growth subtracted.
            // Drag against the configured base height instead, otherwise the
            // first drag frame shaves the reduction off a second time.
            _startSize = new Vector2(
                _messagePanel.rect.width,
                _messagePanel.rect.height + ChatInputResize.GetHeightReduction());
            _startPointer = eventData.position;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_messagePanel == null)
            {
                return;
            }

            var scale = _canvas != null && _canvas.rootCanvas != null
                ? Mathf.Max(0.01f, _canvas.rootCanvas.scaleFactor)
                : 1f;

            var dx = (eventData.position.x - _startPointer.x) / scale;
            var dy = (eventData.position.y - _startPointer.y) / scale;

            var reduction = ChatInputResize.GetHeightReduction();
            var minBase = Mathf.Max(
                ChatPanelResize.MinHeight,
                ChatLayout.MinMessageHeight + reduction);

            var size = new Vector2(
                Mathf.Clamp(_startSize.x + dx, ChatPanelResize.MinWidth, ChatPanelResize.MaxWidth),
                Mathf.Clamp(_startSize.y - dy, minBase, ChatPanelResize.MaxHeight));

            ApplySize(size);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            _dragging = false;
            ChatInputResize.CornerDragging = false;

            if (_settings == null || _messagePanel == null)
            {
                return;
            }

            _settings.ChatWidth.Value = _messagePanel.rect.width;
            // Store the height as if the input row had one line, so the
            // splitter and the corner grip agree when the chat reopens.
            _settings.ChatHeight.Value = _messagePanel.rect.height
                + ChatInputResize.GetHeightReduction();

            try
            {
                _settings.File.Save();
            }
            catch
            {
                // ignored
            }

            ApplySize(SavedSize());
        }

        private void OnDisable()
        {
            _dragging = false;
            ChatInputResize.CornerDragging = false;
        }

        private void OnDestroy()
        {
            ChatInputResize.CornerDragging = false;
        }

        private void ApplySize(Vector2 size)
        {
            if (_messagePanel != null)
            {
                // Height is the configured box height minus the rows the input
                // row has grown by, so both the corner drag and the splitter
                // agree on the same message-box height. Keep the top edge put:
                // the box hangs from the top of the screen, only its bottom
                // edge follows the pointer.
                var reduction = ChatInputResize.GetHeightReduction();
                var messageHeight = Mathf.Max(
                    ChatLayout.MinMessageHeight, size.y - reduction);
                var top = ChatLayout.TopEdge(_messagePanel);

                var messageWidget = _messagePanel.GetComponent<Widget>();
                if (messageWidget != null)
                {
                    ChatLayout.ApplyPanel(
                        messageWidget,
                        ChatLayout.TopLeftAnchor,
                        ChatLayout.TopLeftPivot,
                        size.x,
                        messageHeight,
                        top);
                }
                else
                {
                    _messagePanel.sizeDelta = new Vector2(
                        size.x, messageHeight);
                }
            }

            if (_inputPanel != null)
            {
                var inputWidth = Mathf.Max(ChatPanelResize.MinWidth - 45f, size.x - 45f);
                var inputWidget = _inputPanel.GetComponent<Widget>();
                if (inputWidget != null)
                {
                    // Width only: height/position belong to the input splitter,
                    // and writing them here made the two handles race (flicker).
                    ChatLayout.SetWidth(inputWidget, inputWidth);
                }
                else
                {
                    _inputPanel.sizeDelta = new Vector2(inputWidth, _inputPanel.sizeDelta.y);
                }
            }
        }
    }
}
