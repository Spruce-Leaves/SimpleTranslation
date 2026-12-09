using System;
using System.Collections.Generic;
using Jundroo.Juicy.Widgets;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SimpleTranslation
{
    /// <summary>
    /// Overlay icons for translation state:
    ///   - chat rows: nothing while translating; on failure a red cross plus a
    ///     one-line error, placed where the translation itself would appear:
    ///     below the original for bilingual, after "Name&gt; " for overwrite and
    ///     in the translation bubble for bubble mode. Left click retries, right
    ///     click copies the full error;
    ///   - reverse translation: a blue ring whose alpha fades from 100% to 10%
    ///     around the circumference, so rotation is visible; failures show an
    ///     equal-sized red ring instead.
    ///
    /// Views are parented to the chat row rect / language button rect, so they
    /// follow scrolling, layout and the panel's visibility. The error width is
    /// recomputed every frame from the row width, so resizing the chat box (or
    /// switching display mode) re-truncates the message instead of keeping a
    /// fixed character count.
    /// </summary>
    internal static class ChatStatusOverlay
    {
        private static readonly Color Blue = new Color(0.32f, 0.66f, 1f, 1f);
        private static readonly Color Red = new Color(1f, 0.36f, 0.36f, 0.95f);

        private const float CrossSize = 16f;
        private const float LabelGap = 3f;
        private const float RightMargin = 22f;

        private sealed class RowState
        {
            public bool Pending;
            public string Error;
            public string Name;
            public ChatTranslationMode Mode;
            public readonly List<Widget> Rows = new List<Widget>();
            public readonly List<RowView> Views = new List<RowView>();
        }

        private sealed class RowView
        {
            public Widget Row;
            public string Original;
            public RectTransform IconRect;
            public Image Icon;
            public RectTransform TextRect;
            public TextMeshProUGUI Label;
            public ErrorClickHandler Click;
            public Button RowButton;
            public string FullError;
            public float LastWidth = float.NaN;
            public ChatTranslationMode LastMode = (ChatTranslationMode)(-1);
        }

        private static readonly Dictionary<string, RowState> States =
            new Dictionary<string, RowState>();

        private static RectTransform _reverseRoot;
        private static Image _reverseIcon;
        private static StatusSpinner _reverseSpinner;

        private static Sprite _ringSprite;
        private static Sprite _tailRingSprite;
        private static Sprite _crossSprite;

        private static ChatTranslationMode _lastMode;
        private static bool _modeKnown;

        /// <summary>Failure text for a message, or null when it is not failed.</summary>
        public static string GetError(string original)
        {
            if (string.IsNullOrEmpty(original))
            {
                return null;
            }

            return States.TryGetValue(original, out var state) ? state.Error : null;
        }

        /// <summary>Marks a message as queued for translation (no icon shown).</summary>
        public static void SetPending(string original)
        {
            if (string.IsNullOrEmpty(original))
            {
                return;
            }

            var state = GetState(original);
            state.Pending = true;
            state.Error = null;
            DestroyViews(state);
        }

        /// <summary>Called when a chat row widget has been created.</summary>
        public static void Attach(Widget row, string original, string name)
        {
            if (row == null || row.Rect == null || string.IsNullOrEmpty(original))
            {
                return;
            }

            var state = GetState(original);
            if (!state.Rows.Contains(row))
            {
                state.Rows.Add(row);
            }

            if (!string.IsNullOrEmpty(name))
            {
                state.Name = name;
            }

            if (!state.Pending && !string.IsNullOrEmpty(state.Error))
            {
                CreateView(row, original, state);
            }
        }

        /// <summary>Translation finished: drop any failure view for the row.</summary>
        public static void Succeed(string original)
        {
            if (string.IsNullOrEmpty(original))
            {
                return;
            }

            if (States.TryGetValue(original, out var state))
            {
                DestroyViews(state);
                States.Remove(original);
            }
        }

        /// <summary>Translation failed: show the cross and error where the translation would be.</summary>
        public static void Fail(string original, string error, ChatTranslationMode mode)
        {
            if (string.IsNullOrEmpty(original))
            {
                return;
            }

            var state = GetState(original);
            state.Pending = false;
            state.Error = string.IsNullOrEmpty(error) ? "translation failed" : error;
            state.Mode = mode;
            state.Rows.RemoveAll(row => row == null);

            for (var i = 0; i < state.Rows.Count; i++)
            {
                CreateView(state.Rows[i], original, state);
            }
        }

        /// <summary>Requeues the message after a failure.</summary>
        public static void Retry(string original)
        {
            var service = SimpleTranslationPlugin.Translations;
            if (service == null || string.IsNullOrEmpty(original))
            {
                return;
            }

            var state = GetState(original);
            state.Pending = true;
            state.Error = null;
            DestroyViews(state);
            service.Enqueue(original);
        }

        /// <summary>
        /// Per-frame upkeep: re-layout when the row width changes (the error is
        /// truncated to the live chat width) and rebuild the views when the
        /// display mode changes (the failure moves between row / bubble).
        /// </summary>
        public static void Tick()
        {
            var settings = SimpleTranslationPlugin.Settings;
            var mode = settings != null ? settings.ResolveMode() : ChatTranslationMode.Overwrite;
            var modeChanged = !_modeKnown || mode != _lastMode;
            if (modeChanged)
            {
                _lastMode = mode;
                _modeKnown = true;
            }

            foreach (var pair in States)
            {
                var state = pair.Value;
                if (state.Pending || string.IsNullOrEmpty(state.Error))
                {
                    continue;
                }

                if (modeChanged && state.Mode != mode)
                {
                    state.Mode = mode;
                    DestroyViews(state);
                    for (var i = 0; i < state.Rows.Count; i++)
                    {
                        CreateView(state.Rows[i], pair.Key, state);
                    }
                }

                for (var i = 0; i < state.Views.Count; i++)
                {
                    var view = state.Views[i];
                    if (view.Row == null || view.Row.Rect == null)
                    {
                        continue;
                    }

                    if (Mathf.Abs(view.Row.Rect.rect.width - view.LastWidth) > 0.5f ||
                        view.LastMode != state.Mode)
                    {
                        Layout(view, state);
                    }
                }
            }

            if (modeChanged)
            {
                // Bubble mode reads the failure from the state, so the tooltip
                // has to be rebuilt when the mode changes.
                ChatRowRegistry.ApplyAll();
            }
        }

        /// <summary>Drops rows/views whose widgets were destroyed.</summary>
        public static void Cleanup()
        {
            var dead = new List<string>();
            foreach (var pair in States)
            {
                pair.Value.Rows.RemoveAll(row => row == null);
                pair.Value.Views.RemoveAll(view => view.Row == null);
                if (pair.Value.Rows.Count == 0 && pair.Value.Views.Count == 0)
                {
                    dead.Add(pair.Key);
                }
            }

            for (var i = 0; i < dead.Count; i++)
            {
                States.Remove(dead[i]);
            }
        }

        // ---------------------------------------------------------------- reverse

        public static void ShowReverseSpinner(RectTransform buttonRect)
        {
            EnsureReverse(buttonRect);
            if (_reverseRoot == null)
            {
                return;
            }

            _reverseRoot.gameObject.SetActive(true);
            if (_reverseIcon != null)
            {
                _reverseIcon.sprite = TailRingSprite;
                _reverseIcon.color = Blue;
            }

            if (_reverseSpinner != null)
            {
                _reverseSpinner.enabled = true;
            }

            _reverseRoot.localRotation = Quaternion.identity;
        }

        public static void ShowReverseFailure(RectTransform buttonRect, string error)
        {
            EnsureReverse(buttonRect);
            if (_reverseRoot == null)
            {
                return;
            }

            _reverseRoot.gameObject.SetActive(true);
            if (_reverseIcon != null)
            {
                _reverseIcon.sprite = RingSprite;
                _reverseIcon.color = Red;
            }

            if (_reverseSpinner != null)
            {
                _reverseSpinner.enabled = false;
            }

            _reverseRoot.localRotation = Quaternion.identity;
        }

        public static void HideReverse()
        {
            if (_reverseRoot != null)
            {
                _reverseRoot.gameObject.SetActive(false);
            }
        }

        private static void EnsureReverse(RectTransform buttonRect)
        {
            if (buttonRect == null)
            {
                return;
            }

            if (_reverseRoot != null && _reverseRoot.parent == buttonRect)
            {
                return;
            }

            if (_reverseRoot != null)
            {
                UnityEngine.Object.Destroy(_reverseRoot.gameObject);
                _reverseRoot = null;
            }

            var go = new GameObject("SimpleTranslationReverseStatus");
            var rect = go.AddComponent<RectTransform>();
            rect.SetParent(buttonRect, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            // Slightly larger than the button: the ring's stroke should reach
            // the button's outer edge instead of sitting a few pixels inside.
            rect.offsetMin = new Vector2(-2f, -2f);
            rect.offsetMax = new Vector2(2f, 2f);

            _reverseRoot = rect;
            _reverseIcon = go.AddComponent<Image>();
            _reverseIcon.sprite = TailRingSprite;
            _reverseIcon.color = Blue;
            _reverseIcon.raycastTarget = false;
            _reverseSpinner = go.AddComponent<StatusSpinner>();
            go.SetActive(false);
        }

        // ------------------------------------------------------------- row views

        private static RowState GetState(string original)
        {
            if (!States.TryGetValue(original, out var state))
            {
                state = new RowState();
                States[original] = state;
            }

            return state;
        }

        private static RowView FindView(RowState state, Widget row)
        {
            for (var i = 0; i < state.Views.Count; i++)
            {
                if (state.Views[i].Row == row)
                {
                    return state.Views[i];
                }
            }

            return null;
        }

        private static void CreateView(Widget row, string original, RowState state)
        {
            if (row == null || row.Rect == null || string.IsNullOrEmpty(state.Error))
            {
                return;
            }

            var view = FindView(state, row);
            if (view == null)
            {
                view = new RowView
                {
                    Row = row,
                    Original = original,
                };
                state.Views.Add(view);
            }

            view.FullError = state.Error;

            if (state.Mode == ChatTranslationMode.Bubble)
            {
                // Bubble mode shows the failure in the tooltip; the row only
                // needs a click surface for retry / copy.
                EnsureRowHandler(view);
                view.LastWidth = row.Rect.rect.width;
                view.LastMode = state.Mode;
                return;
            }

            if (view.IconRect == null)
            {
                CreateIcon(view);
            }

            if (view.TextRect == null)
            {
                CreateLabel(view);
            }

            Layout(view, state);
        }

        private static void CreateIcon(RowView view)
        {
            try
            {
                var go = new GameObject("SimpleTranslationStatus");
                var rect = go.AddComponent<RectTransform>();
                rect.SetParent(view.Row.Rect, false);
                rect.sizeDelta = new Vector2(CrossSize, CrossSize);

                var icon = go.AddComponent<Image>();
                icon.sprite = CrossSprite;
                icon.color = Red;
                icon.raycastTarget = true;

                var button = go.AddComponent<Button>();
                button.targetGraphic = icon;
                button.transition = Selectable.Transition.None;
                button.onClick.AddListener(() => Retry(view.Original));

                view.IconRect = rect;
                view.Icon = icon;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog("status overlay: icon failed: " + ex.Message);
            }
        }

        private static void CreateLabel(RowView view)
        {
            try
            {
                var go = new GameObject("SimpleTranslationError");
                var rect = go.AddComponent<RectTransform>();
                rect.SetParent(view.Row.Rect, false);
                rect.sizeDelta = new Vector2(420f, CrossSize);

                var text = go.AddComponent<TextMeshProUGUI>();
                text.font = TMP_Settings.defaultFontAsset;
                text.fontSize = 11f;
                text.color = Red;
                text.alignment = TextAlignmentOptions.MidlineLeft;
                text.raycastTarget = true;
                text.overflowMode = TextOverflowModes.Overflow;
                text.textWrappingMode = TextWrappingModes.NoWrap;

                var button = go.AddComponent<Button>();
                button.targetGraphic = text;
                button.transition = Selectable.Transition.None;
                button.onClick.AddListener(() => Retry(view.Original));

                var click = go.AddComponent<ErrorClickHandler>();
                click.Error = view.FullError;
                click.Label = text;

                view.TextRect = rect;
                view.Label = text;
                view.Click = click;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog("status overlay: label failed: " + ex.Message);
            }
        }

        /// <summary>
        /// Bubble mode has no in-row error text, so the whole row doubles as the
        /// retry (left) / copy (right) surface.
        /// </summary>
        private static void EnsureRowHandler(RowView view)
        {
            try
            {
                var go = view.Row.gameObject;
                var handler = go.GetComponent<ErrorClickHandler>();
                if (handler == null)
                {
                    handler = go.AddComponent<ErrorClickHandler>();
                }

                handler.Error = view.FullError;
                handler.Label = null;
                view.Click = handler;

                var button = go.GetComponent<Button>();
                if (button == null)
                {
                    button = go.AddComponent<Button>();
                    button.transition = Selectable.Transition.None;
                }

                button.onClick.RemoveAllListeners();
                button.onClick.AddListener(() => Retry(view.Original));
                view.RowButton = button;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog("status overlay: row handler failed: " + ex.Message);
            }
        }

        private static void Layout(RowView view, RowState state)
        {
            if (view.Row == null || view.Row.Rect == null || state.Mode == ChatTranslationMode.Bubble)
            {
                return;
            }

            var textWidget = view.Row as TextWidget;
            if (textWidget == null)
            {
                textWidget = view.Row.GetComponentInChildren<TextWidget>();
            }

            if (!ChatDisplay.TryMeasure(textWidget, state.Name, view.Original, out var metrics))
            {
                return;
            }

            var nameWraps = false;
            var settings = SimpleTranslationPlugin.Settings;
            if (settings != null && settings.NameWrapThreshold.Value > 0 &&
                !string.IsNullOrEmpty(state.Name) &&
                state.Name.Length > settings.NameWrapThreshold.Value)
            {
                nameWraps = true;
            }

            float x;
            float y;
            switch (state.Mode)
            {
                case ChatTranslationMode.Bilingual:
                    x = metrics.IndentPixels;
                    y = metrics.OriginalLines * metrics.LineHeight;
                    break;
                default:
                    if (nameWraps)
                    {
                        x = 0f;
                        y = metrics.LineHeight;
                    }
                    else
                    {
                        x = metrics.NameWidth;
                        y = 0f;
                    }

                    break;
            }

            var available = Mathf.Max(30f, metrics.LineWidth - x - RightMargin);

            if (view.IconRect != null)
            {
                view.IconRect.anchorMin = new Vector2(0f, 1f);
                view.IconRect.anchorMax = new Vector2(0f, 1f);
                view.IconRect.pivot = new Vector2(0f, 1f);
                view.IconRect.anchoredPosition = new Vector2(x, -y);
            }

            if (view.TextRect != null && view.Label != null)
            {
                var labelX = view.IconRect != null ? x + CrossSize + LabelGap : x;
                var labelWidth = Mathf.Max(30f, available - (labelX - x));

                view.TextRect.anchorMin = new Vector2(0f, 1f);
                view.TextRect.anchorMax = new Vector2(0f, 1f);
                view.TextRect.pivot = new Vector2(0f, 1f);
                view.TextRect.anchoredPosition = new Vector2(labelX, -y);
                view.TextRect.sizeDelta = new Vector2(labelWidth, CrossSize);

                var fitted = Fit(view.Label, view.FullError, labelWidth);
                if (!string.Equals(view.Label.text, fitted, StringComparison.Ordinal))
                {
                    view.Label.text = fitted;
                }
            }

            if (view.Click != null)
            {
                view.Click.Error = view.FullError;
            }

            view.LastWidth = metrics.LineWidth;
            view.LastMode = state.Mode;
        }

        /// <summary>
        /// Fits the error to the live row width. Uses the label's own TMP so the
        /// result matches exactly what is drawn (the chat box can be resized at
        /// any time, so a fixed character count would overflow or leave a gap).
        /// </summary>
        private static string Fit(TMP_Text tmp, string text, float width)
        {
            if (tmp == null || string.IsNullOrEmpty(text))
            {
                return text;
            }

            text = text.Replace('\n', ' ').Replace('\r', ' ');
            if (width <= 10f)
            {
                return "…";
            }

            if (tmp.GetPreferredValues(text, 0f, 0f).x <= width)
            {
                return text;
            }

            const string ellipsis = "…";
            var low = 0;
            var high = text.Length;
            while (low < high)
            {
                var mid = (low + high + 1) / 2;
                var candidate = text.Substring(0, mid) + ellipsis;
                if (tmp.GetPreferredValues(candidate, 0f, 0f).x <= width)
                {
                    low = mid;
                }
                else
                {
                    high = mid - 1;
                }
            }

            return low > 0 ? text.Substring(0, low) + ellipsis : ellipsis;
        }

        private static void DestroyViews(RowState state)
        {
            for (var i = 0; i < state.Views.Count; i++)
            {
                var view = state.Views[i];
                if (view.IconRect != null)
                {
                    UnityEngine.Object.Destroy(view.IconRect.gameObject);
                }

                if (view.TextRect != null)
                {
                    UnityEngine.Object.Destroy(view.TextRect.gameObject);
                }

                RemoveRowHandler(view);
            }

            state.Views.Clear();
        }

        private static void RemoveRowHandler(RowView view)
        {
            try
            {
                if (view.Row == null)
                {
                    return;
                }

                var go = view.Row.gameObject;
                if (view.RowButton != null)
                {
                    UnityEngine.Object.Destroy(view.RowButton);
                    view.RowButton = null;
                }

                var handler = go.GetComponent<ErrorClickHandler>();
                if (handler != null)
                {
                    UnityEngine.Object.Destroy(handler);
                }
            }
            catch
            {
                // The row may already be gone.
            }
        }

        private static Sprite RingSprite
        {
            get
            {
                if (_ringSprite == null)
                {
                    _ringSprite = CreateRingSprite();
                }

                return _ringSprite;
            }
        }

        /// <summary>
        /// Ring whose alpha goes from 100% at one end to 10% at the other, so a
        /// rotating image reads as a moving comet tail instead of a static ring.
        /// </summary>
        private static Sprite TailRingSprite
        {
            get
            {
                if (_tailRingSprite == null)
                {
                    _tailRingSprite = CreateTailRingSprite();
                }

                return _tailRingSprite;
            }
        }

        private static Sprite CrossSprite
        {
            get
            {
                if (_crossSprite == null)
                {
                    _crossSprite = CreateCrossSprite();
                }

                return _crossSprite;
            }
        }

        private static Sprite CreateRingSprite()
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };

            var pixels = new Color32[size * size];
            var radius = size / 2f;
            var inner = radius * 0.62f;
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var dx = x - radius + 0.5f;
                    var dy = y - radius + 0.5f;
                    var distance = Mathf.Sqrt(dx * dx + dy * dy);
                    var inside = distance <= radius - 0.5f && distance >= inner;
                    pixels[y * size + x] = inside
                        ? new Color32(255, 255, 255, 255)
                        : new Color32(255, 255, 255, 0);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite CreateTailRingSprite()
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };

            var pixels = new Color32[size * size];
            var radius = size / 2f;
            var inner = radius * 0.62f;
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var dx = x - radius + 0.5f;
                    var dy = y - radius + 0.5f;
                    var distance = Mathf.Sqrt(dx * dx + dy * dy);
                    if (distance > radius - 0.5f || distance < inner)
                    {
                        pixels[y * size + x] = new Color32(255, 255, 255, 0);
                        continue;
                    }

                    // Sweep counter-clockwise: 100% alpha at the head, 10% at the tail.
                    var angle = Mathf.Atan2(dy, dx);
                    var t = (angle + Mathf.PI) / (2f * Mathf.PI);
                    var alpha = Mathf.Lerp(1f, 0.1f, t);
                    pixels[y * size + x] = new Color32(
                        255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite CreateCrossSprite()
        {
            const int size = 32;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };

            var pixels = new Color32[size * size];
            var thickness = 3.2f;
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var fx = x + 0.5f;
                    var fy = y + 0.5f;
                    var onDiagonal = Mathf.Abs(fx - fy) <= thickness ||
                                     Mathf.Abs(fx + fy - size) <= thickness;
                    var inset = fx >= 2.5f && fx <= size - 2.5f && fy >= 2.5f && fy <= size - 2.5f;
                    pixels[y * size + x] = onDiagonal && inset
                        ? new Color32(255, 255, 255, 255)
                        : new Color32(255, 255, 255, 0);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        }
    }

    /// <summary>
    /// Right click copies the full failure text; left click is handled by the
    /// Button on the same GameObject (retry).
    /// </summary>
    internal sealed class ErrorClickHandler : MonoBehaviour, IPointerClickHandler
    {
        public string Error;
        public TextMeshProUGUI Label;

        private string _restore;
        private float _restoreAt;
        private bool _pending;

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData == null || eventData.button != PointerEventData.InputButton.Right)
            {
                return;
            }

            if (string.IsNullOrEmpty(Error))
            {
                return;
            }

            try
            {
                GUIUtility.systemCopyBuffer = Error;
                SimpleTranslationPlugin.DebugLog("status overlay: error copied to clipboard");
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog("status overlay: copy failed: " + ex.Message);
            }

            if (Label != null)
            {
                if (!_pending)
                {
                    _restore = Label.text;
                }

                _pending = true;
                _restoreAt = Time.unscaledTime + 1.5f;
                Label.text = "已复制到剪贴板";
            }
        }

        private void Update()
        {
            if (!_pending || Time.unscaledTime < _restoreAt)
            {
                return;
            }

            _pending = false;
            if (Label != null && _restore != null)
            {
                Label.text = _restore;
            }
        }
    }

    internal sealed class StatusSpinner : MonoBehaviour
    {
        private void Update()
        {
            transform.Rotate(0f, 0f, -360f * Time.unscaledDeltaTime);
        }
    }
}
