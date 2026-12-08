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
                    service.TryGet(message, out var translated) &&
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
            ChatTranslationMode mode)
        {
            var settings = SimpleTranslationPlugin.Settings;
            if (settings == null || script == null || script.Widget == null)
            {
                return null;
            }

            var service = SimpleTranslationPlugin.Translations;
            string translated = null;
            var hasTranslation = service != null &&
                                 service.TryGet(original ?? string.Empty, out translated) &&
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
            var lineWidth = textWidget != null && textWidget.Rect != null
                ? textWidget.Rect.rect.width
                : 0f;

            if (tmp == null || lineWidth <= 20f)
            {
                return translated;
            }

            var nameWidth = tmp.GetPreferredValues((name ?? string.Empty) + ">", 0f, 0f).x;
            // Leading/trailing single spaces get trimmed by TMP's preferred
            // size calculation, so measure two spaces between letters and
            // halve the difference instead.
            var spaceWidth = Mathf.Max(1f,
                (tmp.GetPreferredValues("x  x", 0f, 0f).x -
                 tmp.GetPreferredValues("xx", 0f, 0f).x) * 0.5f);
            nameWidth += spaceWidth;

            var originalWidth = tmp.GetPreferredValues(original ?? string.Empty, 0f, 0f).x;

            // Server messages carry no player name (ServerMessageFormat), so
            // there is no name column to align with.
            var isServerMessage = string.IsNullOrEmpty(name);

            // If the original already wraps past the name column, translation is
            // flush; otherwise indent by name + ">" + space.
            var indentPixels = isServerMessage ||
                               settings.ChatLeftAlign.Value ||
                               originalWidth > lineWidth - nameWidth
                ? 0f
                : nameWidth;

            // -1 kept the translated line one space narrower than the
            // original message column; one more removes the extra space the
            // player could see on unwrapped originals.
            var indentSpaces = Mathf.Clamp(
                Mathf.FloorToInt(indentPixels / spaceWidth) - 2,
                0,
                80);
            var available = Mathf.Max(20f, lineWidth - indentSpaces * spaceWidth);

            return WrapWithIndent(tmp, translated, available, indentSpaces);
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

            if (mode == ChatTranslationMode.Overwrite)
            {
                return Truncate(original, 800);
            }

            var service = SimpleTranslationPlugin.Translations;
            if (service != null &&
                service.TryGet(raw, out var translated) &&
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
