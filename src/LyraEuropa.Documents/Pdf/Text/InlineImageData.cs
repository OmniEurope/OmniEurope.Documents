// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>Finds where the data of an inline image ends (ISO 32000-1 §8.9.7). Without a filter, its size says it. With one, or
/// in a colour space only the resources know, the first <c>EI</c> between white spaces ends it, though the data may hold these
/// bytes by chance: the place is then doubtful when the content goes on as if the image was not over, with another <c>EI</c>.</summary>
internal static class InlineImageData
{
    /// <summary>The data that starts at <paramref name="start"/>, the position after its <c>EI</c>, and whether they are doubtful.</summary>
    public static (Range Data, long Next, bool IsDoubtful) Find(byte[] content, int start, PdfDictionary image)
    {
        var length = LengthOf(image);
        if (length is { } known)
        {
            // An end of line of two characters may follow ID.
            var isTwoCharacters = start > 0 && start < content.Length && content[start - 1] == '\r' && content[start] == '\n';
            foreach (var from in isTwoCharacters ? new[] { start, start + 1 } : [start])
            {
                if (from + known <= content.Length && EndAfter(content, (int)(from + known)) is { } next)
                {
                    return (from..(int)(from + known), next, false);
                }
            }
        }

        var isDoubtful = length is not null;
        for (var end = start; end + 2 <= content.Length; end++)
        {
            if (!IsWord(content, end, "EI"u8))
            {
                continue;
            }

            if (end > start && PdfLexer.IsWhiteSpace(content[end - 1]))
            {
                return (start..(end - 1), end + 2, isDoubtful || IsStillOpen(content, end + 2));
            }

            isDoubtful = true;
        }

        return (start..Math.Max(start, content.Length - 2), content.Length, true);
    }

    /// <summary>Whether the data of an image holds an <c>EI</c> that a viewer may take for its end.</summary>
    public static bool HoldsEnd(byte[]? data) => data is not null
        && Enumerable.Range(1, Math.Max(0, data.Length - 1)).Any(i => IsWord(data, i, "EI"u8) && PdfLexer.IsWhiteSpace(data[i - 1]));

    // The bytes of the samples when nothing encodes them; null when they cannot be told.
    private static double? LengthOf(PdfDictionary image)
    {
        double Number(string name, string shortName) => PdfNumber.ValueOf(image[shortName] ?? image[name]);
        var isMask = (image["IM"] ?? image["ImageMask"]) is PdfBoolean { Value: true };
        var bits = isMask ? 1 : Number("BitsPerComponent", "BPC") * Components(image["CS"] ?? image["ColorSpace"]);
        var length = Math.Ceiling(Number("Width", "W") * bits / 8) * Number("Height", "H");
        return (image["F"] ?? image["Filter"]) is null or PdfArray { Count: 0 } && length > 0 ? length : null;
    }

    private static int Components(PdfObject? space) => space switch
    {
        PdfName { Value: "G" or "DeviceGray" } => 1,
        PdfName { Value: "RGB" or "DeviceRGB" } => 3,
        PdfName { Value: "CMYK" or "DeviceCMYK" } => 4,
        PdfArray { Count: > 1 } array when array[0] is PdfName { Value: "I" or "Indexed" } => 1,
        _ => 0,
    };

    // The position after the EI that follows the data, white spaces aside; null when something else does.
    private static int? EndAfter(byte[] content, int position)
    {
        while (position < content.Length && PdfLexer.IsWhiteSpace(content[position]))
        {
            position++;
        }

        return IsWord(content, position, "EI"u8) ? position + 2 : null;
    }

    // Another EI before any other image: the one found was in the data. Between white spaces it is one wherever it is. Glued to
    // what comes before, it may be the end of the data, but also that of a name or of a text: those of an operator that takes
    // a name or a text are not doubtful. No operator ends with these letters, and a comment may hide what follows them.
    private static bool IsStillOpen(byte[] content, int position)
    {
        var lexer = new PdfLexer(content, position);
        var isOperandGlued = false;
        while (true)
        {
            var from = lexer.Position;
            var token = lexer.Next();
            if (HoldsWord(content, from, token.Position, isGluedToo: true) || HoldsWord(content, token.Position, lexer.Position, isGluedToo: false))
            {
                return true;
            }

            if (token.Kind == PdfTokenKind.End || token.Text == "BI")
            {
                return isOperandGlued;
            }

            var isGlued = HoldsWord(content, token.Position, lexer.Position, isGluedToo: true);
            if (token.Kind != PdfTokenKind.Keyword)
            {
                isOperandGlued |= isGlued;
            }
            else if (token.Text is not ("true" or "false" or "null"))
            {
                if (isGlued || (isOperandGlued && !TakesNameOrText.Contains(token.Text)))
                {
                    return true;
                }

                isOperandGlued = false;
            }
        }
    }

    private static readonly HashSet<string> TakesNameOrText = new(StringComparer.Ordinal)
    {
        "Do", "gs", "cs", "CS", "scn", "SCN", "sh", "ri", "Tf", "BMC", "BDC", "MP", "DP", "Tj", "TJ", "'", "\"",
    };

    // Whether an EI starts in a part of the content, after a white space or, when asked, after anything.
    private static bool HoldsWord(byte[] content, long from, long to, bool isGluedToo)
    {
        for (var position = (int)from; position < Math.Min(to, content.Length); position++)
        {
            if (IsWord(content, position, "EI"u8) && (isGluedToo || PdfLexer.IsWhiteSpace(content[position - 1])))
            {
                return true;
            }
        }

        return false;
    }

    // Whether these two letters are there, followed by nothing that would make them a longer word.
    private static bool IsWord(byte[] content, int position, ReadOnlySpan<byte> word) =>
        position + 2 <= content.Length && content.AsSpan(position, 2).SequenceEqual(word)
        && (position + 2 == content.Length || PdfLexer.IsWhiteSpace(content[position + 2]) || PdfLexer.IsDelimiter(content[position + 2]));
}
