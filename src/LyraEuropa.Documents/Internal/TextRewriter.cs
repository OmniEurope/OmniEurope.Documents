// SPDX-License-Identifier: EUPL-1.2
using System.Text;

namespace LyraEuropa.Documents.Internal;

/// <summary>The one loop shared by the text encoders: valid surrogate pairs pass through, every other character is rewritten.</summary>
internal static class TextRewriter
{
    /// <summary>Whether <paramref name="text"/> holds a valid surrogate pair (a high then a low surrogate) at <paramref name="index"/>.</summary>
    public static bool IsPairAt(string text, int index) =>
        index + 1 < text.Length && char.IsHighSurrogate(text[index]) && char.IsLowSurrogate(text[index + 1]);

    /// <summary>
    /// Appends <paramref name="text"/> to <paramref name="output"/>: every valid surrogate pair as is, every other
    /// character through <paramref name="appendChar"/> (given the output, the text and the index of the character).
    /// </summary>
    public static void Append(StringBuilder output, string text, Action<StringBuilder, string, int> appendChar)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (IsPairAt(text, i))
            {
                output.Append(text[i]).Append(text[++i]);
            }
            else
            {
                appendChar(output, text, i);
            }
        }
    }
}
