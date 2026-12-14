using System;
using System.Reflection;
using System.Text.RegularExpressions;
using Assets.Scripts.Flight.UI;
using HarmonyLib;
using Jundroo.Juicy.Widgets;
using TMPro;
using UnityEngine;

namespace SimpleTranslation
{
    internal static class ChatDisplay
    {
        private static readonly Regex TagPattern =
            new Regex("<[^<>]{1,300}>", RegexOptions.Compiled);

        private static readonly MethodInfo FormatMethod =
            AccessTools.Method(typeof(MultiplayerChatScript), "FormatMessageRichText");

        /// <summary>
        /// Called from the FormatMessageRichText prefix. The game feeds the
        /// original message into its own rich-text formatter afterwards, so we
        /// only replace the message body here.
        /// </summary>
        public static string TransformMessage(string name, string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return message;
            }

            var settings = SimpleTranslationPlugin.Settings;
            if (settings == null || !settings.Enabled.Value)
            {
                return message;
            }

            var mode = settings.ResolveMode();
            var text = message;

            if (mode != ChatTranslationMode.Bubble)
            {
                var service = SimpleTranslationPlugin.Translations;
                if (service != null &&
                    service.TryGetVisible(message, out var translated) &&
                    !string.IsNullOrWhiteSpace(translated))
                {
                    if (mode == ChatTranslationMode.Overwrite)
                    {
                        text = translated;
                        SimpleTranslationPlugin.DebugLog("fmt '" + message + "' => '" + translated + "'");
                    }
                    else
                    {
                        text = message + settings.ResolveSeparator()
                            + IndentForName(name, settings) + translated;
                        SimpleTranslationPlugin.DebugLog("fmt '" + message + "' => bilingual");
                    }
                }
            }

            return ApplyNameWrap(name, text, settings);
        }

        /// <summary>
        /// Chat rows are a single left-aligned Text: "Name> Message". A wrapped
        /// translation starts at the very left edge, so indent it by the width of
        /// "Name> " to line it up with the original message start. ChatLeftAlign
        /// disables the indent so text touches the chat box's left edge.
        /// </summary>
        private static string IndentForName(string name, PluginConfig settings)
        {
            // Server messages (join/leave/announcements) have no player name;
            // they use ServerMessageFormat and start at the left edge already.
            if (settings.ChatLeftAlign.Value || string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }

            var configured = settings.BilingualIndent.Value;
            var count = configured >= 0
                ? configured
                : (name ?? string.Empty).Length + 2;

            return new string(' ', Math.Min(80, Math.Max(0, count)));
        }

        /// <summary>
        /// Failure line: red cross plus the error, truncated to one line of the
        /// live row width. Returned as rich text so it inherits the chat font,
        /// line height and wrapping from the row itself (an independent label
        /// always ended up offset from the real text metrics).
        /// </summary>
        private static string BuildErrorLine(
            TextWidget textWidget,
            string name,
            string original,
            string error,
            bool indented)
        {
            // Provider errors can contain angle brackets (HTTP bodies); escape
            // them so TMP does not try to parse them as rich-text tags.
            var body = "× " + (error ?? string.Empty).Replace('<', '＜').Replace('>', '＞');
            var tmp = textWidget != null ? textWidget.TextMeshPro : null;
            if (tmp == null || textWidget.Rect == null)
            {
                return "<color=#FF6B6B>" + body + "</color>";
            }

            var indent = string.Empty;
            var available = textWidget.Rect.rect.width;
            if (indented && TryMeasure(textWidget, name, original, out var metrics))
            {
                indent = new string(' ', metrics.IndentSpaces);
                available = Mathf.Max(40f, metrics.LineWidth - metrics.IndentPixels);
            }

            var fitted = Fit(tmp, body, available);
            return indent + "<color=#FF6B6B>" + fitted + "</color>";
        }

        /// <summary>Truncates text to one line of <paramref name="width"/> pixels.</summary>
        internal static string Fit(TMP_Text tmp, string text, float width)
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

        /// <summary>
        /// For very long player names, force the message onto the next line right
        /// after the "&gt;" so it does not run past the name column.
        /// </summary>
        private static string ApplyNameWrap(string name, string text, PluginConfig settings)
        {
            var threshold = settings.NameWrapThreshold.Value;
            if (threshold > 0 && !string.IsNullOrEmpty(name) && name.Length > threshold)
            {
                return "\n" + text;
            }

            return text;
        }

        /// <summary>
        /// Pixel metrics of one chat row, used both by the bilingual layout and
        /// by the failure overlay (which has to sit exactly on the translation
        /// line).
        /// </summary>
        internal struct ChatLineMetrics
        {
            public float LineWidth;
            public float LineHeight;
            public float SpaceWidth;
            public float NameWidth;
            public int IndentSpaces;
            public float IndentPixels;
            public int OriginalLines;
        }

        /// <summary>
        /// Measures the row with the same rules as <see cref="IndentAndWrap"/>:
        /// name column width, space width, line height and how many lines the
        /// original occupies (so the failure text can be placed on the line
        /// below it).
        /// </summary>
        internal static bool TryMeasure(
            TextWidget textWidget,
            string name,
            string original,
            out ChatLineMetrics metrics)
        {
            metrics = default;
            var tmp = textWidget != null ? textWidget.TextMeshPro : null;
            var rect = textWidget != null ? textWidget.Rect : null;
            if (tmp == null || rect == null)
            {
                return false;
            }

            var lineWidth = rect.rect.width;
            if (lineWidth <= 20f)
            {
                return false;
            }

            var settings = SimpleTranslationPlugin.Settings;

            var lineHeight = tmp.fontSize;
            try
            {
                var font = tmp.font;
                if (font != null && font.faceInfo.pointSize > 0f)
                {
                    lineHeight = tmp.fontSize *
                        (font.faceInfo.lineHeight / font.faceInfo.pointSize);
                }
            }
            catch
            {
                // Keep the font-size fallback.
            }

            if (lineHeight < 4f || lineHeight > 200f)
            {
                lineHeight = tmp.fontSize * 1.2f;
            }

            var spaceWidth = Mathf.Max(1f,
                (tmp.GetPreferredValues("x  x", 0f, 0f).x -
                 tmp.GetPreferredValues("xx", 0f, 0f).x) * 0.5f);
            var nameWidth = string.IsNullOrEmpty(name)
                ? 0f
                : tmp.GetPreferredValues(name + ">", 0f, 0f).x + spaceWidth;

            var originalWidth = string.IsNullOrEmpty(original)
                ? 0f
                : tmp.GetPreferredValues(original, 0f, 0f).x;

            var explicitLines = 1;
            if (!string.IsNullOrEmpty(original))
            {
                for (var i = 0; i < original.Length; i++)
                {
                    if (original[i] == '\n')
                    {
                        explicitLines++;
                    }
                }
            }

            var wrappedLines = originalWidth > 0f
                ? Mathf.Max(1, Mathf.CeilToInt(originalWidth / lineWidth))
                : 1;
            var originalLines = explicitLines * wrappedLines;

            var isServerMessage = string.IsNullOrEmpty(name);
            var leftAlign = settings != null && settings.ChatLeftAlign.Value;
            var indentPixels = isServerMessage || leftAlign ||
                               originalWidth > lineWidth - nameWidth
                ? 0f
                : nameWidth;

            var indentSpaces = Mathf.Clamp(
                Mathf.FloorToInt(indentPixels / spaceWidth) - 2,
                0,
                80);

            metrics = new ChatLineMetrics
            {
                LineWidth = lineWidth,
                LineHeight = lineHeight,
                SpaceWidth = spaceWidth,
                NameWidth = nameWidth,
                IndentSpaces = indentSpaces,
                IndentPixels = indentSpaces * spaceWidth,
                OriginalLines = originalLines,
            };

            return true;
        }

        /// <summary>
        /// Builds the final RichText for a chat row (or the preview) with a
        /// TMP-measured hanging indent: wrapped lines are indented by the pixel
        /// width of "Name&gt; " via the &lt;line-indent&gt; tag. If the original
        /// message itself already wraps past the name column, the translation is
        /// left flush instead (per design: no double indent).
        /// </summary>
        public static string BuildLayoutRichText(
            MultiplayerChatScript script,
            TextWidget textWidget,
            string name,
            string original,
            ChatTranslationMode mode,
            string error)
        {
            var settings = SimpleTranslationPlugin.Settings;
            if (settings == null || script == null || script.Widget == null)
            {
                return null;
            }

            var service = SimpleTranslationPlugin.Translations;
            string translated = null;
            var hasTranslation = service != null &&
                                 service.TryGetVisible(original ?? string.Empty, out translated) &&
                                 !string.IsNullOrWhiteSpace(translated);

            var wrapThreshold = settings.NameWrapThreshold.Value;
            var wrapName = wrapThreshold > 0 &&
                           !string.IsNullOrEmpty(name) &&
                           name.Length > wrapThreshold;

            string display;
            if (hasTranslation && mode == ChatTranslationMode.Overwrite)
            {
                display = translated;
            }
            else if (hasTranslation && mode == ChatTranslationMode.Bilingual)
            {
                display = original + "\n" + IndentAndWrap(
                    textWidget, name, original, translated, settings);
            }
            else if (!string.IsNullOrEmpty(error) && mode == ChatTranslationMode.Overwrite)
            {
                // Failure text goes exactly where the translation would: after
                // "Name> " (the format wraps the line in the name).
                display = BuildErrorLine(textWidget, name, original, error, false);
            }
            else if (!string.IsNullOrEmpty(error) && mode == ChatTranslationMode.Bilingual)
            {
                // ... and on the translation line for bilingual, with the same
                // indent, font size and line height as any other chat text.
                display = original + "\n" + BuildErrorLine(textWidget, name, original, error, true);
            }
            else
            {
                display = original ?? string.Empty;
            }

            if (wrapName)
            {
                display = "\n" + display;
            }

            var format = script.Widget.Stylesheet != null
                ? script.Widget.Stylesheet.GetConstant(
                    name != null ? "ChatMessageFormat" : "ServerMessageFormat")
                : null;

            if (string.IsNullOrEmpty(format))
            {
                return null;
            }

            return format.Replace("{Name}", name ?? string.Empty).Replace("{Message}", display);
        }

        /// <summary>
        /// TMP's &lt;line-indent&gt; tag ended up as a tiny fixed indent on this
        /// TMP build, so wrap the translation manually at the measured pixel
        /// width and prefix every line with spaces whose count is derived from
        /// the same pixel width. Original text is never indented.
        /// </summary>
        private static string IndentAndWrap(
            TextWidget textWidget,
            string name,
            string original,
            string translated,
            PluginConfig settings)
        {
            if (string.IsNullOrEmpty(translated))
            {
                return translated;
            }

            var tmp = textWidget != null ? textWidget.TextMeshPro : null;
            if (tmp == null || !TryMeasure(textWidget, name, original, out var metrics))
            {
                return translated;
            }

            // TryMeasure already mirrors this rule: server messages, left align
            // and originals that wrap past the name column are flush.
            var available = Mathf.Max(20f, metrics.LineWidth - metrics.IndentPixels);
            return WrapWithIndent(tmp, translated, available, metrics.IndentSpaces);
        }

        private static string WrapWithIndent(
            TMP_Text tmp, string text, float availableWidth, int indentSpaces)
        {
            if (tmp == null || string.IsNullOrEmpty(text))
            {
                return text;
            }

            var indent = indentSpaces > 0 ? new string(' ', indentSpaces) : string.Empty;
            var builder = new System.Text.StringBuilder(text.Length + indentSpaces * 8);
            var rawLines = text.Split('\n');

            for (var lineIndex = 0; lineIndex < rawLines.Length; lineIndex++)
            {
                var remaining = rawLines[lineIndex];
                if (remaining.Length == 0)
                {
                    builder.Append('\n');
                    continue;
                }

                while (remaining.Length > 0)
                {
                    var fit = remaining.Length;
                    while (fit > 1 &&
                           tmp.GetPreferredValues(remaining.Substring(0, fit), 0f, 0f).x > availableWidth)
                    {
                        fit--;
                    }

                    builder.Append(indent);
                    builder.Append(remaining.Substring(0, fit));
                    remaining = remaining.Substring(fit);

                    if (remaining.Length > 0 || lineIndex < rawLines.Length - 1)
                    {
                        builder.Append('\n');
                    }
                }
            }

            return builder.ToString();
        }

        public static string BuildRichText(MultiplayerChatScript script, object message)
        {
            if (script == null || message == null || FormatMethod == null)
            {
                return null;
            }

            try
            {
                var name = ChatReflection.GetPlayerName(message);
                var text = ChatReflection.GetMessageText(message);
                return FormatMethod.Invoke(script, new object[] { name, text }) as string;
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "SimpleTranslation: FormatMessageRichText invoke failed: " + ex);
                return null;
            }
        }

        public static string TooltipFor(object message)
        {
            if (message == null)
            {
                return null;
            }

            var settings = SimpleTranslationPlugin.Settings;
            if (settings == null || !settings.Enabled.Value)
            {
                return null;
            }

            var mode = settings.ResolveMode();
            if (mode == ChatTranslationMode.Bilingual)
            {
                return null;
            }

            var raw = ChatReflection.GetMessageText(message) ?? string.Empty;
            var original = StripTags(raw);

            // Language exclusion: no translation is requested, so do not keep
            // showing "translating..." forever in the bubble either.
            if (mode == ChatTranslationMode.Bubble && LanguageFilter.IsExcluded(raw))
            {
                return null;
            }

            // Bubble mode keeps the original in the row, so the failure has to
            // surface in the translation bubble.
            var error = ChatStatusOverlay.GetError(raw);
            if (mode == ChatTranslationMode.Bubble && !string.IsNullOrEmpty(error))
            {
                return "× 翻译失败：\n" + Truncate(StripTags(error), 600);
            }

            if (mode == ChatTranslationMode.Overwrite)
            {
                return Truncate(original, 800);
            }

            var service = SimpleTranslationPlugin.Translations;
            if (service != null &&
                service.TryGetVisible(raw, out var translated) &&
                !string.IsNullOrWhiteSpace(translated))
            {
                return Truncate(StripTags(translated), 800);
            }

            return "翻译中… / translating...";
        }

        public static string StripTags(string value)
        {
            if (string.IsNullOrEmpty(value) || value.IndexOf('<') < 0)
            {
                return value;
            }

            return TagPattern.Replace(value, string.Empty);
        }

        public static string Truncate(string value, int max)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }

            return value.Length <= max ? value : value.Substring(0, max) + "…";
        }
    }
}
