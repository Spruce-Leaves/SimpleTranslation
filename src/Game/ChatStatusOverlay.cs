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
    /// Translation status for chat rows and the reverse button.
    ///
    /// Failures are no longer drawn as separate labels (those always drifted
    /// from the real text metrics): the red cross and error are written into
    /// the row's own rich text by <see cref="ChatDisplay"/>, which inherits the
    /// chat font, line height, indent and wrapping. This class keeps the per
    /// message failure state, and turns the row into the click surface:
    /// left click retries, right click copies the full error to the clipboard.
    ///
    /// Reverse translation keeps the blue fading ring / red failure ring around
    /// the EN button.
    /// </summary>
    internal static class ChatStatusOverlay
    {
        private static readonly Color Blue = new Color(0.32f, 0.66f, 1f, 1f);
        private static readonly Color Red = new Color(1f, 0.36f, 0.36f, 0.95f);

        private sealed class RowState
        {
            public bool Pending;
            public string Error;
            public ChatTranslationMode Mode;
            public float LastWidth = float.NaN;
            public readonly List<Widget> Rows = new List<Widget>();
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
        private static bool _applyPending;
        private static float _applyAt;

        /// <summary>Failure text for a message, or null when it is not failed.</summary>
        public static string GetError(string original)
        {
            if (string.IsNullOrEmpty(original))
            {
                return null;
            }

            return States.TryGetValue(original, out var state) ? state.Error : null;
        }

        /// <summary>Marks a message as queued for translation.</summary>
        public static void SetPending(string original)
        {
            if (string.IsNullOrEmpty(original))
            {
                return;
            }

            var state = GetState(original);
            state.Pending = true;
            state.Error = null;
            RemoveHandlers(state);
        }

        /// <summary>Called when a chat row widget has been created.</summary>
        public static void Attach(Widget row, string original)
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

            if (!state.Pending && !string.IsNullOrEmpty(state.Error))
            {
                EnsureHandler(row, original, state.Error);
            }
        }

        /// <summary>Translation finished: drop the failure state for the row.</summary>
        public static void Succeed(string original)
        {
            if (string.IsNullOrEmpty(original))
            {
                return;
            }

            if (States.TryGetValue(original, out var state))
            {
                RemoveHandlers(state);
                States.Remove(original);
            }
        }

        /// <summary>Translation failed: remember the error and wire the row for retry/copy.</summary>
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
            state.LastWidth = float.NaN;
            state.Rows.RemoveAll(row => row == null);

            for (var i = 0; i < state.Rows.Count; i++)
            {
                EnsureHandler(state.Rows[i], original, state.Error);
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
            RemoveHandlers(state);
            service.Enqueue(original);
        }

        /// <summary>
        /// Re-applies the failed rows when the display mode changes (the error
        /// moves between the row / bubble) or when the chat box was resized (the
        /// one-line truncation depends on the live width). Width changes are
        /// coalesced so dragging the resize grip does not rebuild every frame.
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

            var widthChanged = false;
            foreach (var pair in States)
            {
                var state = pair.Value;
                if (state.Pending || string.IsNullOrEmpty(state.Error))
                {
                    continue;
                }

                if (modeChanged)
                {
                    state.Mode = mode;
                }

                for (var i = 0; i < state.Rows.Count; i++)
                {
                    var row = state.Rows[i];
                    if (row == null || row.Rect == null)
                    {
                        continue;
                    }

                    var width = row.Rect.rect.width;
                    if (float.IsNaN(state.LastWidth) ||
                        Mathf.Abs(width - state.LastWidth) > 0.5f)
                    {
                        state.LastWidth = width;
                        widthChanged = true;
                    }
                }
            }

            if (modeChanged)
            {
                _applyPending = false;
                ChatRowRegistry.ApplyAll();
            }
            else if (widthChanged)
            {
                _applyPending = true;
                _applyAt = Time.unscaledTime + 0.25f;
            }
            else if (_applyPending && Time.unscaledTime >= _applyAt)
            {
                _applyPending = false;
                ChatRowRegistry.ApplyAll();
            }
        }

        /// <summary>Drops rows whose widgets were destroyed.</summary>
        public static void Cleanup()
        {
            var dead = new List<string>();
            foreach (var pair in States)
            {
                pair.Value.Rows.RemoveAll(row => row == null);
                if (pair.Value.Rows.Count == 0)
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

        // ------------------------------------------------------------- row state

        private static RowState GetState(string original)
        {
            if (!States.TryGetValue(original, out var state))
            {
                state = new RowState();
                States[original] = state;
            }

            return state;
        }

        private const string ClickName = "SimpleTranslationErrorClick";

        /// <summary>
        /// Failed rows become the click surface: left click retries, right click
        /// copies the full error. A transparent UGUI Image is stretched over the
        /// row on top of the text (a Button on the row object itself was flaky
        /// because the TMP text also raycasts and the events raced).
        /// </summary>
        private static void EnsureHandler(Widget row, string original, string error)
        {
            if (row == null || row.Rect == null)
            {
                return;
            }

            try
            {
                var existing = row.Rect.Find(ClickName);
                if (existing != null)
                {
                    var old = existing.GetComponent<ErrorClickHandler>();
                    if (old != null)
                    {
                        old.Error = error;
                        return;
                    }
                }

                var go = new GameObject(ClickName);
                var rect = go.AddComponent<RectTransform>();
                rect.SetParent(row.Rect, false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;
                rect.SetAsLastSibling();

                var image = go.AddComponent<Image>();
                image.color = new Color(0f, 0f, 0f, 0.002f);
                image.raycastTarget = true;

                var button = go.AddComponent<Button>();
                button.targetGraphic = image;
                button.transition = Selectable.Transition.None;
                button.onClick.AddListener(() => Retry(original));

                var handler = go.AddComponent<ErrorClickHandler>();
                handler.Error = error;
                handler.Label = null;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog("status overlay: row handler failed: " + ex.Message);
            }
        }

        private static void RemoveHandlers(RowState state)
        {
            for (var i = 0; i < state.Rows.Count; i++)
            {
                var row = state.Rows[i];
                if (row == null || row.Rect == null)
                {
                    continue;
                }

                try
                {
                    var child = row.Rect.Find(ClickName);
                    if (child != null)
                    {
                        UnityEngine.Object.Destroy(child.gameObject);
                    }
                }
                catch
                {
                    // The row may already be gone.
                }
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
