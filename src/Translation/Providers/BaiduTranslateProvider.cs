using System;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BepInEx.Logging;
using Newtonsoft.Json.Linq;

namespace SimpleTranslation
{
    internal sealed class BaiduTranslateProvider : HttpProviderBase
    {
        private const string DefaultEndpoint =
            "https://fanyi-api.baidu.com/api/trans/vip/translate";

        public BaiduTranslateProvider(PluginConfig config, ManualLogSource log)
            : base(config, log)
        {
        }

        public override string Name
        {
            get { return "baidu"; }
        }

        // The API rejects q over 6000 bytes; 1200 chars leaves room for
        // multi-byte CJK characters.
        public override int ChunkChars
        {
            get { return 1200; }
        }

        public override async Task<string> TranslateAsync(
            string text,
            string sourceLanguage,
            string targetLanguage,
            CancellationToken cancellationToken)
        {
            var appId = RequireKey(Config.BaiduAppId.Value, "Baidu AppId");
            var secretKey = RequireKey(Config.BaiduSecretKey.Value, "Baidu SecretKey");

            var endpoint = string.IsNullOrWhiteSpace(Config.BaiduEndpoint.Value)
                ? DefaultEndpoint
                : Config.BaiduEndpoint.Value.Trim();

            var from = MapLanguage(string.IsNullOrWhiteSpace(sourceLanguage) ? "auto" : sourceLanguage);
            var to = MapLanguage(targetLanguage);
            var salt = DateTime.UtcNow.Ticks.ToString();
            var sign = Md5Hex(appId + text + salt + secretKey);

            var url = endpoint
                + "?q=" + Uri.EscapeDataString(text)
                + "&from=" + Uri.EscapeDataString(from)
                + "&to=" + Uri.EscapeDataString(to)
                + "&appid=" + Uri.EscapeDataString(appId)
                + "&salt=" + Uri.EscapeDataString(salt)
                + "&sign=" + sign;

            using (var response = await Http.GetAsync(url, HttpCompletionOption.ResponseContentRead, cancellationToken)
                       .ConfigureAwait(false))
            {
                var payload = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw new TranslationException(
                        "Baidu HTTP " + (int)response.StatusCode + ": " + Truncate(payload, 200));
                }

                JObject root;
                try
                {
                    root = JObject.Parse(payload);
                }
                catch (Exception ex)
                {
                    throw new TranslationException("Baidu returned invalid JSON: " + Truncate(payload, 200), ex);
                }

                var errorCode = root["error_code"]?.ToString();
                if (!string.IsNullOrEmpty(errorCode) && errorCode != "0")
                {
                    // 54001 usually means AppId/SecretKey mismatch or swapped.
                    Log?.LogWarning(
                        "[Baidu] error " + errorCode
                        + " appid=" + Mask(appId)
                        + " sign=" + sign.Substring(0, Math.Min(8, sign.Length))
                        + " qlen=" + text.Length
                        + " from=" + from + " to=" + to);
                    throw new TranslationException(
                        "Baidu error " + errorCode + ": " + (root["error_msg"]?.ToString() ?? "unknown")
                        + " (check Baidu AppId/SecretKey; 54001 = invalid sign)");
                }

                var results = root["trans_result"] as JArray;
                if (results == null || results.Count == 0)
                {
                    throw new TranslationException("Baidu returned no trans_result");
                }

                var builder = new StringBuilder();
                for (var i = 0; i < results.Count; i++)
                {
                    var piece = results[i]?["dst"]?.ToString();
                    if (!string.IsNullOrEmpty(piece))
                    {
                        if (builder.Length > 0)
                        {
                            builder.Append('\n');
                        }

                        builder.Append(piece);
                    }
                }

                var result = builder.ToString().Trim();
                if (result.Length == 0)
                {
                    throw new TranslationException("Baidu returned an empty translation");
                }

                return result;
            }
        }

        private static string Mask(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= 4)
            {
                return "****";
            }

            return value.Substring(0, 4) + "***";
        }

        private static string Md5Hex(string value)
        {
            using (var md5 = MD5.Create())
            {
                var hash = md5.ComputeHash(Encoding.UTF8.GetBytes(value));
                var builder = new StringBuilder(hash.Length * 2);
                foreach (var b in hash)
                {
                    builder.Append(b.ToString("x2"));
                }

                return builder.ToString();
            }
        }

        private static string MapLanguage(string language)
        {
            switch ((language ?? "en").Trim().ToLowerInvariant())
            {
                case "auto":
                    return "auto";
                case "zh":
                case "zh-cn":
                case "zh-hans":
                    return "zh";
                case "zh-tw":
                case "zh-hk":
                case "zh-hant":
                    return "cht";
                case "en":
                case "en-us":
                case "en-gb":
                    return "en";
                case "ja":
                    return "jp";
                case "ko":
                    return "kor";
                case "fr":
                    return "fra";
                case "es":
                    return "spa";
                case "it":
                    return "it";
                case "de":
                    return "de";
                case "ru":
                    return "ru";
                case "pt":
                    return "pt";
                case "tr":
                    return "tr";
                case "vi":
                    return "vie";
                case "id":
                    return "id";
                case "th":
                    return "th";
                case "ar":
                    return "ara";
                case "hi":
                    return "hi";
                default:
                    return language;
            }
        }
    }
}
