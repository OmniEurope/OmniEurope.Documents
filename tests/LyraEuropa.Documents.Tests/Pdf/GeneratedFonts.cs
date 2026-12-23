// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;
using System.Text;
using LyraEuropa.Documents.Fonts;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>Font programs of any number of glyphs, each a square of its own size: the shape tells the glyph.</summary>
internal static class GeneratedFonts
{
    /// <summary>A compact font. Glyph 0 is ".notdef"; <paramref name="identifiers"/> gives those of the others: names in a
    /// font with names, numbers (CID) in one without.</summary>
    /// <param name="identifiers">The name or the number of each glyph after the first.</param>
    /// <param name="isKeyed">True for a font whose glyphs have numbers.</param>
    /// <param name="charsetFormat">0, 1 or 2; -1 for the expert set of the format.</param>
    /// <param name="codes">The code the font gives each glyph after the first; null for the standard encoding, empty for the expert one.</param>
    /// <param name="encodingFormat">0 or 1; 128 for 0 with the code 50 as a second one of the first glyph.</param>
    /// <param name="programs">What draws some of the glyphs instead of a square, by number.</param>
    /// <param name="shared">The subroutines every glyph may call.</param>
    /// <param name="own">The subroutines of the private part.</param>
    /// <param name="choiceFormat">How a font without names says which private part each glyph has: 0 one by one, 3 in ranges.</param>
    public static byte[] Compact(IReadOnlyList<string> identifiers, bool isKeyed, int charsetFormat = 0, IReadOnlyList<int>? codes = null, int encodingFormat = 0,
        IReadOnlyDictionary<int, string>? programs = null, string[]? shared = null, string[]? own = null, int choiceFormat = 3)
    {
        byte[] header = [1, 0, 4, 2];
        var name = Index([Encoding.ASCII.GetBytes("Test")]);
        var strings = isKeyed ? [0, 0] : Index([.. identifiers.Select(Encoding.ASCII.GetBytes)]);
        var sids = identifiers.Select((text, i) => isKeyed ? int.Parse(text, System.Globalization.CultureInfo.InvariantCulture) : Standard(text) is >= 0 and var sid ? sid : 391 + i).ToList();
        byte[] charset = charsetFormat switch
        {
            0 => [0, .. sids.SelectMany(Card)],
            1 => [1, .. sids.SelectMany(s => Card(s).Append((byte)0))],
            2 => [2, .. sids.SelectMany(s => Card(s).Concat(Card(0)))],
            _ => [],
        };
        byte[] encoding = codes is not { Count: > 0 } ? [] : encodingFormat != 1 ? [(byte)encodingFormat, (byte)codes.Count, .. codes.Select(c => (byte)c), .. encodingFormat == 0 ? Array.Empty<byte>() : [1, 50, .. Card(391)]] : [1, (byte)codes.Count, .. codes.SelectMany(c => new[] { (byte)c, (byte)0 })];
        var outlines = Index([.. Enumerable.Range(0, identifiers.Count + 1).Select(g => CharStringAssembler.Type2(programs?.GetValueOrDefault(g) ?? (g == 0 ? "endchar" : Square(g))))]);
        var fonts = isKeyed ? Index([Pair(0, 0)]) : [];
        var global = shared is null ? [0, 0] : Index([.. shared.Select(CharStringAssembler.Type2)]);

        // The private part says where its subroutines are: right after itself.
        byte[] local = own is null ? [] : [.. Int32(6), 19, .. Index([.. own.Select(CharStringAssembler.Type2)])];
        byte[] choice = !isKeyed ? [] : choiceFormat == 0 ? new byte[identifiers.Count + 2] : [(byte)choiceFormat, 0, 1, 0, 0, 0, .. Card(identifiers.Count + 1)];

        byte[] Top(int start)
        {
            var at = new List<int> { start };
            foreach (var part in new[] { charset, encoding, outlines, fonts, choice })
            {
                at.Add(at[^1] + part.Length);
            }

            return
            [
                .. isKeyed ? new byte[] { 139, 139, 139, 12, 30 } : [], .. Int32(charsetFormat < 0 ? 1 : at[0]), 15, .. Int32(codes is null ? 0 : codes.Count == 0 ? 1 : at[1]), 16, .. Int32(at[2]), 17,
                .. isKeyed ? [.. Int32(at[3]), 12, 36, .. Int32(at[4]), 12, 37] : own is null ? Pair(0, 0) : Pair(6, at[5]),
            ];
        }

        var body = header.Length + name.Length + Index([Top(0)]).Length + strings.Length + global.Length;
        if (isKeyed && own is not null)
        {
            fonts = Index([Pair(6, body + charset.Length + encoding.Length + outlines.Length + fonts.Length + choice.Length)]);
        }

        return [.. header, .. name, .. Index([Top(body)]), .. strings, .. global, .. charset, .. encoding, .. outlines, .. fonts, .. choice, .. local];
    }

    /// <summary>The program of the square that glyph <paramref name="glyph"/> is.</summary>
    public static string Square(int glyph) => $"100 0 rmoveto {Side(glyph)} hlineto {Side(glyph)} vlineto {-Side(glyph)} hlineto endchar";

    private static int Standard(string name) => Enumerable.Range(0, CffStandardStrings.Count).FirstOrDefault(sid => CffStandardStrings.Get(sid) == name, -1);

    /// <summary>A TrueType font of <paramref name="count"/> glyphs, the first one empty; <paramref name="composites"/> gives the bytes of
    /// some others after the count of their contours, which says that they are made of glyphs.</summary>
    public static byte[] TrueType(int count, IReadOnlyDictionary<int, byte[]>? composites = null)
    {
        var (outlines, places, widths) = (new List<byte>(), new List<byte>(), new List<byte>());
        for (var glyph = 0; glyph < count; glyph++)
        {
            places.AddRange(Number(outlines.Count));
            widths.AddRange([.. Card(1000), .. Card(0)]);
            if (composites?.GetValueOrDefault(glyph) is { } parts)
            {
                outlines.AddRange([.. Card(-1), .. Card(0), .. Card(0), .. Card(900), .. Card(900), .. parts, .. new byte[parts.Length % 2]]);
            }
            else if (glyph > 0)
            {
                var side = Side(glyph);
                outlines.AddRange([.. Card(1), .. Card(0), .. Card(0), .. Card(side), .. Card(side), .. Card(3), .. Card(0), 1, 1, 1, 1,
                    .. Card(0), .. Card(side), .. Card(0), .. Card(-side), .. Card(0), .. Card(0), .. Card(side), .. Card(0)]);
            }
        }

        places.AddRange(Number(outlines.Count));
        var head = new byte[54];
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(12), 0x5F0F3CF5);
        (head[1], head[18], head[19], head[51]) = (1, 0x03, 0xE8, 1);
        var header = new byte[36];
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(34), (ushort)count);
        var limits = new byte[32];
        (limits[1], limits[4], limits[5]) = (1, (byte)(count >> 8), (byte)count);
        return FontFileWriter.Write(new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["glyf"] = [.. outlines],
            ["loca"] = [.. places],
            ["head"] = head,
            ["hhea"] = header,
            ["maxp"] = limits,
            ["hmtx"] = [.. widths],
        });
    }

    private static int Side(int glyph) => 200 + (10 * glyph);

    private static byte[] Pair(int size, int offset) => [.. Int32(size), .. Int32(offset), 18];

    private static byte[] Card(int value) => [(byte)(value >> 8), (byte)value];

    private static byte[] Number(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    private static byte[] Int32(int value) => [29, .. Number(value)];

    private static byte[] Index(IReadOnlyList<byte[]> items)
    {
        var (result, offset) = (new List<byte>([.. Card(items.Count), 2, .. Card(1)]), 1);
        foreach (var item in items)
        {
            offset += item.Length;
            result.AddRange(Card(offset));
        }

        return [.. result, .. items.SelectMany(i => i)];
    }
}
