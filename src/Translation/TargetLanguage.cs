using System;
using UnityEngine;

namespace SimpleTranslation
{
    internal static class TargetLanguage
    {
        public static string Resolve(PluginConfig config)
        {
            var value = (config.TargetLanguage.Value ?? string.Empty).Trim();
            if (value.Length > 0 && !value.Equals("auto", StringComparison.OrdinalIgnoreCase))
            {
                return value;
            }

            return FromSystemLanguage(Application.systemLanguage);
        }

        public static string DisplayName(string bcp47)
        {
            switch ((bcp47 ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "zh-cn":
                case "zh":
                    return "Simplified Chinese";
                case "zh-tw":
                case "zh-hant":
                case "zh-hk":
                    return "Traditional Chinese";
                case "en":
                case "en-us":
                case "en-gb":
                    return "English";
                case "ja":
                    return "Japanese";
                case "ko":
                    return "Korean";
                case "ru":
                    return "Russian";
                case "fr":
                    return "French";
                case "de":
                    return "German";
                case "es":
                    return "Spanish";
                case "pt":
                    return "Portuguese";
                case "it":
                    return "Italian";
                default:
                    return bcp47;
            }
        }

        private static string FromSystemLanguage(SystemLanguage language)
        {
            switch (language)
            {
                case SystemLanguage.ChineseSimplified:
                case SystemLanguage.Chinese:
                    return "zh-CN";
                case SystemLanguage.ChineseTraditional:
                    return "zh-TW";
                case SystemLanguage.English:
                    return "en";
                case SystemLanguage.Japanese:
                    return "ja";
                case SystemLanguage.Korean:
                    return "ko";
                case SystemLanguage.Russian:
                    return "ru";
                case SystemLanguage.French:
                    return "fr";
                case SystemLanguage.German:
                    return "de";
                case SystemLanguage.Spanish:
                    return "es";
                case SystemLanguage.Portuguese:
                    return "pt";
                case SystemLanguage.Italian:
                    return "it";
                case SystemLanguage.Turkish:
                    return "tr";
                case SystemLanguage.Polish:
                    return "pl";
                case SystemLanguage.Ukrainian:
                    return "uk";
                case SystemLanguage.Thai:
                    return "th";
                case SystemLanguage.Vietnamese:
                    return "vi";
                case SystemLanguage.Indonesian:
                    return "id";
                case SystemLanguage.Arabic:
                    return "ar";
                case SystemLanguage.Hindi:
                    return "hi";
                case SystemLanguage.Dutch:
                    return "nl";
                case SystemLanguage.Swedish:
                    return "sv";
                case SystemLanguage.Danish:
                    return "da";
                case SystemLanguage.Norwegian:
                    return "no";
                case SystemLanguage.Finnish:
                    return "fi";
                case SystemLanguage.Czech:
                    return "cs";
                case SystemLanguage.Greek:
                    return "el";
                case SystemLanguage.Hungarian:
                    return "hu";
                case SystemLanguage.Romanian:
                    return "ro";
                case SystemLanguage.Bulgarian:
                    return "bg";
                case SystemLanguage.Hebrew:
                    return "he";
                default:
                    return "en";
            }
        }
    }
}
