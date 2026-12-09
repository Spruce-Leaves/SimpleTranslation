using System;
using System.Collections.Generic;
using Jundroo.Juicy.Widgets;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SimpleTranslation
{
    /// <summary>
    /// Overlay icons for translation state:
    ///   - chat rows: nothing while translating; on failure a red cross plus a
    ///     one-line error that can be clicked to retry;
    ///   - reverse translation: a blue ring whose alpha fades from 100% to 10%
    ///     around the circumference, so rotation is visible; failures show an
    ///     equal-sized red ring instead.
    ///
    /// Views are parented to the chat row rect / language button rect, so they
    /// follow scrolling, layout and the panel's visibility.
    /// </summary>
    internal static class ChatStatusOverlay
    {
        private static readonly Color Blue = new Color(0.32f, 0.66f, 1f, 1f);
        private static readonly Color Red = new Color(1f, 0.36f, 0.36f, 0.95f);

        private sealed class RowState
        {
            public bool Pending;
            public string Error;
            public readonly List<Widget> Rows = new List<Widget>();
            public readonly List<RowView> Views = new List<RowView>();
        }

        private sealed class RowView
        {
            public Widget Row;
            public string Original;
            public RectTransform Root;
            public Image Icon;
            public GameObject ErrorRoot;
        }

        private static readonly Dictionary<string, RowState> States =
            new Dictionary<string, RowState>();

        private static RectTransform _reverseRoot;
        private static Image _reverseIcon;
        private static StatusSpinner _reverseSpinner;

        private static Sprite _ringSprite;
        private static Sprite _tailRingSprite;
        private static Sprite _crossSprite;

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
                CreateFailureView(row, original, state);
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

        /// <summary>Translation failed: show the red cross and error line.</summary>
        public static void Fail(string original, string error)
        {
            if (string.IsNullOrEmpty(original))
            {
                return;
            }

            var state = GetState(original);
            state.Pending = false;
            state.Error = string.IsNullOrEmpty(error) ? "translation failed" : error;
            state.Rows.RemoveAll(row => row == null);

            for (var i = 0; i < state.Rows.Count; i++)
            {
                CreateFailureView(state.Rows[i], original, state);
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

        /// <summary>Drops rows/views whose widgets were destroyed.</summary>
        public static void Cleanup()
        {
            var dead = new List<string>();
            foreach (var pair in States)
            {
                pair.Value.Rows.RemoveAll(row => row == null);
                pair.Value.Views.RemoveAll(view => view.Root == null);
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

        private static void CreateFailureView(Widget row, string original, RowState state)
        {
            if (row == null || row.Rect == null)
            {
                return;
            }

            for (var i = 0; i < state.Views.Count; i++)
            {
                if (state.Views[i].Row == row && state.Views[i].Root != null)
                {
                    return;
                }
            }

            try
            {
                var go = new GameObject("SimpleTranslationStatus");
                var rect = go.AddComponent<RectTransform>();
                rect.SetParent(row.Rect, false);
                rect.anchorMin = new Vector2(0f, 0f);
                rect.anchorMax = new Vector2(0f, 0f);
                rect.pivot = new Vector2(0f, 0f);
                rect.sizeDelta = new Vector2(16f, 16f);
                rect.anchoredPosition = new Vector2(0f, 1f);

                var icon = go.AddComponent<Image>();
                icon.sprite = CrossSprite;
                icon.color = Red;
                icon.raycastTarget = true;

                var button = go.AddComponent<Button>();
                button.targetGraphic = icon;
                button.onClick.AddListener(() => Retry(original));

                var view = new RowView
                {
                    Row = row,
                    Original = original,
                    Root = rect,
                    Icon = icon,
                };

                ShowError(view, state);
                state.Views.Add(view);
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog("status overlay: create failed: " + ex.Message);
            }
        }

        private static void ShowError(RowView view, RowState state)
        {
            if (view.ErrorRoot != null || view.Row == null || view.Row.Rect == null)
            {
                return;
            }

            var go = new GameObject("SimpleTranslationError");
            var rect = go.AddComponent<RectTransform>();
            rect.SetParent(view.Row.Rect, false);
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(0f, 0f);
            rect.pivot = new Vector2(0f, 0f);
            rect.anchoredPosition = new Vector2(19f, 1f);
            rect.sizeDelta = new Vector2(420f, 16f);

            var text = go.AddComponent<TextMeshProUGUI>();
            text.font = TMP_Settings.defaultFontAsset;
            text.fontSize = 11f;
            text.color = Red;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.raycastTarget = true;
            text.overflowMode = TextOverflowModes.Overflow;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.text = Truncate(state.Error, 60);

            var button = go.AddComponent<Button>();
            button.targetGraphic = text;
            button.onClick.AddListener(() => Retry(view.Original));

            view.ErrorRoot = go;
        }

        private static void DestroyViews(RowState state)
        {
            for (var i = 0; i < state.Views.Count; i++)
            {
                var view = state.Views[i];
                if (view.Root != null)
                {
                    UnityEngine.Object.Destroy(view.Root.gameObject);
                }

                if (view.ErrorRoot != null)
                {
                    UnityEngine.Object.Destroy(view.ErrorRoot);
                }
            }

            state.Views.Clear();
        }

        private static string Truncate(string value, int max)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            value = value.Replace('\n', ' ').Replace('\r', ' ');
            return value.Length <= max ? value : value.Substring(0, max) + "…";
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

    internal sealed class StatusSpinner : MonoBehaviour
    {
        private void Update()
        {
            transform.Rotate(0f, 0f, -360f * Time.unscaledDeltaTime);
        }
    }
}
