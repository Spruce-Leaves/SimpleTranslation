using System;
using System.Collections.Generic;
using Assets.Scripts.Flight.UI;
using Jundroo.Juicy.Widgets;
using Jundroo.Juicy.Widgets.Extra;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SimpleTranslation
{
    /// <summary>
    /// Draggable splitter between the chat message box and the input row. The
    /// input row is above the message box, so dragging it down makes the input
    /// grow downward (top anchored) and pushes the message box down / shrinks it
    /// so the total layout stays on screen. The line count survives closing.
    ///
    /// Height convention (shared with <see cref="ChatPanelResize"/>):
    ///   message height = ChatHeight - (InputLines - 1) * RowHeight
    /// where ChatHeight is the configured height at one input line. Both
    /// handles derive from the same number, so they cannot fight each other.
    /// </summary>
    internal static class ChatInputResize
    {
        internal const string GripName = "SimpleTranslationInputGrip";
        internal const int MinLines = 1;
        internal const int MaxLines = 8;

        /// <summary>
        /// Fallback line height, used until the TMP font is measured.
        /// </summary>
        internal const float DefaultLineHeight = 22f;

        /// <summary>
        /// Height of one rendered text line. The input row height follows
        ///   (native height - line height) + lines * line height.
        /// </summary>
        internal static float LineHeight = DefaultLineHeight;

        internal static float GetHeightReduction()
        {
            var settings = SimpleTranslationPlugin.Settings;
            var lines = settings != null && settings.InputLines != null
                ? settings.InputLines.Value
                : 1;
            return Mathf.Max(0, lines - 1) * LineHeight;
        }

        /// <summary>
        /// True while the corner grip owns the layout. The input splitter must
        /// not re-assert its own message-box height meanwhile.
        /// </summary>
        internal static bool CornerDragging;

        /// <summary>
        /// True while the input splitter owns the layout. The corner grip must
        /// not re-assert the saved box size meanwhile.
        ///
        /// These are plain flags on purpose: the old implementation used a
        /// 0.5s "suppress until" window refreshed by OnDrag, but OnDrag only
        /// fires while the pointer moves. Holding the mouse still past the
        /// window let the other handle re-apply the OLD saved size, which
        /// showed up as the box jumping a little while the button was still
        /// down.
        /// </summary>
        internal static bool InputDragging;

        private static readonly Dictionary<MultiplayerChatScript, ChatInputHandle> Handles =
            new Dictionary<MultiplayerChatScript, ChatInputHandle>();

        private static float MeasureLineHeight(InputWidget input)
        {
            try
            {
                var text = input != null ? input.TextMeshPro : null;
                var font = text != null ? text.font : null;
                if (font != null && font.faceInfo.pointSize > 0f)
                {
                    var height = text.fontSize *
                        (font.faceInfo.lineHeight / font.faceInfo.pointSize);
                    if (height > 4f && height < 200f)
                    {
                        return height;
                    }
                }
            }
            catch
            {
                // fall through to the default
            }

            return DefaultLineHeight;
        }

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

                var input = root.FindWidget("chat-input") as InputWidget;
                if (input == null || input.Parent == null || input.Parent.Rect == null)
                {
                    SimpleTranslationPlugin.DebugLog("input resize: chat-input/parent not found");
                    return;
                }

                LineHeight = MeasureLineHeight(input);
                var inputPanel = input.Parent;

                Widget messagePanel = null;
                var panels = root.FindWidgetsByClass("chat-open-visible");
                if (panels != null)
                {
                    for (var i = 0; i < panels.Count; i++)
                    {
                        var widget = panels[i];
                        if (widget == null || widget.Rect == null || ReferenceEquals(widget, inputPanel))
                        {
                            continue;
                        }

                        messagePanel = widget;
                        break;
                    }
                }

                if (messagePanel == null)
                {
                    SimpleTranslationPlugin.DebugLog("input resize: message panel not found");
                    return;
                }

                if (inputPanel.Rect.Find(GripName) != null)
                {
                    return;
                }

                // Take the rect-driving attributes out of the instance styles:
                // otherwise every style refresh re-applies the XML anchor /
                // height / position and the panels snap back to prefab size.
                ChatLayout.DetachRectStyle(inputPanel);
                ChatLayout.DetachRectStyle(messagePanel);
                ChatLayout.DetachRectStyle(input);

                // Native one-line height: measured from the input rect, with
                // a sane fallback while the layout is still inverted.
                var measured = input.Rect != null ? input.Rect.rect.height : 0f;
                var nativeHeight = measured > 8f && measured < 200f ? measured : 48f;

                var go = new GameObject(GripName);
                var rect = go.AddComponent<RectTransform>();
                rect.SetParent(inputPanel.Rect, false);
                // Bottom edge of the input row = the gap toward the message box.
                rect.anchorMin = new Vector2(0f, 0f);
                rect.anchorMax = new Vector2(1f, 0f);
                rect.pivot = new Vector2(0.5f, 0f);
                rect.sizeDelta = new Vector2(0f, 8f);
                rect.anchoredPosition = Vector2.zero;

                var image = go.AddComponent<Image>();
                image.color = new Color(1f, 1f, 1f, 0.12f);
                image.raycastTarget = true;

                var handle = go.AddComponent<ChatInputHandle>();
                handle.Initialize(
                    messagePanel.Rect, inputPanel.Rect, input, image,
                    nativeHeight, LineHeight, settings);
                Handles[script] = handle;

                SimpleTranslationPlugin.DebugLog(
                    "input resize: grip installed lineHeight=" + LineHeight.ToString("F2")
                    + " nativeHeight=" + nativeHeight.ToString("F1")
                    + " inputLines=" + settings.InputLines.Value
                    + " chatHeight=" + settings.ChatHeight.Value.ToString("F1")
                    + " inputRect=" + input.Rect.rect
                    + " inputPanelRect=" + inputPanel.Rect.rect
                    + " inputPanelAnchor=" + inputPanel.Rect.anchorMin.ToString("F2")
                    + ".." + inputPanel.Rect.anchorMax.ToString("F2")
                    + " inputPanelPivot=" + inputPanel.Rect.pivot.ToString("F2")
                    + " messageRect=" + messagePanel.Rect.rect
                    + " messagePivot=" + messagePanel.Rect.pivot.ToString("F2"));
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "SimpleTranslation: installing input resize failed: " + ex);
            }
        }

        public static void Apply(MultiplayerChatScript script)
        {
            if (script != null && Handles.TryGetValue(script, out var handle) && handle != null)
            {
                handle.Reapply();
            }
        }
    }

    internal sealed class ChatInputHandle : MonoBehaviour,
        IPointerDownHandler, IDragHandler, IEndDragHandler
    {
        private RectTransform _messagePanel;
        private RectTransform _inputPanel;
        private InputWidget _input;
        private PluginConfig _settings;
        private float _lineHeight;
        private float _inputBaseHeight;
        private float _inputBaseTop;
        private float _messageBaseTop;
        private float _startInputHeight;
        private Vector2 _startPointer;
        private int _lastLines = 1;
        private float _lastLabelHeight = float.NegativeInfinity;
        private bool _dragging;
        private int _loggedLines = -1;
        private bool _lastOverflow;
        private Image _gripImage;
        private float _lastLabelWidth = float.NegativeInfinity;

        public void Initialize(
            RectTransform messagePanel,
            RectTransform inputPanel,
            InputWidget input,
            Image gripImage,
            float nativeHeight,
            float lineHeight,
            PluginConfig settings)
        {
            _messagePanel = messagePanel;
            _inputPanel = inputPanel;
            _input = input;
            _gripImage = gripImage;
            _lineHeight = Mathf.Max(8f, lineHeight);
            _inputBaseHeight = Mathf.Max(_lineHeight, nativeHeight);
            _settings = settings;

            _inputBaseTop = ChatLayout.TopEdge(inputPanel);
            _messageBaseTop = ChatLayout.TopEdge(messagePanel);

            ApplyLines(settings.InputLines.Value);
        }

        public void Reapply()
        {
            if (_settings != null)
            {
                ApplyLines(_settings.InputLines.Value);
            }
        }

        // Style passes (hover, open/close) and layout animations can overwrite
        // the rects at any time, so keep the wanted state applied every frame
        // instead of only right after SetOpen. All writes go through the
        // ChatLayout Ensure* helpers, which are no-ops when nothing drifted.
        private void LateUpdate()
        {
            if (_settings == null)
            {
                return;
            }

            UpdateGripVisibility();

            if (_dragging)
            {
                return;
            }

            if (ChatInputResize.CornerDragging)
            {
                return;
            }

            ApplyLines(_settings.InputLines.Value);
        }

        // Alpha 0 still receives pointer events, so hiding the grip keeps the
        // drag area intact.
        private void UpdateGripVisibility()
        {
            if (_gripImage == null)
            {
                return;
            }

            var alpha = _settings.HideInputGrip.Value ? 0f : 0.12f;
            if (Mathf.Approximately(_gripImage.color.a, alpha))
            {
                return;
            }

            var color = _gripImage.color;
            color.a = alpha;
            _gripImage.color = color;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            _dragging = true;
            // The two handles are mutually exclusive; clearing the other flag
            // keeps a lost end-drag event from freezing both of them.
            ChatInputResize.CornerDragging = false;
            ChatInputResize.InputDragging = true;
            _startInputHeight = _inputPanel != null
                ? _inputPanel.rect.height
                : _inputBaseHeight;
            _startPointer = eventData.position;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_inputPanel == null)
            {
                return;
            }

            var canvas = GetComponentInParent<Canvas>();
            var scale = canvas != null && canvas.rootCanvas != null
                ? Mathf.Max(0.01f, canvas.rootCanvas.scaleFactor)
                : 1f;

            // Drag down (negative dy) to grow the input downward.
            var dy = (eventData.position.y - _startPointer.y) / scale;
            var minHeight = _inputBaseHeight;
            var maxHeight = _inputBaseHeight +
                (ChatInputResize.MaxLines - 1) * _lineHeight;
            var height = Mathf.Clamp(_startInputHeight - dy, minHeight, maxHeight);

            // Line n height = native height + (n - 1) * line height.
            var lines = Mathf.Clamp(
                Mathf.RoundToInt((height - _inputBaseHeight) / _lineHeight) + 1,
                ChatInputResize.MinLines,
                ChatInputResize.MaxLines);

            ApplyLines(lines);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            _dragging = false;
            ChatInputResize.InputDragging = false;

            if (_settings == null)
            {
                return;
            }

            _settings.InputLines.Value = _lastLines;

            try
            {
                _settings.File.Save();
            }
            catch
            {
                // ignored
            }

            // Re-apply with the committed line count right away so the box
            // does not shift on the frame after release.
            ApplyLines(_lastLines);
        }

        /// <summary>
        /// TMP keeps the viewport/text rects it had before the row was resized,
        /// which is why text stayed shifted after shrinking back to one line.
        /// Rebuild the three rects (child layout, viewport, text) before
        /// asking TMP to re-lay the label.
        /// </summary>
        private void RebuildInputTextLayout(DraggableInputField field)
        {
            if (field == null)
            {
                return;
            }

            try
            {
                var child = field.ChildLayout;
                if (child != null)
                {
                    var childRect = child.GetComponent<RectTransform>();
                    if (childRect != null)
                    {
                        LayoutRebuilder.ForceRebuildLayoutImmediate(childRect);
                    }
                }

                var viewport = field.textViewport;
                if (viewport != null)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(viewport);
                }

                var text = field.textComponent;
                if (text != null && text.rectTransform != null)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(text.rectTransform);
                }

                ChatUi.ResyncInputLayout(field);
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog("input layout rebuild failed: " + ex.Message);
            }
        }

        private void ApplyLines(int lines)
        {
            lines = Mathf.Clamp(lines, ChatInputResize.MinLines, ChatInputResize.MaxLines);
            _lastLines = lines;

            var delta = (lines - 1) * _lineHeight;
            var inputHeight = _inputBaseHeight + delta;

            if (lines != _loggedLines)
            {
                _loggedLines = lines;
                SimpleTranslationPlugin.DebugLog(
                    "input layout: lines=" + lines + " height=" + inputHeight.ToString("F2")
                    + " base=" + _inputBaseHeight.ToString("F2")
                    + " line=" + _lineHeight.ToString("F2"));
            }

            // Input row: fixed top edge, grows downward.
            var inputPanelChanged = false;
            var inputWidget = _inputPanel != null ? _inputPanel.GetComponent<Widget>() : null;
            if (inputWidget != null && _inputPanel != null)
            {
                inputPanelChanged = ChatLayout.ApplyPanel(
                    inputWidget,
                    ChatLayout.MiddleLeftAnchor,
                    ChatLayout.MiddleLeftPivot,
                    _inputPanel.rect.width,
                    inputHeight,
                    _inputBaseTop);
            }

            // chat-input is stretch anchored. Its class style carries a fixed
            // height that used to leave a negative sizeDelta, so force the rect
            // back to the parent size and nudge TMP when it had drifted.
            if (_input != null)
            {
                // Keep chat-input's style height in sync with the parent, so
                // a style refresh re-applies the same value instead of the
                // flight-input default (which produced a negative sizeDelta).
                ChatLayout.SetHeightStyle(_input, inputHeight);
                ChatUi.EnsureFloatingButtons();
                var paddingChanged = ChatUi.EnsureInputPadding(_input);
                ChatUi.EnsureInputBackground();
                var stretched = ChatLayout.EnforceStretch(_input);
                var inputField = _input.Input;
                if (inputField != null)
                {
                    var lineTypeChanged = false;
                    var lineType = lines > 1
                        ? TMP_InputField.LineType.MultiLineNewline
                        : TMP_InputField.LineType.SingleLine;
                    if (inputField.lineType != lineType)
                    {
                        inputField.lineType = lineType;
                        lineTypeChanged = true;
                    }

                    if (inputField.lineLimit != 0)
                    {
                        inputField.lineLimit = 0;
                    }

                    // Scrolling/scrollbar only when the text actually
                    // overflows the visible input area.
                    var overflow = lines > 1 && IsInputOverflowing(inputField);
                    var scrollbar = overflow ? ChatUi.GetInputScrollbar() : null;
                    var scrollbarChanged = false;
                    if (inputField.verticalScrollbar != scrollbar)
                    {
                        inputField.verticalScrollbar = scrollbar;
                        scrollbarChanged = true;
                    }

                    if (overflow != _lastOverflow)
                    {
                        _lastOverflow = overflow;
                        ChatUi.SetScrollbarVisible(overflow);
                    }

                    // One line: center the glyphs inside the row. Several
                    // lines: start at the top so overflow scrolls downward.
                    var text = inputField.textComponent;
                    var alignmentChanged = false;
                    if (text != null)
                    {
                        var alignment = lines > 1
                            ? TextAlignmentOptions.TopLeft
                            : TextAlignmentOptions.Left;
                        if (text.alignment != alignment)
                        {
                            text.alignment = alignment;
                            alignmentChanged = true;
                        }
                    }

                    var inputWidth = _inputPanel != null ? _inputPanel.rect.width : 0f;
                    // 0.5px tolerance: sub-pixel rect drift during a drag used
                    // to rebuild the layout every frame (visible flicker
                    // between full-width and button-clearing text).
                    var heightChanged = Mathf.Abs(_lastLabelHeight - inputHeight) > 0.5f;
                    var widthChanged = Mathf.Abs(_lastLabelWidth - inputWidth) > 0.5f;
                    if (heightChanged || widthChanged)
                    {
                        _lastLabelHeight = inputHeight;
                        _lastLabelWidth = inputWidth;
                        RebuildInputTextLayout(inputField);
                    }
                    else if (inputPanelChanged || paddingChanged || stretched ||
                             lineTypeChanged || alignmentChanged || scrollbarChanged)
                    {
                        // Style refreshes can move the input rect or padding for
                        // one frame and our restore makes the text relayout. The
                        // caret/selection mesh is separate from the text mesh and
                        // is not rebuilt by TMP for these rect changes, so resync
                        // it explicitly; otherwise the caret drifts off the text
                        // over a long session.
                        ChatUi.ResyncInputLayout(inputField);
                    }
                }
            }

            // Message box: top edge follows the grown input row, bottom edge
            // stays put (height shrinks by the same amount).
            var messageBaseHeight = _settings != null
                ? _settings.ChatHeight.Value
                : 300f;
            var messageHeight = Mathf.Max(
                ChatLayout.MinMessageHeight, messageBaseHeight - delta);

            var messageWidget = _messagePanel != null
                ? _messagePanel.GetComponent<Widget>()
                : null;
            if (messageWidget != null && _messagePanel != null)
            {
                var messageWidth = _settings != null
                    ? _settings.ChatWidth.Value
                    : _messagePanel.rect.width;
                ChatLayout.ApplyPanel(
                    messageWidget,
                    ChatLayout.TopLeftAnchor,
                    ChatLayout.TopLeftPivot,
                    messageWidth,
                    messageHeight,
                    _messageBaseTop - delta);
            }

        }

        private void OnDisable()
        {
            _dragging = false;
            ChatInputResize.InputDragging = false;
        }

        private void OnDestroy()
        {
            ChatInputResize.InputDragging = false;
        }

        private static bool IsInputOverflowing(DraggableInputField field)
        {
            if (field == null)
            {
                return false;
            }

            var text = field.textComponent;
            var viewport = field.textViewport;
            if (text == null || viewport == null)
            {
                return false;
            }

            return text.preferredHeight > viewport.rect.height + 1f;
        }
    }
}
