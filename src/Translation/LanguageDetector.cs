using System;
using System.Collections.Generic;
using System.Text;

namespace SimpleTranslation
{
    /// <summary>
    /// Offline, dependency-free language detection used by the language
    /// exclusion blacklist. It classifies by Unicode script first (CJK, Hangul,
    /// Cyrillic, Arabic, Thai, ...) and falls back to a small stop-word /
    /// distinctive-character heuristic for Latin-script languages. No network
    /// request or model file is needed.
    ///
    /// Detection is deliberately conservative: when a text has no distinctive
    /// characters and no known stop words it is treated as English, which is
    /// the common case for short chat messages ("gg", "ok", "nice shot").
    /// </summary>
    internal static class LanguageDetector
    {
        private const int CacheLimit = 512;

        private static readonly Dictionary<string, string> Cache =
            new Dictionary<string, string>(StringComparer.Ordinal);

        private static readonly Dictionary<string, HashSet<string>> StopWords =
            BuildStopWords();

        /// <summary>Normalized ISO-639-1 code (lower case), or null when undecidable.</summary>
        public static string Detect(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            if (Cache.TryGetValue(text, out var cached))
            {
                return cached;
            }

            var result = DetectCore(text);

            if (SimpleTranslationPlugin.Settings != null)
            {
                var preview = text.Length > 80 ? text.Substring(0, 80) : text;
                SimpleTranslationPlugin.DebugLog(
                    "language detect: " + (result ?? "?") + " <- '"
                    + preview.Replace('\n', ' ').Replace('\r', ' ') + "'");
            }

            if (Cache.Count >= CacheLimit)
            {
                Cache.Clear();
            }

            Cache[text] = result;
            return result;
        }

        private static string DetectCore(string text)
        {
            int han = 0, kana = 0, hangul = 0, cyrillic = 0, greek = 0, arabic = 0,
                hebrew = 0, thai = 0, devanagari = 0, latin = 0;
            int ukrainian = 0;

            var variants = new Dictionary<string, int>(StringComparer.Ordinal);
            var words = new List<string>();

            var word = new StringBuilder(16);
            foreach (var ch in text)
            {
                if (ch < 128)
                {
                    if (IsAsciiLetter(ch))
                    {
                        latin++;
                        word.Append(char.ToLowerInvariant(ch));
                    }
                    else
                    {
                        FlushWord(word, words);
                    }

                    continue;
                }

                FlushWord(word, words);

                if (IsHan(ch))
                {
                    han++;
                }
                else if (IsKana(ch))
                {
                    kana++;
                }
                else if (IsHangul(ch))
                {
                    hangul++;
                }
                else if (ch >= '\u0400' && ch <= '\u04FF')
                {
                    cyrillic++;
                    if (ch == '\u0456' || ch == '\u0457' || ch == '\u0454' || ch == '\u0491')
                    {
                        ukrainian++;
                    }
                }
                else if (ch >= '\u0370' && ch <= '\u03FF')
                {
                    greek++;
                }
                else if (ch >= '\u0600' && ch <= '\u06FF' || ch >= '\u0750' && ch <= '\u077F')
                {
                    arabic++;
                }
                else if (ch >= '\u0590' && ch <= '\u05FF')
                {
                    hebrew++;
                }
                else if (ch >= '\u0E00' && ch <= '\u0E7F')
                {
                    thai++;
                }
                else if (ch >= '\u0900' && ch <= '\u097F')
                {
                    devanagari++;
                }
                else if (ch >= '\u00C0' && ch <= '\u024F')
                {
                    latin++;
                    AddLatinVariant(ch, variants);
                }
            }

            FlushWord(word, words);

            var letters = han + kana + hangul + cyrillic + greek + arabic
                          + hebrew + thai + devanagari + latin;
            if (letters < 2)
            {
                return null;
            }

            var cjk = han + kana + hangul;
            if (cjk > 0 && cjk >= letters * 0.3)
            {
                if (kana > 0)
                {
                    return "ja";
                }

                if (hangul > 0)
                {
                    return "ko";
                }

                return "zh";
            }

            if (hangul >= letters * 0.3)
            {
                return "ko";
            }

            if (cyrillic >= letters * 0.3)
            {
                return ukrainian > 0 ? "uk" : "ru";
            }

            if (greek >= letters * 0.3)
            {
                return "el";
            }

            if (arabic >= letters * 0.3)
            {
                return "ar";
            }

            if (hebrew >= letters * 0.3)
            {
                return "he";
            }

            if (thai >= letters * 0.3)
            {
                return "th";
            }

            if (devanagari >= letters * 0.3)
            {
                return "hi";
            }

            return DetectLatin(words, variants);
        }

        private static string DetectLatin(
            List<string> words, Dictionary<string, int> variants)
        {
            if (words.Count == 0)
            {
                return null;
            }

            var scores = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < words.Count; i++)
            {
                var word = words[i];
                foreach (var pair in StopWords)
                {
                    if (pair.Value.Contains(word))
                    {
                        scores[pair.Key] = Get(scores, pair.Key) + 1;
                    }
                }
            }

            // Distinctive characters are a strong hint for languages whose stop
            // words are short (tr/pl/cs/vi/...).
            foreach (var pair in variants)
            {
                scores[pair.Key] = Get(scores, pair.Key) + pair.Value * 2;
            }

            var best = (string)null;
            var bestScore = 0;
            foreach (var pair in scores)
            {
                if (pair.Value > bestScore)
                {
                    best = pair.Key;
                    bestScore = pair.Value;
                }
            }

            // A single hit is enough: chat lines are short, and for an exclusion
            // blacklist a missed detection (translating a language the player
            // opted out of) is worse than a rare false positive.
            if (best != null)
            {
                return best;
            }

            return "en";
        }

        private static void AddLatinVariant(char ch, Dictionary<string, int> variants)
        {
            switch (ch)
            {
                // Vietnamese: ơ ư đ + the precomposed tone-mark block.
                case '\u01A1':
                case '\u01B0':
                case '\u0111':
                    Add(variants, "vi");
                    return;
            }

            if (ch >= '\u1EA0' && ch <= '\u1EF9')
            {
                Add(variants, "vi");
                return;
            }

            switch (ch)
            {
                case '\u0131': // ı
                case '\u015F': // ş
                case '\u011F': // ğ
                    Add(variants, "tr");
                    return;

                case '\u0105': // ą
                case '\u0119': // ę
                case '\u0142': // ł
                case '\u0144': // ń
                case '\u015B': // ś
                case '\u017A': // ź
                case '\u017C': // ż
                case '\u0107': // ć
                    Add(variants, "pl");
                    return;

                case '\u011B': // ě
                case '\u0161': // š
                case '\u010D': // č
                case '\u0159': // ř
                case '\u017E': // ž
                case '\u016F': // ů
                    Add(variants, "cs");
                    return;

                case '\u0151': // ő
                case '\u0171': // ű
                    Add(variants, "hu");
                    return;

                case '\u0219': // ș
                case '\u021B': // ț
                case '\u0103': // ă
                case '\u00EE': // î
                    Add(variants, "ro");
                    return;

                case '\u00DF': // ß
                    Add(variants, "de");
                    return;

                case '\u00F1': // ñ
                case '\u00BF': // ¿
                case '\u00A1': // ¡
                    Add(variants, "es");
                    return;

                case '\u00E3': // ã
                case '\u00F5': // õ
                    Add(variants, "pt");
                    return;

                case '\u00E5': // å
                case '\u00E6': // æ
                case '\u00F8': // ø
                    Add(variants, "sv");
                    return;

                case '\u0153': // œ
                case '\u00FF': // ÿ
                case '\u00E7': // ç
                    Add(variants, "fr");
                    return;

                default:
                    // é/è/à/ü/ö/ä/... overlap between several languages; the
                    // stop words decide those cases.
                    return;
            }
        }

        private static int Get(Dictionary<string, int> scores, string key)
        {
            return scores.TryGetValue(key, out var value) ? value : 0;
        }

        private static void Add(Dictionary<string, int> counts, string key)
        {
            counts[key] = Get(counts, key) + 1;
        }

        private static void FlushWord(StringBuilder word, List<string> words)
        {
            if (word.Length == 0)
            {
                return;
            }

            if (word.Length <= 24)
            {
                words.Add(word.ToString());
            }

            word.Length = 0;
        }

        private static bool IsAsciiLetter(char ch)
        {
            return ch >= 'a' && ch <= 'z' || ch >= 'A' && ch <= 'Z';
        }

        private static bool IsHan(char ch)
        {
            return ch >= '\u4E00' && ch <= '\u9FFF'
                   || ch >= '\u3400' && ch <= '\u4DBF'
                   || ch >= '\uF900' && ch <= '\uFAFF';
        }

        private static bool IsKana(char ch)
        {
            return ch >= '\u3040' && ch <= '\u309F'
                   || ch >= '\u30A0' && ch <= '\u30FF';
        }

        private static bool IsHangul(char ch)
        {
            return ch >= '\uAC00' && ch <= '\uD7AF'
                   || ch >= '\u1100' && ch <= '\u11FF'
                   || ch >= '\u3130' && ch <= '\u318F';
        }

        private static Dictionary<string, HashSet<string>> BuildStopWords()
        {
            var map = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            Add(map, "en",
                "the and you your is are to of in it that this for with have not but was what all just can get my me we they he she i how do does did from at on be been will would there their them then than hello hi hey thanks thank yes no ok good everyone server play welcome nice shot lol");
            Add(map, "fr",
                "le la les et est un une des du que qui dans pour pas sur avec vous nous je tu il elle ce cette mais ou quand comme plus tres donc mon ton son bonjour salut merci oui non bien tout monde jouer serveur bienvenue");
            Add(map, "de",
                "der die das und ist nicht ein eine ich du er sie es wir ihr mit auf fur von zu den dem des sich auch aber wie was wenn dann noch nur sehr hallo danke bitte ja nein gut spiel server willkommen");
            Add(map, "es",
                "el la los las y es un una que en de por para con no se su al del lo como mas pero muy este esta esto cuando hay yo tu hola gracias si bien todo mundo jugar servidor bienvenido");
            Add(map, "pt",
                "o a os as e um uma que em de para com nao se do da no na por mais mas como muito este esta isso quando eu voce ele ela ola obrigado sim bem tudo mundo jogar servidor bemvindo");
            Add(map, "it",
                "il la i le e un una che in di per con non si del della al lo come piu ma molto questo questa quando io tu lui lei noi voi ciao grazie si no bene tutto mondo server giocare benvenuto");
            Add(map, "vi",
                "va la cua co khong duoc trong cho mot nhung cac voi nay do nguoi toi ban anh chi em chung minh rat the chao cam on tot moi choi may chu");
            Add(map, "id",
                "yang dan di ke dari untuk dengan ini itu tidak ada saya kamu kami akan bisa sudah juga karena kalau apa bagaimana halo terima kasih ya baik semua server main selamat");
            Add(map, "tr",
                "ve bir bu icin ile de da cok ben sen o biz siz ne var yok ama gibi daha en mi mu nasil neden merhaba tesekkur evet hayir iyi herkes sunucu oyna");
            Add(map, "nl",
                "de het een en van is dat die niet in op te met voor aan er maar om ook dan nog wel zijn was hoe hallo bedankt ja nee goed iedereen server spelen welkom allemaal");
            Add(map, "sv",
                "och att det som en ett pa ar av for med till den har inte om men jag du han hon vi ni de kan ska hej tack ja nej bra alla server spela valkommen");
            Add(map, "da",
                "og at det som en et pa er af for med til den har ikke om men jeg du han hun vi i de kan skal hej tak ja nej god alle server spille velkommen");
            Add(map, "no",
                "og at det som en et pa er av for med til den har ikke om men jeg du han hun vi de kan skal hei takk ja nei bra alle server spille velkommen");
            Add(map, "fi",
                "ja on ei se etta oli han ne mutta niin kun jos myos vain tai joka mina sina me te he moi kiitos hyva kaikki serveri pelata tervetuloa");
            Add(map, "pl",
                "i w na z do sie nie jest ze to jak ale po dla od tym byc oraz lub czy tak ma tylko czesc dziekuje dobrze wszyscy serwer grac witaj");
            Add(map, "cs",
                "a v na se je ze to jako ale po pro od byt jsou jsem neni jak tak velmi tento tato kdyz ahoj diky ano ne dobre vsichni server hrat vitej");
            Add(map, "hu",
                "a az es hogy nem is egy van volt de meg csak mar ki be mit hol mikor miert nagyon szia koszonom igen jo mindenki szerver jatsz");
            Add(map, "ro",
                "si in de la cu pe un o este sunt nu se care pentru din sa mai ca ce cum foarte salut multumesc da bine toti tuturor server joaca");
            return map;
        }

        private static void Add(
            Dictionary<string, HashSet<string>> map, string language, string words)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var word in words.Split(' '))
            {
                if (word.Length > 0)
                {
                    set.Add(word);
                }
            }

            map[language] = set;
        }
    }

    /// <summary>
    /// Applies the configured language exclusion blacklist to a piece of text.
    /// </summary>
    internal static class LanguageFilter
    {
        public static bool IsExcluded(string text)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    return false;
                }

                var settings = SimpleTranslationPlugin.Settings;
                if (settings == null)
                {
                    return false;
                }

                var excluded = settings.ResolveExcludedLanguages();
                if (excluded.Count == 0)
                {
                    return false;
                }

                var language = LanguageDetector.Detect(text);
                return !string.IsNullOrEmpty(language) && excluded.Contains(language);
            }
            catch
            {
                return false;
            }
        }
    }
}
