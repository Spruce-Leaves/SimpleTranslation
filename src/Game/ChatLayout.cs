using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Jundroo.Juicy;
using Jundroo.Juicy.Widgets;
using UnityEngine;

namespace SimpleTranslation
{
    /// <summary>
    /// Direct RectTransform layout for the native chat panels.
    ///
    /// Juicy re-applies the widget's merged style on many events (hover,
    /// class changes, open/close animations). The style carries the XML
    /// <c>anchor</c>/<c>height</c>/<c>width</c>/<c>position</c> entries, so
    /// <see cref="Widget.Height"/> writes get reverted and the panel snaps back
    /// to its prefab size. Detaching those attributes from the instance style
    /// and driving the RectTransform ourselves every frame is the only
    /// combination that stayed stable in-game.
    /// </summary>
    internal static class ChatLayout
    {
        internal const float MinMessageHeight = 80f;

        internal static readonly Vector2 TopLeftAnchor = new Vector2(0f, 1f);
        internal static readonly Vector2 TopLeftPivot = new Vector2(0f, 1f);
        internal static readonly Vector2 MiddleLeftAnchor = new Vector2(0f, 0.5f);
        internal static readonly Vector2 MiddleLeftPivot = new Vector2(0f, 0.5f);

        private static readonly Dictionary<Widget, Vector2> Styled = new Dictionary<Widget, Vector2>();

        private static readonly string[] RectAttributes =
        {
            "anchor", "anchorMin", "anchorMax", "pivot", "position",
            "width", "height", "minWidth", "minHeight",
            "preferredWidth", "preferredHeight",
            "flexibleWidth", "flexibleHeight", "useLayoutElement",
            // Input padding also lives in the style; if it stays there a
            // refresh resets Padding.right to the XML value and the text runs
            // under the buttons again (and the per-frame repair caused jank).
            "padding", "padding-left", "padding-right",
            "padding-top", "padding-bottom",
        };

        /// <summary>
        /// Image attributes that would otherwise undo a procedurally drawn
        /// background on the next style pass. The chat input's XML pairs
        /// <c>sprite="@SpriteCircle256"</c> with <c>ppuTarget="Height"</c>, so
        /// every refresh re-applies the native 9-slice sprite and recomputes
        /// <c>pixelsPerUnitMultiplier</c> from the row height, which makes the
        /// corner radius grow with the row.
        /// </summary>
        private static readonly string[] ImageAttributes =
        {
            "sprite", "type", "ppuTarget", "ppuMultiplier", "preserveAspect",
        };

        /// <summary>
        /// Removes the layout attributes from a widget's instance style so a
        /// style pass cannot reset the rect. Must run after the widget has been
        /// created and laid out once, otherwise the initial XML layout is lost.
        /// </summary>
        public static void DetachRectStyle(Widget widget)
        {
            DetachAttributes(widget, RectAttributes);

            // Forget the cached "already written" sizes: the attributes were
            // just removed, so the next write must re-create them.
            Styled.Remove(widget);
        }

        /// <summary>
        /// Removes the image attributes from a widget's instance style, for
        /// widgets whose sprite/type/PPU the plugin owns (the chat input
        /// background). Without this the style re-applies the XML sprite and
        /// ppuTarget on every hover/focus refresh.
        /// </summary>
        public static void DetachImageStyle(Widget widget)
        {
            DetachAttributes(widget, ImageAttributes);
        }

        private static void DetachAttributes(Widget widget, string[] names)
        {
            if (widget == null)
            {
                return;
            }

            // Widget.Style is not public; reach the instance style through
            // reflection (once) and delete the attributes we drive ourselves.
            var style = GetStyle(widget);
            var attributes = style != null ? style.Attributes : null;
            if (attributes == null)
            {
                return;
            }

            for (var i = 0; i < names.Length; i++)
            {
                attributes.Remove(names[i]);
            }
        }

        private static PropertyInfo StyleProperty;

        /// <summary>Top edge of a rect, in parent anchor space.</summary>
        public static float TopEdge(RectTransform rect)
        {
            if (rect == null)
            {
                return 0f;
            }

            return rect.anchoredPosition.y + (1f - rect.pivot.y) * rect.rect.height;
        }

        /// <summary>
        /// Applies anchor/pivot/size/position in one go. <paramref name="top"/>
        /// is the top edge in parent anchor space and is what the callers keep
        /// constant while the height changes.
        /// </summary>
        public static bool ApplyPanel(
            Widget widget,
            Vector2 anchor,
            Vector2 pivot,
            float width,
            float height,
            float top)
        {
            var rect = widget != null ? widget.Rect : null;
            if (rect == null)
            {
                return false;
            }

            var changed = false;

            if (!Near(rect.anchorMin, anchor))
            {
                rect.anchorMin = anchor;
                changed = true;
            }

            if (!Near(rect.anchorMax, anchor))
            {
                rect.anchorMax = anchor;
                changed = true;
            }

            if (!Near(rect.pivot, pivot))
            {
                rect.pivot = pivot;
                changed = true;
            }

            // Compare both the stored size and the resolved rect (a style
            // refresh can change anchor/pivot and leave the rect wrong even
            // when sizeDelta looks right). 0.1px tolerance keeps float drift
            // from triggering a SetSizeWithCurrentAnchors every frame.
            var size = rect.sizeDelta;
            if (Mathf.Abs(size.x - width) > 0.1f ||
                Mathf.Abs(size.y - height) > 0.1f ||
                Mathf.Abs(rect.rect.width - width) > 0.1f ||
                Mathf.Abs(rect.rect.height - height) > 0.1f)
            {
                rect.sizeDelta = new Vector2(width, height);
                WriteSizeStyle(widget, width, height);
                changed = true;
            }

            var y = top - (1f - pivot.y) * height;
            var pos = rect.anchoredPosition;
            if (Mathf.Abs(pos.y - y) > 0.01f)
            {
                rect.anchoredPosition = new Vector2(pos.x, y);
                changed = true;
            }

            return changed;
        }

        /// <summary>Changes only the width, leaving the rest of the rect alone.</summary>
        public static void SetWidth(Widget widget, float width)
        {
            var rect = widget != null ? widget.Rect : null;
            if (rect == null)
            {
                return;
            }

            var size = rect.sizeDelta;
            if (Mathf.Abs(size.x - width) <= 0.1f)
            {
                return;
            }

            rect.sizeDelta = new Vector2(width, size.y);

            var style = GetStyle(widget);
            if (style == null)
            {
                return;
            }

            var text = width.ToString("0.###", CultureInfo.InvariantCulture);
            style.Attributes["width"] = text;
            style.Attributes["minWidth"] = text;
            style.Attributes["preferredWidth"] = text;
        }

        /// <summary>
        /// Persists only the height in the instance style. Stretch-anchored
        /// widgets need this: their class style carries a fixed height that
        /// would otherwise be re-applied (negative sizeDelta) on every style
        /// refresh, which shows up as flicker.
        /// </summary>
        public static void SetHeightStyle(Widget widget, float height)
        {
            var style = GetStyle(widget);
            if (style == null)
            {
                return;
            }

            if (!Styled.TryGetValue(widget, out var last))
            {
                last = new Vector2(float.NaN, float.NaN);
            }

            if (Approximately(last.y, height))
            {
                return;
            }

            var text = height.ToString("0.###", CultureInfo.InvariantCulture);
            style.Attributes["height"] = text;
            style.Attributes["minHeight"] = text;
            style.Attributes["preferredHeight"] = text;
            last.y = height;
            Styled[widget] = last;
        }

        private static void WriteSizeStyle(Widget widget, float width, float height)
        {
            var style = GetStyle(widget);
            if (style == null)
            {
                return;
            }

            if (!Styled.TryGetValue(widget, out var last))
            {
                last = new Vector2(float.NaN, float.NaN);
            }

            var widthText = width.ToString("0.###", CultureInfo.InvariantCulture);
            var heightText = height.ToString("0.###", CultureInfo.InvariantCulture);

            if (!Approximately(last.x, width))
            {
                style.Attributes["width"] = widthText;
                style.Attributes["minWidth"] = widthText;
                style.Attributes["preferredWidth"] = widthText;
                last.x = width;
            }

            if (!Approximately(last.y, height))
            {
                style.Attributes["height"] = heightText;
                style.Attributes["minHeight"] = heightText;
                style.Attributes["preferredHeight"] = heightText;
                last.y = height;
            }

            Styled[widget] = last;
        }

        private static WidgetStyle GetStyle(Widget widget)
        {
            if (widget == null)
            {
                return null;
            }

            var property = StyleProperty;
            if (property == null)
            {
                property = typeof(Widget).GetProperty(
                    "Style",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                StyleProperty = property;
            }

            return property != null ? property.GetValue(widget, null) as WidgetStyle : null;
        }

        /// <summary>
        /// Stretch-anchored widgets must have sizeDelta (0,0). Returns true
        /// when the rect was actually corrected, so the caller can nudge TMP to
        /// re-lay its text.
        /// </summary>
        public static bool EnforceStretch(Widget widget)
        {
            var rect = widget != null ? widget.Rect : null;
            if (rect == null)
            {
                return false;
            }

            var size = rect.sizeDelta;
            if (Mathf.Abs(size.x) > 0.01f || Mathf.Abs(size.y) > 0.01f)
            {
                rect.sizeDelta = Vector2.zero;
                return true;
            }

            return false;
        }

        private static bool Near(Vector2 a, Vector2 b)
        {
            return Mathf.Abs(a.x - b.x) < 0.01f && Mathf.Abs(a.y - b.y) < 0.01f;
        }

        private static bool Approximately(float a, float b)
        {
            return !float.IsNaN(a) && Mathf.Abs(a - b) < 0.01f;
        }
    }
}
