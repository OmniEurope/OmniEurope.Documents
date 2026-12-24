// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>An operator of a content stream with the operands it takes; inline images carry their dictionary and data.</summary>
internal readonly record struct ContentOperation(string Operator, IReadOnlyList<PdfObject> Operands, byte[]? InlineData = null)
{
    /// <summary>Where the operation starts in the content it was read from.</summary>
    public long Start { get; init; }

    /// <summary>Where the operation ends in the content it was read from.</summary>
    public long End { get; init; }
}

/// <summary>An affine matrix [a b c d e f] (ISO 32000-1 §8.3.3).</summary>
internal readonly record struct Matrix(double A, double B, double C, double D, double E, double F)
{
    public static Matrix Identity { get; } = new(1, 0, 0, 1, 0, 0);

    /// <summary>This matrix then <paramref name="other"/> (row-vector convention: p × this × other).</summary>
    public Matrix Multiply(Matrix other) => new(
        (A * other.A) + (B * other.C),
        (A * other.B) + (B * other.D),
        (C * other.A) + (D * other.C),
        (C * other.B) + (D * other.D),
        (E * other.A) + (F * other.C) + other.E,
        (E * other.B) + (F * other.D) + other.F);

    public (double X, double Y) Transform(double x, double y) => ((x * A) + (y * C) + E, (x * B) + (y * D) + F);

    public static Matrix FromOperands(IReadOnlyList<PdfObject> operands, int start = 0) =>
        operands.Count >= start + 6
            ? new Matrix(Value(operands[start]), Value(operands[start + 1]), Value(operands[start + 2]), Value(operands[start + 3]), Value(operands[start + 4]), Value(operands[start + 5]))
            : Identity;

    public static Matrix FromArray(PdfArray? array) => array is { Count: 6 } ? FromOperands(array.Items) : Identity;

    private static double Value(PdfObject value) => value is PdfNumber n ? n.Value : 0;
}

/// <summary>Reads the operations of a content stream. Malformed content is read as far as it goes, without an error, but for
/// operands nested beyond what <see cref="PdfParser"/> reads, which throw <see cref="InvalidDataException"/>; who must not lose
/// what follows a string, an array, a dictionary or an inline image without a certain end asks to be told. An operator takes its last
/// operands, as viewers read it: those left over before them are dropped here, so that whoever extracts, draws or
/// rewrites the content sees the same thing.</summary>
internal static class ContentStreamReader
{
    // How many operands each operator takes (ISO 32000-1 annex A). Missing here: sc, SC, scn and SCN, whose count is that
    // of the colour space in force, and the operators nobody knows, which keep all they are given.
    private static readonly Dictionary<string, int> Taken = new(StringComparer.Ordinal)
    {
        ["q"] = 0, ["Q"] = 0, ["h"] = 0, ["S"] = 0, ["s"] = 0, ["f"] = 0, ["F"] = 0, ["f*"] = 0, ["B"] = 0, ["B*"] = 0, ["b"] = 0, ["b*"] = 0,
        ["n"] = 0, ["W"] = 0, ["W*"] = 0, ["BT"] = 0, ["ET"] = 0, ["T*"] = 0, ["EMC"] = 0, ["BX"] = 0, ["EX"] = 0,
        ["w"] = 1, ["J"] = 1, ["j"] = 1, ["M"] = 1, ["ri"] = 1, ["i"] = 1, ["gs"] = 1, ["Tc"] = 1, ["Tw"] = 1, ["Tz"] = 1, ["TL"] = 1, ["Tr"] = 1, ["Ts"] = 1,
        ["Tj"] = 1, ["TJ"] = 1, ["'"] = 1, ["CS"] = 1, ["cs"] = 1, ["G"] = 1, ["g"] = 1, ["sh"] = 1, ["Do"] = 1, ["MP"] = 1, ["BMC"] = 1,
        ["d"] = 2, ["m"] = 2, ["l"] = 2, ["Tf"] = 2, ["Td"] = 2, ["TD"] = 2, ["d0"] = 2, ["DP"] = 2, ["BDC"] = 2,
        ["\""] = 3, ["RG"] = 3, ["rg"] = 3,
        ["v"] = 4, ["y"] = 4, ["re"] = 4, ["K"] = 4, ["k"] = 4,
        ["cm"] = 6, ["c"] = 6, ["Tm"] = 6, ["d1"] = 6,
    };

    private static PdfObject[] Last(List<PdfObject> operands, string op) =>
        Taken.TryGetValue(op, out var count) && count < operands.Count ? [.. operands.Skip(operands.Count - count)] : [.. operands];

    /// <summary>The operations of <paramref name="content"/>; <paramref name="whenDoubtful"/> is called at the end when
    /// one of them may have taken what follows it, and <paramref name="whenRead"/> as <see cref="PdfLexer.WhenRead"/>, with 4 more for an operand too many.</summary>
    public static IEnumerable<ContentOperation> Read(byte[] content, Action? whenDoubtful = null, Action<long>? whenRead = null)
    {
        var lexer = new PdfLexer(content) { WhenRead = whenRead };
        var parser = new PdfParser(lexer);
        var operands = new List<PdfObject>();
        long? first = null;
        while (true)
        {
            var token = lexer.Next();
            var start = first ??= token.Position;
            if (token.Kind == PdfTokenKind.End)
            {
                if (lexer.IsDoubtful)
                {
                    whenDoubtful?.Invoke();
                }

                yield break;
            }

            if (token.Kind == PdfTokenKind.Keyword && token.Text is not ("true" or "false" or "null"))
            {
                var operation = token.Text == "BI" ? ReadInlineImage(lexer, parser) : new ContentOperation(token.Text, Last(operands, token.Text));
                yield return operation with { Start = start, End = lexer.Position };
                operands.Clear();
                first = null;
                continue;
            }

            if (token.Kind is PdfTokenKind.ArrayEnd or PdfTokenKind.DictionaryEnd)
            {
                continue;
            }

            if (parser.ReadObjectFrom(token) is { } operand)
            {
                operands.Add(operand);
                if (operands.Count > 64)
                {
                    operands.RemoveAt(0);
                    whenRead?.Invoke(4);
                }
            }
        }
    }

    private static ContentOperation ReadInlineImage(PdfLexer lexer, PdfParser parser)
    {
        var dictionary = new PdfDictionary();
        while (true)
        {
            var token = lexer.Next();
            if (token.Kind == PdfTokenKind.End || token.Text == "ID")
            {
                lexer.IsDoubtful |= token.Kind == PdfTokenKind.End;
                break;
            }

            if (token.Kind == PdfTokenKind.Name && parser.ReadObject() is { } value)
            {
                dictionary.Set(((PdfName)token.Value!).Value, value);
            }
            else
            {
                // Not the start of an image, but data of the one before: the rest of the content may be taken for its entries.
                lexer.IsDoubtful = true;
            }
        }

        var found = InlineImageData.Find(lexer.Data, (int)Math.Min(lexer.Position + 1, lexer.Data.Length), dictionary);
        lexer.IsDoubtful |= found.IsDoubtful;
        lexer.Position = found.Next;
        return new ContentOperation("BI", [dictionary], lexer.Data[found.Data]);
    }
}
