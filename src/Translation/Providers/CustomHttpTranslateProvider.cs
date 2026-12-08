using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BepInEx.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SimpleTranslation
{
    internal sealed class CustomHttpTranslateProvider : HttpProviderBase
    {
        public CustomHttpTranslateProvider(PluginConfig config, ManualLogSource log)
            : base(config, log)
        {
        }

        public override string Name
        {
            get { return "custom"; }
        }

        public override async Task<string> TranslateAsync(
            string text,
            string sourceLanguage,
            string targetLanguage,
            CancellationToken cancellationToken)
        {
            var urlTemplate = Config.CustomUrl.Value;
            if (string.IsNullOrWhiteSpace(urlTemplate))
            {
                throw new TranslationException("Custom Url is empty; check the BepInEx config.");
            }

            var source = string.IsNullOrWhiteSpace(sourceLanguage) ? "auto" : sourceLanguage;
            var target = string.IsNullOrWhiteSpace(targetLanguage) ? "en" : targetLanguage;

            var url = urlTemplate
                .Replace("{text_url}", Uri.EscapeDataString(text))
                .Replace("{source}", Uri.EscapeDataString(source))
                .Replace("{target}", Uri.EscapeDataString(target))
                .Replace("{text}", text);

            var method = (Config.CustomMethod.Value ?? "POST").Trim().ToUpperInvariant();
            var httpMethod = method == "GET" ? HttpMethod.Get : HttpMethod.Post;

            using (var request = new HttpRequestMessage(httpMethod, url))
            {
                if (httpMethod == HttpMethod.Post)
                {
                    var bodyTemplate = Config.CustomBody.Value;
                    if (string.IsNullOrWhiteSpace(bodyTemplate))
                    {
                        bodyTemplate = "{\"text\":{text_json},\"source\":\"{source}\",\"target\":\"{target}\"}";
                    }

                    var body = bodyTemplate
                        .Replace("{text_json}", JsonConvert.ToString(text))
                        .Replace("{text}", text)
                        .Replace("{source}", source)
                        .Replace("{target}", target);

                    request.Content = new StringContent(body, Encoding.UTF8, "application/json");
                }

                ApplyHeaders(request);

                using (var response = await Http
                           .SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken)
                           .ConfigureAwait(false))
                {
                    var payload = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new TranslationException(
                            "Custom HTTP " + (int)response.StatusCode + ": " + Truncate(payload, 300));
                    }

                    var path = (Config.CustomResponsePath.Value ?? string.Empty).Trim();
                    if (path.Length == 0)
                    {
                        return payload.Trim();
                    }

                    JToken token;
                    try
                    {
                        token = JToken.Parse(payload).SelectToken(path);
                    }
                    catch (Exception ex)
                    {
                        throw new TranslationException("Custom response parse failed: " + ex.Message, ex);
                    }

                    if (token == null || token.Type == JTokenType.Null)
                    {
                        throw new TranslationException("Custom ResponsePath not found: " + path);
                    }

                    return token.ToString();
                }
            }
        }

        private void ApplyHeaders(HttpRequestMessage request)
        {
            var headers = Config.CustomHeaders.Value;
            if (string.IsNullOrWhiteSpace(headers))
            {
                return;
            }

            foreach (var rawLine in headers.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                var separator = line.IndexOf(':');
                if (separator <= 0)
                {
                    continue;
                }

                var key = line.Substring(0, separator).Trim();
                var value = line.Substring(separator + 1).Trim();
                if (key.Length > 0)
                {
                    request.Headers.TryAddWithoutValidation(key, value);
                }
            }
        }
    }
}
