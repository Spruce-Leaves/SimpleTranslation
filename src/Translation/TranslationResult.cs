using System;

namespace SimpleTranslation
{
    internal readonly struct TranslationResult
    {
        public readonly string Original;
        public readonly string Translation;
        public readonly bool IsReverse;
        public readonly string Error;

        public TranslationResult(
            string original,
            string translation,
            bool isReverse = false,
            string error = null)
        {
            Original = original ?? string.Empty;
            Translation = translation ?? string.Empty;
            IsReverse = isReverse;
            Error = error;
        }

        public bool IsFailure
        {
            get { return !string.IsNullOrEmpty(Error); }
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
