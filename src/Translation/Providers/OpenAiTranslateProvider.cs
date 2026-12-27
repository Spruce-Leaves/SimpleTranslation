using System;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BepInEx.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SimpleTranslation
{
    internal sealed class OpenAiTranslateProvider : HttpProviderBase
    {
        private static readonly Regex PrefixPattern = new Regex(
            @"^\s*(译文|翻译|translation|translated text)\s*[:：]\s*",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public OpenAiTranslateProvider(PluginConfig config, ManualLogSource log)
            : base(config, log)
        {
        }

        public override string Name
        {
            get { return "openai"; }
        }

        // Long texts are translated in parallel chunks: this keeps per-request
        // latency down and lets a 12s timeout cover normal server descriptions.
        public override int ChunkChars
        {
            get { return 800; }
        }

        public override async Task<string> TranslateAsync(
            string text,
            string sourceLanguage,
            string targetLanguage,
            CancellationToken cancellationToken)
        {
            var apiKey = RequireKey(Config.OpenAiApiKey.Value, "OpenAI ApiKey");
            var baseUrl = (Config.OpenAiBaseUrl.Value ?? string.Empty).Trim().TrimEnd('/');
            if (baseUrl.Length == 0)
            {
                throw new TranslationException("OpenAI BaseUrl is empty.");
            }

            var url = baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
                ? baseUrl
                : baseUrl + "/chat/completions";

            var model = string.IsNullOrWhiteSpace(Config.OpenAiModel.Value)
                ? "gpt-4o-mini"
                : Config.OpenAiModel.Value.Trim();

            var prompt = (Config.OpenAiSystemPrompt.Value ?? string.Empty)
                .Replace("{target}", TargetLanguage.DisplayName(targetLanguage));

            var requestBody = new JObject
            {
                ["model"] = model,
                ["temperature"] = 0.0,
                ["messages"] = new JArray
                {
                    new JObject
                    {
                        ["role"] = "system",
                        ["content"] = prompt,
                    },
                    new JObject
                    {
                        ["role"] = "user",
                        ["content"] = text,
                    },
                },
            };

            using (var request = new HttpRequestMessage(HttpMethod.Post, url))
            {
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);
                request.Content = new StringContent(
                    requestBody.ToString(Formatting.None),
                    Encoding.UTF8,
                    "application/json");

                using (var response = await Http
                           .SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken)
                           .ConfigureAwait(false))
                {
                    var payload = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new TranslationException(
                            "OpenAI HTTP " + (int)response.StatusCode + ": " + Truncate(payload, 300));
                    }

                    JObject root;
                    try
                    {
                        root = JObject.Parse(payload);
                    }
                    catch (Exception ex)
                    {
                        throw new TranslationException("OpenAI returned invalid JSON: " + Truncate(payload, 300), ex);
                    }

                    var content = root["choices"]?[0]?["message"]?["content"]?.ToString();
                    if (string.IsNullOrWhiteSpace(content))
                    {
                        throw new TranslationException("OpenAI response has no choices[0].message.content");
                    }

                    return Cleanup(content);
                }
            }
        }

        private static string Cleanup(string value)
        {
            var text = value.Trim();

            if (text.StartsWith("```", StringComparison.Ordinal) &&
                text.EndsWith("```", StringComparison.Ordinal) &&
                text.Length >= 6)
            {
                text = text.Substring(3, text.Length - 6).Trim();
            }

            text = PrefixPattern.Replace(text, string.Empty).Trim();

            if (text.Length >= 2 &&
                ((text[0] == '"' && text[text.Length - 1] == '"') ||
                 (text[0] == '\u201C' && text[text.Length - 1] == '\u201D')))
            {
                text = text.Substring(1, text.Length - 2).Trim();
            }

            return text;
        }
    }
}
