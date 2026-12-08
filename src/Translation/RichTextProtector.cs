using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SimpleTranslation
{
    /// <summary>
    /// Replaces TMP rich-text tags with private-use placeholders before sending
    /// the message to a translation API, then restores them afterwards. Without
    /// this, services like Google/DeepL may translate or drop &lt;link&gt; tags and
    /// break clickable URLs in chat.
    /// </summary>
    internal static class RichTextProtector
    {
        private const char PlaceholderStart = '\uE000';
        private const char PlaceholderEnd = '\uE001';

        private static readonly Regex TagPattern =
            new Regex("<[^<>]{1,300}>", RegexOptions.Compiled);

        public static string Protect(string text, out List<string> tags)
        {
            tags = null;
            if (string.IsNullOrEmpty(text) || text.IndexOf('<') < 0)
            {
                return text;
            }

            var collected = new List<string>();
            var result = TagPattern.Replace(text, match =>
            {
                collected.Add(match.Value);
                return PlaceholderStart + (collected.Count - 1).ToString() + PlaceholderEnd;
            });

            tags = collected;
            return result;
        }

        public static string Restore(string text, List<string> tags)
        {
            if (string.IsNullOrEmpty(text) || tags == null || tags.Count == 0)
            {
                return text;
            }

            for (var i = 0; i < tags.Count; i++)
            {
                text = text.Replace(
                    PlaceholderStart + i.ToString() + PlaceholderEnd,
                    tags[i]);
            }

            return text;
        }
    }
}
