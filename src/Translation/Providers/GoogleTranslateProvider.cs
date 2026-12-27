using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BepInEx.Logging;
using Newtonsoft.Json.Linq;

namespace SimpleTranslation
{
    internal sealed class GoogleTranslateProvider : HttpProviderBase
    {
        private const string DefaultEndpoint =
            "https://translate.googleapis.com/translate_a/single";

        public GoogleTranslateProvider(PluginConfig config, ManualLogSource log)
            : base(config, log)
        {
        }

        public override string Name
        {
            get { return "google"; }
        }

        // The free GET endpoint has a URL length limit; split long texts so
        // each query stays comfortably small.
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
            var endpoint = string.IsNullOrWhiteSpace(Config.GoogleEndpoint.Value)
                ? DefaultEndpoint
                : Config.GoogleEndpoint.Value.Trim();

            var source = string.IsNullOrWhiteSpace(sourceLanguage) ? "auto" : sourceLanguage;
            var target = MapLanguage(targetLanguage);

            var url = endpoint
                + "?client=gtx&sl=" + Uri.EscapeDataString(source)
                + "&tl=" + Uri.EscapeDataString(target)
                + "&dt=t&q=" + Uri.EscapeDataString(text);

            using (var response = await Http.GetAsync(url, HttpCompletionOption.ResponseContentRead, cancellationToken)
                       .ConfigureAwait(false))
            {
                var payload = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    if ((int)response.StatusCode == 429)
                    {
                        throw new TranslationException(
                            "Google free endpoint returned HTTP 429 (rate-limited for this IP/proxy). "
                            + "Switch Provider to baidu/tencent/openai, or set Google/Endpoint to a working mirror.");
                    }

                    throw new TranslationException(
                        "Google HTTP " + (int)response.StatusCode + ": " + Truncate(payload, 200));
                }

                JArray root;
                try
                {
                    root = JArray.Parse(payload);
                }
                catch (Exception ex)
                {
                    throw new TranslationException("Google returned invalid JSON: " + Truncate(payload, 200), ex);
                }

                var segments = root.Count > 0 ? root[0] as JArray : null;
                if (segments == null)
                {
                    throw new TranslationException("Google response has no translation segments");
                }

                var builder = new StringBuilder();
                foreach (var segment in segments)
                {
                    var piece = segment is JArray && segment[0] != null ? segment[0].ToString() : null;
                    if (!string.IsNullOrEmpty(piece))
                    {
                        builder.Append(piece);
                    }
                }

                var result = builder.ToString().Trim();
                if (result.Length == 0)
                {
                    throw new TranslationException("Google returned an empty translation");
                }

                return result;
            }
        }

        private static string MapLanguage(string language)
        {
            switch ((language ?? "en").Trim().ToLowerInvariant())
            {
                case "zh":
                case "zh-cn":
                case "zh-hans":
                    return "zh-CN";
                case "zh-tw":
                case "zh-hk":
                case "zh-hant":
                    return "zh-TW";
                default:
                    return language;
            }
        }
    }
}
