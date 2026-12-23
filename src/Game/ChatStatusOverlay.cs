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
            public float PendingSince;
            public string Error;
            public ChatTranslationMode Mode;
            public float LastWidth = float.NaN;
            public readonly List<Widget> Rows = new List<Widget>();
        }

        /// <summary>
        /// A queued translation that never reports back (provider thread died,
        /// request dropped) would leave the row pending forever: the failure
        /// line is gone, so nothing is clickable any more. After this many
        /// seconds the row falls back to a failure state and can be retried.
        /// </summary>
        private const float PendingTimeoutSeconds = 30f;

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
        private static readonly DoubleClickDetector LeftDoubleClick =
            new DoubleClickDetector();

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
            state.PendingSince = Time.unscaledTime;
            state.Error = null;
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
        }

        /// <summary>Translation finished: drop the failure state for the row.</summary>
        public static void Succeed(string original)
        {
            if (string.IsNullOrEmpty(original))
            {
                return;
            }

            if (States.TryGetValue(original, out _))
            {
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
            state.PendingSince = Time.unscaledTime;
            state.Error = null;

            var queued = service.Enqueue(original);
            SimpleTranslationPlugin.DebugLog(
                "status overlay: retry '" + original + "' queued=" + queued);

            if (!queued && service.TryGetVisible(original, out var cached) &&
                !string.IsNullOrWhiteSpace(cached))
            {
                // The text is already translated (cache hit): show it right
                // away instead of leaving the row pending forever.
                ChatRowRegistry.OnTranslation(original, cached);
                return;
            }

            // Repaint now: the "x error" line must disappear when the click is
            // accepted, otherwise the row still looks failed while pending and
            // the user keeps clicking a state that ignores clicks.
            ChatRowRegistry.ApplyOriginal(original);
        }

        /// <summary>
        /// Left double click on a chat row: drop the cached translation for
        /// this message and request it again. The row falls back to the
        /// original text (or shows the pending bubble) until the new result
        /// arrives.
        /// </summary>
        public static void Retranslate(string original)
        {
            if (string.IsNullOrEmpty(original))
            {
                return;
            }

            var settings = SimpleTranslationPlugin.Settings;
            var service = SimpleTranslationPlugin.Translations;
            if (settings == null || !settings.Enabled.Value ||
                service == null ||
                LanguageFilter.IsExcluded(original) || TextFilter.ShouldSkip(original))
            {
                return;
            }

            var state = GetState(original);
            state.Pending = true;
            state.PendingSince = Time.unscaledTime;
            state.Error = null;

            var queued = service.Retranslate(original);
            SimpleTranslationPlugin.DebugLog(
                "status overlay: retranslate '" + original + "' queued=" + queued);

            // Repaint now: removing the cached translation must immediately
            // stop showing the old text, and an existing failure line must
            // disappear while the fresh request is pending.
            ChatRowRegistry.ApplyOriginal(original);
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

            var stuck = false;
            var widthChanged = false;
            foreach (var pair in States)
            {
                var state = pair.Value;
                if (state.Pending &&
                    Time.unscaledTime - state.PendingSince > PendingTimeoutSeconds)
                {
                    // No result ever came back; fall back to a retryable
                    // failure instead of staying pending forever.
                    state.Pending = false;
                    state.Error = "translation timed out";
                    state.Mode = mode;
                    state.LastWidth = float.NaN;
                    stuck = true;
                    SimpleTranslationPlugin.DebugLog(
                        "status overlay: pending timed out '" + pair.Key + "'");
                }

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

            if (modeChanged || stuck)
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

            HandleClicks();
        }

        /// <summary>
        /// Polls the mouse instead of relying on EventSystem handlers: the row's
        /// TMP text also raycasts and the UGUI buttons were skipped or delayed,
        /// which is why retry needed an ever growing number of clicks.
        ///
        /// The hit test walks the actual chat rows (newest first) and reads the
        /// message that row currently displays, instead of walking the global
        /// failure states. A reused chat row used to stay registered with its
        /// old message, so earlier states swallowed every click on it and the
        /// click count grew with each retry.
        /// </summary>
        private static void HandleClicks()
        {
            try
            {
                var left = Input.GetMouseButtonDown(0);
                var right = Input.GetMouseButtonDown(1);
                if (!left && !right)
                {
                    return;
                }

                var mouse = Input.mousePosition;
                var canvas = SimpleTranslationPlugin.ChatCanvas;
                Camera camera = null;
                if (canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                {
                    camera = canvas.worldCamera;
                }

                var row = ChatRowRegistry.HitTestRow(mouse, camera);
                if (row == null || string.IsNullOrEmpty(row.Original))
                {
                    if (left)
                    {
                        ChatTextCopy.Clear();
                        LeftDoubleClick.Reset();
                    }

                    return;
                }

                if (left && LeftDoubleClick.IsDouble(row.Original, mouse))
                {
                    Retranslate(row.Original);
                    return;
                }

                var error = GetError(row.Original);
                if (string.IsNullOrEmpty(error))
                {
                    // No failure on this row: left selects it, right copies it.
                    if (left)
                    {
                        ChatTextCopy.Select(row);
                    }
                    else
                    {
                        ChatTextCopy.Copy(row);
                    }

                    return;
                }

                if (left)
                {
                    Retry(row.Original);
                }
                else
                {
                    CopyError(error);
                }
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog("status overlay: click failed: " + ex.Message);
            }
        }

        private static void CopyError(string error)
        {
            if (string.IsNullOrEmpty(error))
            {
                return;
            }

            try
            {
                GUIUtility.systemCopyBuffer = error;
                SimpleTranslationPlugin.Log?.LogInfo(
                    "SimpleTranslation: error copied to clipboard");
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.DebugLog("status overlay: copy failed: " + ex.Message);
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

        internal static Sprite RingSprite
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
        internal static Sprite TailRingSprite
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
