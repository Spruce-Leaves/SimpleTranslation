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
    /// <summary>
    /// Index-Translate free public API (Index LLM Team / bilibili). It is
    /// OpenAI compatible, needs no key and no login:
    /// <c>https://index-translate.bilibili.com/v1/chat/completions</c> with
    /// model <c>Index-Translate-35B-A3B</c>.
    ///
    /// The service sits behind a WAF that wants the official client's
    /// User-Agent, and the model can emit a thinking block unless it is
    /// disabled, so both are handled here.
    /// </summary>
    internal sealed class IndexTranslateProvider : HttpProviderBase
    {
        private const string DefaultEndpoint =
            "https://index-translate.bilibili.com/v1/chat/completions";

        private const string DefaultModel = "Index-Translate-35B-A3B";
        private const string DefaultUserAgent = "Index-Translate-Client/1.0";

        private static readonly Regex PrefixPattern = new Regex(
            @"^\s*(译文|翻译|translation|translated text)\s*[:：]\s*",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public IndexTranslateProvider(PluginConfig config, ManualLogSource log)
            : base(config, log)
        {
        }

        public override string Name
        {
            get { return "indextranslate"; }
        }

        // Keep each chunk well below the model's 1024-token response cap so a
        // long server description cannot be silently truncated.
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
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            var endpoint = Config.IndexTranslateEndpoint.Value;
            if (string.IsNullOrWhiteSpace(endpoint))
            {
                endpoint = DefaultEndpoint;
            }

            endpoint = endpoint.Trim();

            var model = Config.IndexTranslateModel.Value;
            if (string.IsNullOrWhiteSpace(model))
            {
                model = DefaultModel;
            }

            var userAgent = Config.IndexTranslateUserAgent.Value;
            if (string.IsNullOrWhiteSpace(userAgent))
            {
                userAgent = DefaultUserAgent;
            }

            var target = TargetName(targetLanguage);
            var prompt = "请把下面的文本翻译为" + target
                + "。只输出译文，不要解释，不要加引号，保留原文的换行和标点。\n\n" + text;

            var body = new JObject
            {
                ["model"] = model.Trim(),
                ["temperature"] = 0.0,
                ["max_tokens"] = 1024,
                ["stream"] = false,
                ["enable_thinking"] = false,
                ["messages"] = new JArray
                {
                    new JObject
                    {
                        ["role"] = "user",
                        ["content"] = prompt,
                    },
                },
            };

            using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint))
            {
                request.Headers.TryAddWithoutValidation("User-Agent", userAgent.Trim());
                request.Headers.TryAddWithoutValidation("Accept", "application/json");
                request.Content = new StringContent(
                    body.ToString(Formatting.None),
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
                            "IndexTranslate HTTP " + (int)response.StatusCode + ": " + Truncate(payload, 300));
                    }

                    JObject root;
                    try
                    {
                        root = JObject.Parse(payload);
                    }
                    catch (Exception ex)
                    {
                        throw new TranslationException(
                            "IndexTranslate returned invalid JSON: " + Truncate(payload, 300), ex);
                    }

                    var content = ReadContent(root);
                    if (string.IsNullOrWhiteSpace(content))
                    {
                        var reasoning = root["choices"]?[0]?["message"]?["reasoning_content"]?.ToString();
                        if (!string.IsNullOrWhiteSpace(reasoning))
                        {
                            throw new TranslationException(
                                "IndexTranslate returned only reasoning content (the server ignored "
                                + "enable_thinking=false); retry or use another backend.");
                        }

                        throw new TranslationException(
                            "IndexTranslate response has no choices[0].message.content: "
                            + Truncate(payload, 300));
                    }

                    return Cleanup(content);
                }
            }
        }

        /// <summary>Chinese language name for the instruction prompt.</summary>
        private static string TargetName(string code)
        {
            switch ((code ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "zh-cn":
                case "zh":
                    return "简体中文";
                case "zh-tw":
                case "zh-hant":
                case "zh-hk":
                    return "繁体中文";
                case "en":
                case "en-us":
                case "en-gb":
                    return "英语";
                case "ja":
                    return "日语";
                case "ko":
                    return "韩语";
                case "ru":
                    return "俄语";
                case "fr":
                    return "法语";
                case "de":
                    return "德语";
                case "es":
                    return "西班牙语";
                case "pt":
                    return "葡萄牙语";
                case "it":
                    return "意大利语";
                default:
                    return TargetLanguage.DisplayName(code);
            }
        }

        /// <summary>
        /// Chat-completions answer. Some deployments wrap the text in a
        /// responses-style object instead, so fall back to that shape.
        /// </summary>
        private static string ReadContent(JObject root)
        {
            var content = root["choices"]?[0]?["message"]?["content"];
            if (content != null && content.Type != JTokenType.Null)
            {
                return content.ToString();
            }

            var output = root["output_text"] ?? root["output"]?[0]?["content"]?[0]?["text"];
            return output != null ? output.ToString() : null;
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
