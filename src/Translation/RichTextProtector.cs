using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SimpleTranslation
{
    /// <summary>
    /// Replaces TMP rich-text tags with ASCII placeholders before sending the
    /// message to a translation API, then restores them afterwards. Without
    /// this, services like Google/DeepL may translate or drop &lt;link&gt; tags and
    /// break clickable URLs in chat.
    ///
    /// The placeholders used to be private-use characters (U+E000/U+E001).
    /// Translation services silently drop or rewrite those as "tofu" glyphs,
    /// so tags such as &lt;#4D754D&gt; came back as a row of small boxes.
    /// ASCII markers survive every backend we support; the restore step also
    /// tolerates spacing/wording changes and cleans up leftovers.
    /// </summary>
    internal static class RichTextProtector
    {
        private static readonly Regex TagPattern =
            new Regex("<[^<>]{1,300}>", RegexOptions.Compiled);

        // Matches [[0]], [[ 0 ]], [0], 【0】, ［［0］］ — anything the backend
        // may have done to the marker.
        private static readonly Regex PlaceholderPattern = new Regex(
            @"[\[［【]{1,2}\s*(\d+)\s*[\]］】]{1,2}",
            RegexOptions.Compiled);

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
                return "[[" + (collected.Count - 1) + "]]";
            });

            tags = collected;
            return result;
        }

        /// <summary>
        /// Replaces TMP tags with [[n]] placeholders appended to an existing
        /// token list (used by TextFilter so fragments and tags share one
        /// numbering space).
        /// </summary>
        internal static string ProtectInto(string text, List<string> sink)
        {
            if (string.IsNullOrEmpty(text) || sink == null || text.IndexOf('<') < 0)
            {
                return text;
            }

            return TagPattern.Replace(text, match =>
            {
                sink.Add(match.Value);
                return "[[" + (sink.Count - 1) + "]]";
            });
        }

        public static string Restore(string text, List<string> tags)
        {
            if (string.IsNullOrEmpty(text) || tags == null || tags.Count == 0)
            {
                return text;
            }

            // Exact match first (keeps the common case cheap).
            for (var i = 0; i < tags.Count; i++)
            {
                text = text.Replace("[[" + i + "]]", tags[i]);
            }

            // Then tolerate spacing / bracket variants produced by the backend.
            text = PlaceholderPattern.Replace(text, match =>
            {
                if (int.TryParse(match.Groups[1].Value, out var index) &&
                    index >= 0 && index < tags.Count)
                {
                    return tags[index];
                }

                return string.Empty;
            });

            // Drop any leftover private-use characters from older builds.
            return text.Replace("\uE000", string.Empty).Replace("\uE001", string.Empty);
        }
    }
}
