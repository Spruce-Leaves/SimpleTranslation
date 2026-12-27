using System;
using System.Collections.Generic;

namespace SimpleTranslation
{
    /// <summary>
    /// Splits a long text into provider-sized chunks for parallel translation.
    /// Chunks never cut an ASCII [[n]] placeholder or a surrogate pair, and the
    /// whitespace between chunks is returned separately so the translated
    /// pieces can be stitched back with the original spacing.
    /// </summary>
    internal static class TextChunker
    {
        public static List<string> Split(string text, int maxChars, out List<string> separators)
        {
            var chunks = new List<string>();
            separators = new List<string>();

            if (string.IsNullOrEmpty(text))
            {
                return chunks;
            }

            if (maxChars <= 0)
            {
                chunks.Add(text);
                separators.Add(string.Empty);
                return chunks;
            }

            var index = 0;
            while (index < text.Length)
            {
                var end = index;
                while (end < text.Length)
                {
                    var step = 1;
                    if (text[end] == '[' && end + 1 < text.Length && text[end + 1] == '[')
                    {
                        // Keep a RichTextProtector placeholder like [[0]] in
                        // one piece even if it slightly exceeds the budget.
                        var close = text.IndexOf("]]", end + 2, StringComparison.Ordinal);
                        if (close > 0)
                        {
                            step = close + 2 - end;
                        }
                    }
                    else if (char.IsHighSurrogate(text[end]) &&
                             end + 1 < text.Length &&
                             char.IsLowSurrogate(text[end + 1]))
                    {
                        step = 2;
                    }

                    if (end + step - index > maxChars)
                    {
                        break;
                    }

                    end += step;
                }

                if (end <= index)
                {
                    end = Math.Min(text.Length, index + 1);
                }

                var breakAt = end;
                if (end < text.Length)
                {
                    var half = index + Math.Max(1, (end - index) / 2);
                    var newline = -1;
                    var whitespaceOrPunctuation = -1;
                    for (var i = end - 1; i >= half; i--)
                    {
                        var c = text[i];
                        if (c == '\n')
                        {
                            newline = i + 1;
                            break;
                        }

                        if (whitespaceOrPunctuation < 0 &&
                            (char.IsWhiteSpace(c) || IsPunctuation(c)))
                        {
                            whitespaceOrPunctuation = i + 1;
                        }
                    }

                    if (newline >= 0)
                    {
                        breakAt = newline;
                    }
                    else if (whitespaceOrPunctuation >= 0)
                    {
                        breakAt = whitespaceOrPunctuation;
                    }
                }

                var piece = text.Substring(index, breakAt - index);
                var contentEnd = piece.Length;
                while (contentEnd > 0 && char.IsWhiteSpace(piece[contentEnd - 1]))
                {
                    contentEnd--;
                }

                if (contentEnd == 0)
                {
                    if (separators.Count > 0)
                    {
                        separators[separators.Count - 1] += piece;
                    }

                    index = breakAt;
                    continue;
                }

                chunks.Add(piece.Substring(0, contentEnd));
                separators.Add(piece.Substring(contentEnd));
                index = breakAt;
            }

            return chunks;
        }

        private static bool IsPunctuation(char c)
        {
            switch (c)
            {
                case '。':
                case '，':
                case '！':
                case '？':
                case '；':
                case '：':
                case '、':
                case '.':
                case ',':
                case '!':
                case '?':
                case ';':
                case ':':
                    return true;
                default:
                    return false;
            }
        }
    }
}
