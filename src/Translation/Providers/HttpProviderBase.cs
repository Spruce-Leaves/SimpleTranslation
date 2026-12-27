using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BepInEx.Logging;

namespace SimpleTranslation
{
    internal abstract class HttpProviderBase : ITranslationProvider
    {
        protected readonly HttpClient Http;

        protected readonly PluginConfig Config;
        protected readonly ManualLogSource Log;

        protected HttpProviderBase(PluginConfig config, ManualLogSource log)
        {
            Config = config;
            Log = log;
            Http = CreateClient(config);
        }

        public abstract string Name { get; }

        /// <summary>
        /// Preferred maximum characters per request. 0 means the service must
        /// not split the text (the provider handles limits itself or accepts
        /// any length).
        /// </summary>
        public virtual int ChunkChars
        {
            get { return 0; }
        }

        public abstract Task<string> TranslateAsync(
            string text,
            string sourceLanguage,
            string targetLanguage,
            CancellationToken cancellationToken);

        public virtual void Dispose()
        {
            try
            {
                Http?.Dispose();
            }
            catch
            {
                // ignored
            }
        }

        protected static string Truncate(string value, int max)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }

            return value.Length <= max ? value : value.Substring(0, max) + "...";
        }

        protected static string RequireKey(string value, string name)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new TranslationException(name + " is empty; check the BepInEx config.");
            }

            return value.Trim();
        }

        private static HttpClient CreateClient(PluginConfig config)
        {
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            };

            var proxy = (config.Proxy?.Value ?? string.Empty).Trim();
            if (proxy.Length > 0)
            {
                handler.Proxy = new WebProxy(proxy);
                handler.UseProxy = true;
            }

            var client = new HttpClient(handler)
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };

            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "SimpleTranslation/0.1");
            return client;
        }
    }
}
