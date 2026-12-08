using System.Threading;
using System.Threading.Tasks;

namespace SimpleTranslation
{
    internal interface ITranslationProvider : System.IDisposable
    {
        string Name { get; }

        Task<string> TranslateAsync(
            string text,
            string sourceLanguage,
            string targetLanguage,
            CancellationToken cancellationToken);
    }
}
