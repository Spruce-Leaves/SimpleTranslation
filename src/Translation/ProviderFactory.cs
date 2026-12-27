using System;
using BepInEx.Logging;

namespace SimpleTranslation
{
    internal static class ProviderFactory
    {
        public static ITranslationProvider Create(PluginConfig config, ManualLogSource log)
        {
            if (config == null)
            {
                return new NullProvider("config missing");
            }

            try
            {
                switch (config.ResolveProviderId())
                {
                    case "google":
                        return new GoogleTranslateProvider(config, log);
                    case "deepl":
                        return new DeepLTranslateProvider(config, log);
                    case "baidu":
                        return new BaiduTranslateProvider(config, log);
                    case "tencent":
                        return new TencentTranslateProvider(config, log);
                    case "mymemory":
                        return new MyMemoryTranslateProvider(config, log);
                    case "indextranslate":
                        return new IndexTranslateProvider(config, log);
                    case "custom":
                        return new CustomHttpTranslateProvider(config, log);
                    case "openai":
                    default:
                        return new OpenAiTranslateProvider(config, log);
                }
            }
            catch (Exception ex)
            {
                log?.LogError("SimpleTranslation: create provider failed: " + ex);
                return new NullProvider("init failed");
            }
        }
    }

    internal sealed class NullProvider : ITranslationProvider
    {
        private readonly string _reason;

        public NullProvider(string reason)
        {
            _reason = reason ?? "unavailable";
        }

        public string Name
        {
            get { return "none (" + _reason + ")"; }
        }

        public int ChunkChars
        {
            get { return 0; }
        }

        public System.Threading.Tasks.Task<string> TranslateAsync(
            string text,
            string sourceLanguage,
            string targetLanguage,
            System.Threading.CancellationToken cancellationToken)
        {
            throw new TranslationException("translation provider is not configured: " + _reason);
        }

        public void Dispose()
        {
        }
    }
}
