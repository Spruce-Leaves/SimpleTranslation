using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BepInEx.Logging;
using Newtonsoft.Json.Linq;

namespace SimpleTranslation
{
    internal sealed class DeepLTranslateProvider : HttpProviderBase
    {
        public DeepLTranslateProvider(PluginConfig config, ManualLogSource log)
            : base(config, log)
        {
        }

        public override string Name
        {
            get { return "deepl"; }
        }

        public override async Task<string> TranslateAsync(
            string text,
            string sourceLanguage,
            string targetLanguage,
            CancellationToken cancellationToken)
        {
            var apiKey = RequireKey(Config.DeepLApiKey.Value, "DeepL ApiKey");

            var endpoint = Config.DeepLEndpoint.Value;
            if (string.IsNullOrWhiteSpace(endpoint))
            {
                endpoint = Config.DeepLFreeApi.Value
                    ? "https://api-free.deepl.com/v2/translate"
                    : "https://api.deepl.com/v2/translate";
            }

            var fields = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("text", text),
                new KeyValuePair<string, string>("target_lang", MapLanguage(targetLanguage)),
            };

            if (!string.IsNullOrWhiteSpace(sourceLanguage) &&
                !sourceLanguage.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                fields.Add(new KeyValuePair<string, string>("source_lang", MapLanguage(sourceLanguage)));
            }

            using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint.Trim()))
            {
                request.Headers.TryAddWithoutValidation("Authorization", "DeepL-Auth-Key " + apiKey);
                request.Content = new FormUrlEncodedContent(fields);

                using (var response = await Http
                           .SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken)
                           .ConfigureAwait(false))
                {
                    var payload = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new TranslationException(
                            "DeepL HTTP " + (int)response.StatusCode + ": " + Truncate(payload, 200));
                    }

                    JObject root;
                    try
                    {
                        root = JObject.Parse(payload);
                    }
                    catch (Exception ex)
                    {
                        throw new TranslationException("DeepL returned invalid JSON: " + Truncate(payload, 200), ex);
                    }

                    var translations = root["translations"] as JArray;
                    var result = translations != null && translations.Count > 0
                        ? translations[0]?["text"]?.ToString()
                        : null;

                    if (string.IsNullOrWhiteSpace(result))
                    {
                        throw new TranslationException("DeepL returned an empty translation");
                    }

                    return result.Trim();
                }
            }
        }

        private static string MapLanguage(string language)
        {
            switch ((language ?? "en").Trim().ToLowerInvariant())
            {
                case "zh":
                case "zh-cn":
                case "zh-hans":
                    return "ZH-HANS";
                case "zh-tw":
                case "zh-hk":
                case "zh-hant":
                    return "ZH-HANT";
                case "en":
                case "en-us":
                case "en-gb":
                    return "EN";
                case "ja":
                    return "JA";
                case "ko":
                    return "KO";
                case "ru":
                    return "RU";
                case "fr":
                    return "FR";
                case "de":
                    return "DE";
                case "es":
                    return "ES";
                case "pt":
                case "pt-br":
                    return "PT-BR";
                case "pt-pt":
                    return "PT-PT";
                case "it":
                    return "IT";
                case "tr":
                    return "TR";
                case "pl":
                    return "PL";
                case "uk":
                    return "UK";
                case "nl":
                    return "NL";
                case "sv":
                    return "SV";
                case "da":
                    return "DA";
                case "fi":
                    return "FI";
                case "cs":
                    return "CS";
                case "el":
                    return "EL";
                case "hu":
                    return "HU";
                case "ro":
                    return "RO";
                case "bg":
                    return "BG";
                case "sk":
                    return "SK";
                case "sl":
                    return "SL";
                case "et":
                    return "ET";
                case "lv":
                    return "LV";
                case "lt":
                    return "LT";
                case "no":
                    return "NB";
                default:
                    return language.ToUpperInvariant();
            }
        }
    }
}
