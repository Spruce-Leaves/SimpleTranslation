using System;

namespace SimpleTranslation
{
    internal readonly struct TranslationResult
    {
        public readonly string Original;
        public readonly string Translation;
        public readonly bool IsReverse;

        public TranslationResult(string original, string translation, bool isReverse = false)
        {
            Original = original ?? string.Empty;
            Translation = translation ?? string.Empty;
            IsReverse = isReverse;
        }
    }

    internal sealed class TranslationException : Exception
    {
        public TranslationException(string message) : base(message)
        {
        }

        public TranslationException(string message, Exception inner) : base(message, inner)
        {
        }
    }
}
