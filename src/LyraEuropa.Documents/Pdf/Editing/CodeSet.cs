// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>Some of the 256 codes of a font whose codes are bytes, one bit each: joining two sets costs the same whatever they
/// hold, so the codes shown with a name add nothing to what looking the name up costs.</summary>
internal readonly record struct CodeSet(UInt128 Low, UInt128 High)
{
    /// <summary>All the codes.</summary>
    public static CodeSet All { get; } = new(UInt128.MaxValue, UInt128.MaxValue);

    /// <summary>Whether it holds no code.</summary>
    public bool IsEmpty => this == default;

    /// <summary>The set of <paramref name="codes"/>.</summary>
    public static CodeSet Of(IEnumerable<byte> codes) => codes.Aggregate(default(CodeSet), (set, code) => set | Single(code));

    public static CodeSet operator |(CodeSet a, CodeSet b) => new(a.Low | b.Low, a.High | b.High);

    /// <summary>The codes that <paramref name="other"/> does not hold.</summary>
    public CodeSet Except(CodeSet other) => new(Low & ~other.Low, High & ~other.High);

    /// <summary>The codes, in order.</summary>
    public IEnumerable<byte> Codes()
    {
        for (var code = 0; code < 256; code++)
        {
            if (((code < 128 ? Low >> code : High >> (code - 128)) & UInt128.One) != UInt128.Zero)
            {
                yield return (byte)code;
            }
        }
    }

    private static CodeSet Single(byte code) => code < 128 ? new(UInt128.One << code, 0) : new(0, UInt128.One << (code - 128));
}
