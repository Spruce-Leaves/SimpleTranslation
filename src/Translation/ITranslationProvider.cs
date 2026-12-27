using System.Threading;
using System.Threading.Tasks;

namespace SimpleTranslation
{
    internal interface ITranslationProvider : System.IDisposable
    {
        string Name { get; }

        /// <summary>0 = do not split long texts; otherwise preferred chunk size in characters.</summary>
        int ChunkChars { get; }

        Task<string> TranslateAsync(
            string text,
            string sourceLanguage,
            string targetLanguage,
            CancellationToken cancellationToken);
    }
}
