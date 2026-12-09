using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BepInEx.Logging;
using Newtonsoft.Json.Linq;

namespace SimpleTranslation
{
    /// <summary>
    /// MyMemory public "get" endpoint. No key is required; each query may carry
    /// at most 500 UTF-8 bytes, so long chat messages are split at whitespace /
    /// punctuation and stitched back together with the original separators.
    ///
    /// HTTP 200 does not mean success: responseStatus and quotaFinished decide,
    /// and error text is delivered inside responseData.translatedText. MyMemory
    /// also has no "auto" source language, so auto is resolved with a small
    /// local script detector.
    /// </summary>
    internal sealed class MyMemoryTranslateProvider : HttpProviderBase
    {
        private const string DefaultEndpoint = "https://api.mymemory.translated.net/get";

        // The documented limit is 500 UTF-8 bytes of q; keep a margin so a
        // multi-byte character can never be split across two queries.
        private const int MaxQueryBytes = 480;

        public MyMemoryTranslateProvider(PluginConfig config, ManualLogSource log)
            : base(config, log)
        {
        }

        public override string Name
        {
            get { return "mymemory"; }
        }

        public override async Task<string> TranslateAsync(
            string text,
            string sourceLanguage,
            string targetLanguage,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            var target = MapLanguage(targetLanguage);
            var source = ResolveSource(sourceLanguage, text);
            if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
            {
                // MyMemory only handles real language pairs; translating a
                // message into its own language is a no-op.
                return text;
            }

            var chunks = SplitByBytes(text, out var separators);
            var interval = Math.Max(0, Config.RequestIntervalMs.Value);
            var builder = new StringBuilder(text.Length);

            for (var i = 0; i < chunks.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (i > 0 && interval > 0)
                {
                    // The free endpoint rate-limits bursts; space the extra
                    // chunks of one long message out a little.
                    await Task.Delay(Math.Min(interval, 500), cancellationToken).ConfigureAwait(false);
                }

                var translated = await QueryAsync(chunks[i], source, target, cancellationToken)
                    .ConfigureAwait(false);
                builder.Append(translated);
                if (i < separators.Count)
                {
                    builder.Append(separators[i]);
                }
            }

            return builder.ToString();
        }

        private async Task<string> QueryAsync(
            string text,
            string source,
            string target,
            CancellationToken cancellationToken)
        {
            var endpoint = (Config.MyMemoryEndpoint.Value ?? string.Empty).Trim();
            if (endpoint.Length == 0)
            {
                endpoint = DefaultEndpoint;
            }

            var url = endpoint
                + (endpoint.IndexOf('?') >= 0 ? "&" : "?")
                + "q=" + Uri.EscapeDataString(text)
                + "&langpair=" + Uri.EscapeDataString(source + "|" + target);

            var email = (Config.MyMemoryEmail.Value ?? string.Empty).Trim();
            if (email.Length > 0)
            {
                url += "&de=" + Uri.EscapeDataString(email);
            }

            using (var response = await Http
                       .GetAsync(url, HttpCompletionOption.ResponseContentRead, cancellationToken)
                       .ConfigureAwait(false))
            {
                var payload = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                JObject root = null;
                try
                {
                    root = JObject.Parse(payload);
                }
                catch
                {
                    // Handled below: either an HTTP error or invalid JSON.
                }

                if (root == null)
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new TranslationException(
                            "MyMemory HTTP " + (int)response.StatusCode + ": " + Truncate(payload, 200));
                    }

                    throw new TranslationException(
                        "MyMemory returned invalid JSON: " + Truncate(payload, 200));
                }

                var status = ReadInt(root["responseStatus"], response.IsSuccessStatusCode ? 200 : (int)response.StatusCode);
                var details = root["responseDetails"] != null ? root["responseDetails"].ToString() : string.Empty;
                var quotaFinished = root["quotaFinished"] != null
                    && root["quotaFinished"].Type == JTokenType.Boolean
                    && root["quotaFinished"].Value<bool>();

                if (quotaFinished)
                {
                    // The email only raises the daily cap; it cannot restore a
                    // quota that is already spent for the current UTC day, so
                    // log whether de= was attached before blaming the config.
                    Log?.LogWarning(
                        "SimpleTranslation: mymemory quota finished (de= attached="
                        + (email.Length > 0) + ")");
                    throw new TranslationException(QuotaMessage());
                }

                if (status != 200)
                {
                    throw new TranslationException(DescribeError(status, details, source, target));
                }

                var translated = ReadString(root.SelectToken("responseData.translatedText"));
                if (string.IsNullOrWhiteSpace(translated))
                {
                    // Older answers occasionally leave translatedText empty and
                    // keep the real result in the matches list.
                    translated = ReadString(root.SelectToken("matches[0].translation"));
                }

                if (string.IsNullOrWhiteSpace(translated))
                {
                    throw new TranslationException(
                        "MyMemory returned an empty translation (" + Truncate(details, 200) + ")");
                }

                return translated.Trim();
            }
        }

        /// <summary>
        /// Splits on the UTF-8 byte budget, preferring a break at whitespace or
        /// punctuation in the second half of the chunk. Trailing whitespace is
        /// kept in <paramref name="separators"/> so the stitched result keeps
        /// the original spacing.
        /// </summary>
        private static List<string> SplitByBytes(string text, out List<string> separators)
        {
            var chunks = new List<string>();
            separators = new List<string>();

            var index = 0;
            while (index < text.Length)
            {
                var end = index;
                var bytes = 0;
                while (end < text.Length)
                {
                    var step = 1;
                    if (text[end] == '[' && end + 1 < text.Length && text[end + 1] == '[')
                    {
                        // Never split a RichTextProtector placeholder like
                        // [[0]]: send it as one token even if it overflows the
                        // budget by a few bytes (500 is the hard limit and the
                        // budget keeps a 20 byte margin).
                        var close = text.IndexOf("]]", end + 2, StringComparison.Ordinal);
                        if (close > 0)
                        {
                            step = close + 2 - end;
                        }
                    }
                    else if (char.IsHighSurrogate(text[end])
                        && end + 1 < text.Length
                        && char.IsLowSurrogate(text[end + 1]))
                    {
                        step = 2;
                    }

                    var length = Encoding.UTF8.GetByteCount(text.Substring(end, step));
                    if (bytes + length > MaxQueryBytes)
                    {
                        break;
                    }

                    bytes += length;
                    end += step;
                }

                if (end <= index)
                {
                    end = index + 1;
                }

                var breakAt = end;
                var half = index + (end - index) / 2;
                for (var i = end - 1; i > half; i--)
                {
                    if (IsBreakChar(text[i]))
                    {
                        breakAt = i + 1;
                        break;
                    }
                }

                var piece = text.Substring(index, breakAt - index);
                var contentEnd = piece.Length;
                while (contentEnd > 0 && char.IsWhiteSpace(piece[contentEnd - 1]))
                {
                    contentEnd--;
                }

                if (contentEnd == 0)
                {
                    // Whitespace-only chunk: keep it in the previous separator
                    // and do not spend a request on it.
                    if (separators.Count > 0)
                    {
                        separators[separators.Count - 1] += piece;
                    }

                    index = breakAt;
                    continue;
                }

                chunks.Add(piece.Substring(0, contentEnd));
                separators.Add(piece.Substring(contentEnd));
                index = breakAt;
            }

            return chunks;
        }

        private static bool IsBreakChar(char c)
        {
            if (char.IsWhiteSpace(c))
            {
                return true;
            }

            switch (c)
            {
                case '。':
                case '，':
                case '！':
                case '？':
                case '；':
                case '：':
                case '、':
                case '.':
                case ',':
                case '!':
                case '?':
                case ';':
                case ':':
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// MyMemory needs an explicit source language. When the user leaves
        /// General/SourceLanguage at "auto", guess from the script so a CJK
        /// message is not sent as en|zh-CN.
        /// </summary>
        private static string ResolveSource(string sourceLanguage, string text)
        {
            var value = (sourceLanguage ?? string.Empty).Trim();
            if (value.Length > 0 && !value.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                return MapLanguage(value);
            }

            return GuessSource(text);
        }

        private static string GuessSource(string text)
        {
            var han = 0;
            var kana = 0;
            var hangul = 0;
            var cyrillic = 0;
            var latin = 0;

            foreach (var c in text)
            {
                if (c >= 0x3040 && c <= 0x30FF)
                {
                    kana++;
                }
                else if (c >= 0xAC00 && c <= 0xD7AF)
                {
                    hangul++;
                }
                else if (c >= 0x4E00 && c <= 0x9FFF)
                {
                    han++;
                }
                else if (c >= 0x0400 && c <= 0x04FF)
                {
                    cyrillic++;
                }
                else if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z'))
                {
                    latin++;
                }
            }

            if (hangul > 0 && hangul >= han && hangul >= kana)
            {
                return "ko";
            }

            if (kana > 0)
            {
                return "ja";
            }

            if (han > 0)
            {
                return "zh-CN";
            }

            if (cyrillic > 0)
            {
                return "ru";
            }

            return latin > 0 ? "en" : "en";
        }

        /// <summary>
        /// MyMemory accepts two-letter codes and Chinese locale codes. Other
        /// locales (en-US, ja-JP, ...) are reduced to their primary language.
        /// </summary>
        private static string MapLanguage(string language)
        {
            var value = (language ?? string.Empty).Trim();
            if (value.Length == 0)
            {
                return "en";
            }

            switch (value.ToLowerInvariant())
            {
                case "zh":
                case "zh-cn":
                case "zh-hans":
                case "zh-sg":
                    return "zh-CN";
                case "zh-tw":
                case "zh-hk":
                case "zh-hant":
                    return "zh-TW";
            }

            var dash = value.IndexOf('-');
            return dash > 0 ? value.Substring(0, dash) : value;
        }

        private static int ReadInt(JToken token, int fallback)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return fallback;
            }

            if (token.Type == JTokenType.Integer)
            {
                return token.Value<int>();
            }

            return int.TryParse(token.ToString(), out var value) ? value : fallback;
        }

        private static string ReadString(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return null;
            }

            return token.ToString();
        }

        private static string DescribeError(int status, string details, string source, string target)
        {
            var text = details ?? string.Empty;

            if (text.IndexOf("INVALID LANGUAGE PAIR", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "MyMemory does not support the language pair " + source + "|" + target
                    + ". Set General/SourceLanguage to a supported code or change General/TargetLanguage.";
            }

            if (text.IndexOf("QUERY LENGTH LIMIT", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "MyMemory refused the query as too long even at " + MaxQueryBytes
                    + " bytes per chunk; shorten the chat message.";
            }

            if (text.IndexOf("ALL AVAILABLE FREE TRANSLATIONS", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return QuotaMessage();
            }

            return "MyMemory responseStatus " + status + ": " + Truncate(text, 200);
        }

        private static string QuotaMessage()
        {
            return "MyMemory daily quota finished. Free limit: 5000 characters/day per IP, "
                + "50000/day when MyMemory/Email is set (sent as de=). The counter resets at "
                + "00:00 UTC, so setting the email cannot restore a quota that is already spent "
                + "today; wait for the reset or switch Translation/Provider.";
        }
    }
}
