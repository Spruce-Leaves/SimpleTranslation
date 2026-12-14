using System;
using UnityEngine;
using UnityEngine.UI;

namespace SimpleTranslation
{
    /// <summary>
    /// Row selection + copy for the chat log.
    ///
    /// TMP's plain Text has no built-in text selection, so selection is done per
    /// row: left click a row to select it (a translucent highlight is drawn over
    /// the row), then Ctrl+C or right click copies that row's visible text
    /// (original + translation as currently displayed). Left clicking empty
    /// space clears the selection.
    /// </summary>
    internal static class ChatTextCopy
    {
        private static ChatRow _selected;
        private static Image _highlight;

        public static void Select(ChatRow row)
        {
            if (row == null)
            {
                return;
            }

            _selected = row;
            EnsureHighlight();
            UpdateHighlight();
            SimpleTranslationPlugin.DebugLog("chat copy: selected '" + Preview(row) + "'");
        }

        public static void Clear()
        {
            _selected = null;
            if (_highlight != null && _highlight.gameObject != null)
            {
                _highlight.gameObject.SetActive(false);
            }
        }

        public static void Copy(ChatRow row)
        {
            var text = TextOf(row);
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            try
            {
                GUIUtility.systemCopyBuffer = text;
                SimpleTranslationPlugin.DebugLog(
                    "chat copy: copied " + text.Length + " chars '" + Preview(row) + "'");
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "chat copy: clipboard failed: " + ex);
            }
        }

        /// <summary>Per-frame: keep the highlight on the selected row and handle Ctrl+C.</summary>
        public static void Tick()
        {
            if (_selected != null &&
                (_selected.Row == null || _selected.Text == null))
            {
                Clear();
            }

            // Scrolling the row out of the chat viewport must drop the
            // selection: the highlight lives on the canvas (not inside the
            // clipped scroll view) and Ctrl+C must not copy an invisible row.
            if (_selected != null && !IsRowVisible(_selected))
            {
                Clear();
            }

            if (_selected != null && !ChatUi.IsInputFocused() &&
                (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
                Input.GetKeyDown(KeyCode.C))
            {
                Copy(_selected);
            }

            UpdateHighlight();
        }

        private static string TextOf(ChatRow row)
        {
            if (row == null)
            {
                return null;
            }

            var tmp = row.Text != null ? row.Text.TextMeshPro : null;
            if (tmp != null)
            {
                return tmp.GetParsedText();
            }

            return row.Text != null ? row.Text.Text : null;
        }

        private static void EnsureHighlight()
        {
            if (_highlight != null && _highlight.gameObject != null)
            {
                return;
            }

            var canvas = SimpleTranslationPlugin.ChatCanvas;
            if (canvas == null)
            {
                return;
            }

            var go = new GameObject("SimpleTranslationChatSelection");
            var rect = go.AddComponent<RectTransform>();
            rect.SetParent(canvas.transform, false);
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(10f, 10f);

            var image = go.AddComponent<Image>();
            image.color = new Color(0.25f, 0.55f, 1f, 0.22f);
            image.raycastTarget = false;
            _highlight = image;
            go.SetActive(false);
        }

        private static void UpdateHighlight()
        {
            if (_selected == null || _selected.Row == null ||
                _selected.Row.Rect == null || _selected.Row.Rect.gameObject == null ||
                !_selected.Row.Rect.gameObject.activeInHierarchy ||
                !IsRowVisible(_selected))
            {
                if (_highlight != null && _highlight.gameObject != null)
                {
                    _highlight.gameObject.SetActive(false);
                }

                return;
            }

            EnsureHighlight();
            if (_highlight == null || _highlight.gameObject == null)
            {
                return;
            }

            var rect = _selected.Row.Rect;
            if (!_highlight.gameObject.activeSelf)
            {
                _highlight.gameObject.SetActive(true);
            }

            _highlight.rectTransform.position = rect.position;
            _highlight.rectTransform.sizeDelta = rect.sizeDelta;

            var parent = _highlight.transform.parent;
            if (parent != null &&
                _highlight.transform.GetSiblingIndex() != parent.childCount - 1)
            {
                _highlight.transform.SetAsLastSibling();
            }
        }

        private static bool IsRowVisible(ChatRow row)
        {
            if (row == null || row.Row == null || row.Row.Rect == null)
            {
                return false;
            }

            var rowRect = row.Row.Rect;
            if (rowRect.gameObject == null || !rowRect.gameObject.activeInHierarchy)
            {
                return false;
            }

            var clip = FindClipRect(rowRect);
            if (clip == null)
            {
                return true;
            }

            return WorldRect(rowRect).Overlaps(WorldRect(clip));
        }

        private static RectTransform FindClipRect(RectTransform rowRect)
        {
            var current = rowRect.parent;
            while (current != null)
            {
                if (current.GetComponent<RectMask2D>() != null ||
                    current.GetComponent<Mask>() != null)
                {
                    return current as RectTransform;
                }

                current = current.parent;
            }

            return null;
        }

        private static Rect WorldRect(RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            var minX = Mathf.Min(corners[0].x, corners[2].x);
            var maxX = Mathf.Max(corners[0].x, corners[2].x);
            var minY = Mathf.Min(corners[0].y, corners[2].y);
            var maxY = Mathf.Max(corners[0].y, corners[2].y);
            return Rect.MinMaxRect(minX, minY, maxX, maxY);
        }

        private static string Preview(ChatRow row)
        {
            var text = TextOf(row) ?? string.Empty;
            return text.Length > 40 ? text.Substring(0, 40) : text;
        }
    }
}
