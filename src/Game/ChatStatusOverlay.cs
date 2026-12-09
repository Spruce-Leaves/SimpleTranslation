using System;
using System.Collections.Generic;
using Jundroo.Juicy.Widgets;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SimpleTranslation
{
    /// <summary>
    /// Small overlay icons that report translation progress:
    ///   - a blue spinning ring while a chat row / reverse translation is in flight;
    ///   - a red cross plus a one-line error for failed chat rows (click to retry);
    ///   - a red ring on the language button when a reverse translation fails.
    ///
    /// Icons are parented to the chat row rect (or the language button rect), so
    /// they follow scrolling, layout changes and fade with the chat panel.
    /// </summary>
    internal static class ChatStatusOverlay
    {
        private static readonly Color Blue = new Color(0.32f, 0.66f, 1f, 0.95f);
        private static readonly Color Red = new Color(1f, 0.36f, 0.36f, 0.95f);

        private sealed class RowState
        {
            public bool Pending;
            public string Error;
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
        private static Sprite _crossSprite;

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
            Refresh(state);
        }

        /// <summary>Called when a chat row widget has been created.</summary>
        public static void Attach(Widget row, string original)
        {
            if (row == null || row.Rect == null || string.IsNullOrEmpty(original))
            {
                return;
            }

            if (!States.TryGetValue(original, out var state))
            {
                return;
            }

            CreateView(row, original);
            Refresh(state);
        }

        /// <summary>Translation finished: remove the spinner/failure view.</summary>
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

        /// <summary>Translation failed: show the red cross and the error line.</summary>
        public static void Fail(string original, string error)
        {
            if (string.IsNullOrEmpty(original))
            {
                return;
            }

            var state = GetState(original);
            state.Pending = false;
            state.Error = string.IsNullOrEmpty(error) ? "translation failed" : error;
            Refresh(state);
        }

        /// <summary>Queues the message again after a failure.</summary>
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
            service.Enqueue(original);
            Refresh(state);
        }

        /// <summary>Drops views whose row widget was destroyed.</summary>
        public static void Cleanup()
        {
            var dead = new List<string>();
            foreach (var pair in States)
            {
                pair.Value.Views.RemoveAll(view => view.Root == null);
                if (pair.Value.Views.Count == 0)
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
                _reverseIcon.sprite = RingSprite;
                _reverseIcon.color = Blue;
            }

            if (_reverseSpinner != null && !_reverseSpinner.enabled)
            {
                _reverseSpinner.enabled = true;
            }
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
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            _reverseRoot = rect;
            _reverseIcon = go.AddComponent<Image>();
            _reverseIcon.sprite = RingSprite;
            _reverseIcon.color = Blue;
            _reverseIcon.raycastTarget = false;
            _reverseSpinner = go.AddComponent<StatusSpinner>();
            go.SetActive(false);
        }

        // ------------------------------------------------------------------ views

        private static RowState GetState(string original)
        {
            if (!States.TryGetValue(original, out var state))
            {
                state = new RowState();
                States[original] = state;
            }

            return state;
        }

        private static void CreateView(Widget row, string original)
        {
            try
            {
                var go = new GameObject("SimpleTranslationStatus");
                var rect = go.AddComponent<RectTransform>();
                rect.SetParent(row.Rect, false);
                rect.anchorMin = new Vector2(1f, 0f);
                rect.anchorMax = new Vector2(1f, 0f);
                rect.pivot = new Vector2(1f, 0f);
                rect.sizeDelta = new Vector2(16f, 16f);
                rect.anchoredPosition = new Vector2(-2f, 2f);

                var icon = go.AddComponent<Image>();
                icon.sprite = RingSprite;
                icon.color = Blue;
                icon.raycastTarget = true;

                var spinner = go.AddComponent<StatusSpinner>();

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

                States.TryGetValue(original, out var state);
                if (state != null)
                {
                    state.Views.Add(view);
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog("status overlay: create failed: " + ex.Message);
            }
        }

        private static void Refresh(RowState state)
        {
            for (var i = state.Views.Count - 1; i >= 0; i--)
            {
                var view = state.Views[i];
                if (view.Root == null)
                {
                    state.Views.RemoveAt(i);
                    continue;
                }

                Apply(view, state);
            }
        }

        private static void Apply(RowView view, RowState state)
        {
            if (view.Icon == null || view.Root == null)
            {
                return;
            }

            var spinner = view.Root.GetComponent<StatusSpinner>();
            if (state.Pending)
            {
                view.Icon.sprite = RingSprite;
                view.Icon.color = Blue;
                if (spinner != null)
                {
                    spinner.enabled = true;
                }

                view.Root.localRotation = Quaternion.identity;
                DestroyError(view);
                return;
            }

            view.Icon.sprite = CrossSprite;
            view.Icon.color = Red;
            if (spinner != null)
            {
                spinner.enabled = false;
            }

            view.Root.localRotation = Quaternion.identity;
            ShowError(view, state.Error);
        }

        private static void ShowError(RowView view, string error)
        {
            if (view.ErrorRoot != null || view.Row == null || view.Row.Rect == null)
            {
                return;
            }

            var go = new GameObject("SimpleTranslationError");
            var rect = go.AddComponent<RectTransform>();
            rect.SetParent(view.Row.Rect, false);
            rect.anchorMin = new Vector2(1f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(-22f, 1f);
            rect.sizeDelta = new Vector2(420f, 16f);

            var text = go.AddComponent<TextMeshProUGUI>();
            text.font = TMP_Settings.defaultFontAsset;
            text.fontSize = 11f;
            text.color = Red;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.raycastTarget = true;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Overflow;
            text.text = Truncate(error, 60);

            var button = go.AddComponent<Button>();
            button.targetGraphic = text;
            button.onClick.AddListener(() => Retry(view.Original));

            view.ErrorRoot = go;
        }

        private static void DestroyError(RowView view)
        {
            if (view.ErrorRoot != null)
            {
                UnityEngine.Object.Destroy(view.ErrorRoot);
                view.ErrorRoot = null;
            }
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

                DestroyError(view);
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
            const int size = 32;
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
                    var inside = distance <= radius - 0.75f && distance >= inner;
                    pixels[y * size + x] = inside
                        ? new Color32(255, 255, 255, 255)
                        : new Color32(255, 255, 255, 0);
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
