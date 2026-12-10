using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SimpleTranslation
{
    /// <summary>
    /// The reverse-translation spinner ring, reused by the server-browser and
    /// in-flight server-settings translate buttons.
    ///
    /// A rotating tail ring (the same sprite as the EN button) is shown while a
    /// request is in flight; on failure it becomes a solid red ring plus a
    /// popup with the error text. The ring diameter is the icon diameter plus
    /// 12px, and it is parented to the button so it follows its position.
    /// </summary>
    internal static class TranslationRing
    {
        private static readonly Color ProgressColor = new Color(0.32f, 0.66f, 1f, 1f);
        private static readonly Color FailureColor = new Color(1f, 0.36f, 0.36f, 0.95f);

        private sealed class Visual
        {
            public RectTransform Root;
            public Image Ring;
            public StatusSpinner Spinner;
            public RectTransform Popup;
            public TextMeshProUGUI PopupText;
        }

        private static readonly Dictionary<RectTransform, Visual> Visuals =
            new Dictionary<RectTransform, Visual>();

        public static void ShowSpinner(RectTransform target, float diameter)
        {
            var visual = Get(target, diameter);
            if (visual == null)
            {
                return;
            }

            visual.Root.gameObject.SetActive(true);
            visual.Ring.sprite = ChatStatusOverlay.TailRingSprite;
            visual.Ring.color = ProgressColor;
            visual.Spinner.enabled = true;
            if (visual.Popup != null)
            {
                visual.Popup.gameObject.SetActive(false);
            }

            visual.Root.localRotation = Quaternion.identity;
            UpdatePosition(target);
        }

        public static void ShowFailure(RectTransform target, float diameter, string error)
        {
            var visual = Get(target, diameter);
            if (visual == null)
            {
                return;
            }

            visual.Root.gameObject.SetActive(true);
            visual.Ring.sprite = ChatStatusOverlay.RingSprite;
            visual.Ring.color = FailureColor;
            visual.Spinner.enabled = false;
            visual.Root.localRotation = Quaternion.identity;

            var popup = EnsurePopup(target, visual);
            if (popup != null && visual.PopupText != null)
            {
                var text = string.IsNullOrEmpty(error) ? "translation failed" : error;
                if (text.Length > 260)
                {
                    text = text.Substring(0, 260) + "…";
                }

                visual.PopupText.text = "翻译失败：\n" + text;
                popup.gameObject.SetActive(true);
            }

            UpdatePosition(target);
        }

        public static void Hide(RectTransform target)
        {
            if (target == null)
            {
                return;
            }

            if (!Visuals.TryGetValue(target, out var visual) || visual == null)
            {
                return;
            }

            if (visual.Root != null && visual.Root.gameObject != null)
            {
                visual.Root.gameObject.SetActive(false);
            }

            if (visual.Popup != null && visual.Popup.gameObject != null)
            {
                visual.Popup.gameObject.SetActive(false);
            }
        }

        /// <summary>Keeps the error popup under the button while it is visible.</summary>
        public static void UpdatePosition(RectTransform target)
        {
            if (target == null)
            {
                return;
            }

            if (!Visuals.TryGetValue(target, out var visual) || visual == null)
            {
                return;
            }

            if (visual.Popup == null || visual.Popup.gameObject == null ||
                !visual.Popup.gameObject.activeSelf)
            {
                return;
            }

            var bottom = target.TransformPoint(new Vector3(0f, target.rect.yMin, 0f));
            visual.Popup.position = bottom + new Vector3(
                0f, -10f - visual.Popup.rect.height * 0.5f, 0f);
        }

        public static void ClearAll()
        {
            foreach (var visual in Visuals.Values)
            {
                if (visual == null)
                {
                    continue;
                }

                if (visual.Root != null && visual.Root.gameObject != null)
                {
                    Object.Destroy(visual.Root.gameObject);
                }

                if (visual.Popup != null && visual.Popup.gameObject != null)
                {
                    Object.Destroy(visual.Popup.gameObject);
                }
            }

            Visuals.Clear();
        }

        private static Visual Get(RectTransform target, float diameter)
        {
            if (target == null)
            {
                return null;
            }

            if (Visuals.TryGetValue(target, out var existing) &&
                existing != null && existing.Root != null &&
                existing.Root.gameObject != null)
            {
                existing.Root.sizeDelta = new Vector2(diameter, diameter);
                return existing;
            }

            var go = new GameObject("SimpleTranslationRing");
            var rect = go.AddComponent<RectTransform>();
            rect.SetParent(target, false);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(diameter, diameter);

            var image = go.AddComponent<Image>();
            image.sprite = ChatStatusOverlay.TailRingSprite;
            image.color = ProgressColor;
            image.raycastTarget = false;

            var spinner = go.AddComponent<StatusSpinner>();
            var visual = new Visual
            {
                Root = rect,
                Ring = image,
                Spinner = spinner,
            };

            Visuals[target] = visual;
            go.SetActive(false);
            return visual;
        }

        private static RectTransform EnsurePopup(RectTransform target, Visual visual)
        {
            if (visual.Popup != null && visual.Popup.gameObject != null)
            {
                return visual.Popup;
            }

            var canvas = target.GetComponentInParent<Canvas>();
            var parent = canvas != null && canvas.transform != null
                ? canvas.transform
                : (target.parent != null ? target.parent : target);
            var go = new GameObject("SimpleTranslationRingPopup");
            var rect = go.AddComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(420f, 78f);

            var background = go.AddComponent<Image>();
            background.color = new Color(0f, 0f, 0f, 0.86f);
            background.raycastTarget = false;

            var textGo = new GameObject("Text");
            var textRect = textGo.AddComponent<RectTransform>();
            textRect.SetParent(rect, false);
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(10f, 8f);
            textRect.offsetMax = new Vector2(-10f, -8f);

            var text = textGo.AddComponent<TextMeshProUGUI>();
            text.font = TMP_Settings.defaultFontAsset;
            text.fontSize = 15f;
            text.color = new Color(1f, 0.62f, 0.62f);
            text.alignment = TextAlignmentOptions.TopLeft;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.raycastTarget = false;

            visual.Popup = rect;
            visual.PopupText = text;
            go.SetActive(false);
            go.transform.SetAsLastSibling();
            return rect;
        }
    }
}
