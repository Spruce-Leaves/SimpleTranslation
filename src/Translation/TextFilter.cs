using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SimpleTranslation
{
    /// <summary>
    /// Configurable text filter applied before a translation request:
    ///
    ///   1. Full blacklist (Filter/FullBlacklist): if any regex matches the
    ///      whole message, the message is not translated at all.
    ///   2. Base interception: a message with no letter at all (\p{L}) - only
    ///      digits/symbols/emoji - is not translated.
    ///   3. Fragment blacklist (Filter/FragmentBlacklist): every regex match is
    ///      replaced by an ASCII [[n]] placeholder, so @names, URLs and the
    ///      like are never sent to the API.
    ///   4. Restore: after the API returns, placeholders are expanded back with
    ///      tolerance for [[0]], [0], 【0】, ［［0］］ (see RichTextProtector).
    ///
    /// Both settings use C# regex syntax and are lists separated by ';'
    /// (newlines also work). An invalid pattern is logged and skipped instead
    /// of breaking translation.
    /// </summary>
    internal static class TextFilter
    {
        private static readonly Regex LetterPattern =
            new Regex(@"\p{L}", RegexOptions.Compiled);

        private static readonly List<Regex> EmptyFull = new List<Regex>();

        private static List<Regex> _full;
        private static Regex _fragments;
        private static string _fullSource;
        private static string _fragmentSource;

        /// <summary>Drops the compiled patterns; called when the config changes.</summary>
        public static void Invalidate()
        {
            _full = null;
            _fragments = null;
            _fullSource = null;
            _fragmentSource = null;
        }

        /// <summary>
        /// True when the message must not be translated at all: full blacklist
        /// hit, or no language character in it.
        /// </summary>
        public static bool ShouldSkip(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            var patterns = FullPatterns();
            for (var i = 0; i < patterns.Count; i++)
            {
                try
                {
                    if (patterns[i].IsMatch(text))
                    {
                        return true;
                    }
                }
                catch
                {
                    // a broken pattern must never block translation
                }
            }

            return !LetterPattern.IsMatch(text);
        }

        /// <summary>
        /// Replaces fragment-blacklist matches and TMP tags with [[n]]
        /// placeholders. <paramref name="tokens"/> is null when nothing matched.
        /// </summary>
        public static string Protect(string text, out List<string> tokens)
        {
            tokens = null;
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }

            var collected = new List<string>();
            var result = text;

            var fragment = FragmentPattern();
            if (fragment != null)
            {
                result = fragment.Replace(result, match =>
                {
                    if (!match.Success || match.Length == 0)
                    {
                        return match.Value;
                    }

                    collected.Add(match.Value);
                    return "[[" + (collected.Count - 1) + "]]";
                });
            }

            result = RichTextProtector.ProtectInto(result, collected);

            if (collected.Count > 0)
            {
                tokens = collected;
            }

            return result;
        }

        public static string Restore(string text, List<string> tokens)
        {
            if (tokens == null || tokens.Count == 0)
            {
                return text;
            }

            return RichTextProtector.Restore(text, tokens);
        }

        private static List<Regex> FullPatterns()
        {
            var settings = SimpleTranslationPlugin.Settings;
            if (settings == null)
            {
                return EmptyFull;
            }

            var source = settings.FilterFullBlacklist.Value ?? string.Empty;
            if (_full != null && string.Equals(source, _fullSource, StringComparison.Ordinal))
            {
                return _full;
            }

            _full = CompileList(source, "full blacklist");
            _fullSource = source;
            return _full;
        }

        private static Regex FragmentPattern()
        {
            var settings = SimpleTranslationPlugin.Settings;
            if (settings == null)
            {
                return null;
            }

            var source = settings.FilterFragmentBlacklist.Value ?? string.Empty;
            if (_fragments != null &&
                string.Equals(source, _fragmentSource, StringComparison.Ordinal))
            {
                return _fragments;
            }

            _fragments = CompileCombined(source, "fragment blacklist");
            _fragmentSource = source;
            return _fragments;
        }

        private static List<Regex> CompileList(string source, string name)
        {
            var list = new List<Regex>();
            foreach (var pattern in Split(source))
            {
                var regex = Compile(pattern, name);
                if (regex != null)
                {
                    list.Add(regex);
                }
            }

            return list;
        }

        private static Regex CompileCombined(string source, string name)
        {
            var patterns = Split(source);
            var combined = new System.Text.StringBuilder();
            for (var i = 0; i < patterns.Length; i++)
            {
                var regex = Compile(patterns[i], name);
                if (regex == null)
                {
                    continue;
                }

                if (combined.Length > 0)
                {
                    combined.Append('|');
                }

                combined.Append("(?:").Append(patterns[i]).Append(')');
            }

            return combined.Length > 0
                ? Compile(combined.ToString(), name)
                : null;
        }

        private static Regex Compile(string pattern, string name)
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                return null;
            }

            try
            {
                return new Regex(pattern, RegexOptions.Compiled);
            }
            catch (Exception ex)
            {
                SimpleTranslationPlugin.Log?.LogWarning(
                    "filter: invalid " + name + " pattern '" + pattern + "': " + ex.Message);
                return null;
            }
        }

        private static string[] Split(string source)
        {
            if (string.IsNullOrWhiteSpace(source))
            {
                return Array.Empty<string>();
            }

            var parts = source.Split(new[] { ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var list = new List<string>(parts.Length);
            for (var i = 0; i < parts.Length; i++)
            {
                var pattern = parts[i].Trim();
                if (pattern.Length > 0)
                {
                    list.Add(pattern);
                }
            }

            return list.ToArray();
        }
    }
}
