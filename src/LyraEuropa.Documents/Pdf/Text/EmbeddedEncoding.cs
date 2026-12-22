// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;
using System.Text;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>The encoding a Type 1 or compact (CFF) font program carries: the name of the glyph of each code.</summary>
internal static class EmbeddedEncoding
{
    private const int StandardStrings = 391;
    private const int Registry = 1230;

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
        var at = (int)font[2];
        Index(font, ref at);
        var tops = Index(font, ref at);
        var strings = Index(font, ref at);
        var top = CompactFontIndex.Operands(font, tops[0].Start, tops[0].End);
        var encoding = top.GetValueOrDefault(16);

        // 0 is the standard encoding, 1 the expert one: small capitals and old figures, which no text is read from.
        isUnknown = encoding == 1;
        if (encoding < 2)
        {
            return null;
        }

        at = top.GetValueOrDefault(17);
        var sids = Charset(font, top.GetValueOrDefault(15), Index(font, ref at).Count);
        return Codes(font, encoding, sids).ToDictionary(c => c.Key, c => Name(font, strings, c.Value));
    }

    /// <summary>A copy of a compact font whose glyphs that <paramref name="isUsed"/> refuses draw nothing and have no
    /// name nor code; it is given the number of each glyph, its name and its identifier (CID, -1 in a font without).</summary>
    /// <exception cref="ArgumentException">The font is damaged, as for <see cref="IndexOutOfRangeException"/>.</exception>
    public static byte[] Kept(byte[] font, Func<int, string, int, bool> isUsed)
    {
        var at = (int)font[2];
        Index(font, ref at);
        var tops = Index(font, ref at);
        var strings = Index(font, ref at);
        var top = CompactFontIndex.Operands(font, tops[0].Start, tops[0].End);
        at = top.GetValueOrDefault(17);
        var outlines = Index(font, ref at);
        var (charset, encoding, isKeyed) = (top.GetValueOrDefault(15), top.GetValueOrDefault(16), top.ContainsKey(Registry));
        var sids = Charset(font, charset, outlines.Count);
        var clean = (byte[])font.Clone();
        for (var glyph = 1; glyph < outlines.Count; glyph++)
        {
            if (isUsed(glyph, isKeyed ? string.Empty : Name(font, strings, sids[glyph]), isKeyed ? sids[glyph] : -1))
            {
                continue;
            }

            // The operator that ends an outline, before any line of it.
            clean.AsSpan(outlines[glyph].Start, outlines[glyph].End - outlines[glyph].Start).Fill(14);
            if (charset > 2 && font[charset] == 0)
            {
                clean.AsSpan(charset - 1 + (2 * glyph), 2).Clear();
            }

            if (!isKeyed && encoding > 1 && (font[encoding] & 0x7F) == 0 && glyph <= font[encoding + 1])
            {
                clean[encoding + 1 + glyph] = 0;
            }
        }

        return clean;
    }

    private static string Name(byte[] font, List<(int Start, int End)> strings, int sid) => sid < StandardStrings ? CffStandardStrings.Get(sid) ?? ".notdef"
        : sid - StandardStrings < strings.Count ? Encoding.Latin1.GetString(font, strings[sid - StandardStrings].Start, strings[sid - StandardStrings].End - strings[sid - StandardStrings].Start) : ".notdef";

    private static List<(int Start, int End)> Index(byte[] font, ref int at) => CompactFontIndex.Read(font, ref at);

    // The string identifier of the name of each glyph.
    private static List<int> Charset(byte[] font, int offset, int count)
    {
        // The predefined sets number their first glyphs like the strings.
        if (offset <= 2)
        {
            return [.. Enumerable.Range(0, count)];
        }

        var (sids, format, at) = (new List<int> { 0 }, font[offset], offset + 1);
        while (sids.Count < count)
        {
            var first = (font[at] << 8) | font[at + 1];
            at += 2;
            var left = format switch { 0 => 0, 1 => font[at++], _ => (font[at++] << 8) | font[at++] };
            sids.AddRange(Enumerable.Range(first, left + 1));
        }

        return sids;
    }

    // Codes in the order of the glyphs, one by one or in ranges, then those that name a glyph again.
    private static Dictionary<int, int> Codes(byte[] font, int offset, List<int> sids)
    {
        var (codes, format, at, glyph) = (new Dictionary<int, int>(), font[offset], offset + 2, 1);
        for (var left = font[offset + 1]; left > 0; left--)
        {
            int first = font[at++];
            var last = (format & 0x7F) == 0 ? first : first + font[at++];
            for (var code = first; code <= last && glyph < sids.Count; code++)
            {
                codes[code] = sids[glyph++];
            }
        }

        if ((format & 0x80) != 0)
        {
            for (var left = font[at++]; left > 0; left--, at += 3)
            {
                codes[font[at]] = (font[at + 1] << 8) | font[at + 2];
            }
        }

        return codes;
    }
}
