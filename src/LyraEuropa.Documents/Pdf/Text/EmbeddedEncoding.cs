// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;
using System.Text;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>The encoding a Type 1 or compact (CFF) font program carries: the name of the glyph of each code.</summary>
internal static class EmbeddedEncoding
{
    /// <summary>The glyph names by code; null when the program is absent, or uses the standard encoding.
    /// <paramref name="isUnknown"/> is true when there is a program whose encoding cannot be read.</summary>
    public static Dictionary<int, string>? Read(PdfObjectStore store, PdfDictionary font, out bool isUnknown)
    {
        isUnknown = false;
        var descriptor = store.Get<PdfDictionary>(font, "FontDescriptor");
        var program = store.Get(descriptor, "FontFile") as PdfStream ?? store.Get(descriptor, "FontFile3") as PdfStream;
        if (program is null)
        {
            return null;
        }

        try
        {
            var data = store.DecodeBytes(program);
            return store.Get(descriptor, "FontFile") is PdfStream ? Type1(data, (int)store.Number(program, "Length1", data.Length), out isUnknown) : Compact(Unwrapped(data), out isUnknown);
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or IndexOutOfRangeException or ArgumentException or OverflowException or System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            isUnknown = true;
            return null;
        }
    }

    // "dup 65 /A put" lines of the clear-text part.
    private static Dictionary<int, string>? Type1(byte[] program, int length, out bool isUnknown)
    {
        var clear = Encoding.Latin1.GetString(program, 0, Math.Clamp(length, 0, Math.Min(64 * 1024, program.Length)));
        var names = new Dictionary<int, string>();
        foreach (System.Text.RegularExpressions.Match match in Type1Encoding.Pattern.Matches(clear))
        {
            if (int.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var code) && code < 256)
            {
                names[code] = match.Groups[2].Value;
            }
        }

        isUnknown = names.Count == 0 && !clear.Contains("StandardEncoding", StringComparison.Ordinal);
        return names.Count > 0 ? names : null;
    }

    // An OpenType font holds the compact one in a table.
    private static byte[] Unwrapped(byte[] font)
    {
        if (!font.AsSpan().StartsWith("OTTO"u8))
        {
            return font;
        }

        for (var record = 12; record < 12 + (16 * BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4))); record += 16)
        {
            if (font.AsSpan(record, 4).SequenceEqual("CFF "u8))
            {
                return font.AsSpan((int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8)), (int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 12))).ToArray();
            }
        }

        throw new InvalidDataException("An OpenType font has no compact font table.");
    }

    private static Dictionary<int, string>? Compact(byte[] font, out bool isUnknown)
    {
        var glyphs = new CompactGlyphs(font);
        isUnknown = glyphs.IsExpert;
        return glyphs.Codes;
    }
}
