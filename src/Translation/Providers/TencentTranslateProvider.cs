using System;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BepInEx.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SimpleTranslation
{
    internal sealed class TencentTranslateProvider : HttpProviderBase
    {
        private const string DefaultEndpoint = "https://tmt.tencentcloudapi.com";
        private const string Service = "tmt";
        private const string ApiVersion = "2018-03-21";

        public TencentTranslateProvider(PluginConfig config, ManualLogSource log)
            : base(config, log)
        {
        }

        public override string Name
        {
            get { return "tencent"; }
        }

        // Tencent caps Text at 2000 characters per request.
        public override int ChunkChars
        {
            get { return 1500; }
        }

        public override async Task<string> TranslateAsync(
            string text,
            string sourceLanguage,
            string targetLanguage,
            CancellationToken cancellationToken)
        {
            var secretId = RequireKey(Config.TencentSecretId.Value, "Tencent SecretId");
            var secretKey = RequireKey(Config.TencentSecretKey.Value, "Tencent SecretKey");

            var endpoint = string.IsNullOrWhiteSpace(Config.TencentEndpoint.Value)
                ? DefaultEndpoint
                : Config.TencentEndpoint.Value.Trim();

            var uri = new Uri(endpoint);
            var host = uri.Host;

            var requestBody = new JObject
            {
                ["SourceText"] = text,
                ["Source"] = MapLanguage(string.IsNullOrWhiteSpace(sourceLanguage) ? "auto" : sourceLanguage),
                ["Target"] = MapLanguage(targetLanguage),
                ["ProjectId"] = Config.TencentProjectId.Value,
            }.ToString(Formatting.None);

            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var date = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd");

            var canonicalHeaders =
                "content-type:application/json; charset=utf-8\n" +
                "host:" + host + "\n";
            const string signedHeaders = "content-type;host";

            var canonicalRequest =
                "POST\n" +
                "/\n" +
                "\n" +
                canonicalHeaders +
                "\n" +
                signedHeaders +
                "\n" +
                Sha256Hex(requestBody);

            var credentialScope = date + "/" + Service + "/tc3_request";
            var stringToSign =
                "TC3-HMAC-SHA256\n" +
                timestamp + "\n" +
                credentialScope + "\n" +
                Sha256Hex(canonicalRequest);

            var kDate = HmacSha256(Encoding.UTF8.GetBytes("TC3" + secretKey), date);
            var kService = HmacSha256(kDate, Service);
            var kSigning = HmacSha256(kService, "tc3_request");
            var signature = ToHex(HmacSha256(kSigning, stringToSign));

            var authorization =
                "TC3-HMAC-SHA256 Credential=" + secretId + "/" + credentialScope +
                ", SignedHeaders=" + signedHeaders +
                ", Signature=" + signature;

            using (var request = new HttpRequestMessage(HttpMethod.Post, endpoint))
            {
                request.Headers.TryAddWithoutValidation("Authorization", authorization);
                request.Headers.TryAddWithoutValidation("X-TC-Action", "TextTranslate");
                request.Headers.TryAddWithoutValidation("X-TC-Version", ApiVersion);
                request.Headers.TryAddWithoutValidation("X-TC-Timestamp", timestamp.ToString());
                request.Headers.TryAddWithoutValidation("X-TC-Region", Config.TencentRegion.Value);
                request.Content = new StringContent(requestBody, Encoding.UTF8, "application/json");

                using (var response = await Http
                           .SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken)
                           .ConfigureAwait(false))
                {
                    var payload = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new TranslationException(
                            "Tencent HTTP " + (int)response.StatusCode + ": " + Truncate(payload, 300));
                    }

                    JObject root;
                    try
                    {
                        root = JObject.Parse(payload);
                    }
                    catch (Exception ex)
                    {
                        throw new TranslationException("Tencent returned invalid JSON: " + Truncate(payload, 300), ex);
                    }

                    var body = root["Response"] as JObject;
                    var error = body?["Error"];
                    if (error != null)
                    {
                        throw new TranslationException(
                            "Tencent error " + (error["Code"]?.ToString() ?? "?") +
                            ": " + (error["Message"]?.ToString() ?? "unknown"));
                    }

                    var result = body?["TargetText"]?.ToString();
                    if (string.IsNullOrWhiteSpace(result))
                    {
                        throw new TranslationException("Tencent returned an empty TargetText");
                    }

                    return result.Trim();
                }
            }
        }

        private static string Sha256Hex(string value)
        {
            using (var sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(Encoding.UTF8.GetBytes(value)));
            }
        }

        private static byte[] HmacSha256(byte[] key, string value)
        {
            using (var hmac = new HMACSHA256(key))
            {
                return hmac.ComputeHash(Encoding.UTF8.GetBytes(value));
            }
        }

        private static string ToHex(byte[] bytes)
        {
            var builder = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes)
            {
                builder.Append(b.ToString("x2"));
            }

            return builder.ToString();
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
                    return "zh-TW";
                case "en":
                case "en-us":
                case "en-gb":
                    return "en";
                case "ja":
                    return "jp";
                case "ko":
                    return "kr";
                case "fr":
                    return "fr";
                case "es":
                    return "es";
                case "it":
                    return "it";
                case "de":
                    return "de";
                case "tr":
                    return "tr";
                case "ru":
                    return "ru";
                case "pt":
                    return "pt";
                case "vi":
                    return "vi";
                case "id":
                    return "id";
                case "th":
                    return "th";
                case "ar":
                    return "ar";
                case "hi":
                    return "hi";
                default:
                    return language;
            }
        }
    }
}
