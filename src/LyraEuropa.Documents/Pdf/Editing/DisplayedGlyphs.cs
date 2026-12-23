// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>Empties the letters of an embedded TrueType font that the pages no longer show: their order in the font is
/// often that of their first use in the document, which spells the first words of it.</summary>
internal static class DisplayedGlyphs
{
    /// <summary>Empties in the tables of a font every glyph that is not in <paramref name="used"/> nor a part of one;
    /// the glyphs keep their numbers. The tables stay as they are when they cannot be followed.</summary>
    public static void Empty(SortedDictionary<string, byte[]> tables, HashSet<int> used)
    {
        if (!tables.TryGetValue("glyf", out var outlines) || !tables.TryGetValue("loca", out var places) || !tables.TryGetValue("head", out var head) || head.Length < 54)
        {
            return;
        }

        var isLong = head[51] != 0;
        var offsets = Offsets(places, isLong);
        if (offsets.Count < 2 || offsets.Zip(offsets.Skip(1)).Any(p => p.Second < p.First) || offsets[^1] > outlines.Length || IsCut(tables, offsets.Count - 1) || WithParts(used, outlines, offsets) is not { } kept)
        {
            return;
        }

        using var written = new MemoryStream(outlines.Length);
        var moved = new byte[places.Length];
        for (var glyph = 0; glyph < offsets.Count; glyph++)
        {
            Write(moved, glyph, (int)written.Length, isLong);
            if (glyph < offsets.Count - 1 && kept.Contains(glyph))
            {
                written.Write(outlines, offsets[glyph], offsets[glyph + 1] - offsets[glyph]);
                written.Write(new byte[written.Length % 2]);
            }
        }

        // A font of a few signs may have no outline at all: some viewers refuse an empty table.
        (tables["glyf"], tables["loca"]) = (written.Length == 0 ? new byte[4] : written.ToArray(), moved);
        EmptyWidths(tables, kept, offsets.Count - 1);
    }

    // A font with more glyphs than places: viewers find the outline of the last ones without them.
    private static bool IsCut(SortedDictionary<string, byte[]> tables, int count) =>
        tables.TryGetValue("maxp", out var limits) && limits.Length >= 6 && BinaryPrimitives.ReadUInt16BigEndian(limits.AsSpan(4)) > count;

    private static List<int> Offsets(byte[] places, bool isLong) => isLong
        ? [.. Enumerable.Range(0, places.Length / 4).Select(i => (int)Math.Min(int.MaxValue, BinaryPrimitives.ReadUInt32BigEndian(places.AsSpan(4 * i))))]
        : [.. Enumerable.Range(0, places.Length / 2).Select(i => 2 * BinaryPrimitives.ReadUInt16BigEndian(places.AsSpan(2 * i)))];

    private static void Write(byte[] places, int glyph, int offset, bool isLong)
    {
        if (isLong)
        {
            BinaryPrimitives.WriteInt32BigEndian(places.AsSpan(4 * glyph), offset);
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(places.AsSpan(2 * glyph), (ushort)(offset / 2));
        }
    }

    // An accented letter is often made of two other glyphs; null when the list of the parts of one is cut.
    private static HashSet<int>? WithParts(HashSet<int> used, byte[] outlines, List<int> offsets)
    {
        var kept = new HashSet<int>();
        var pending = new Stack<int>(used.Append(0));
        while (pending.TryPop(out var glyph))
        {
            if (glyph < 0 || glyph >= offsets.Count - 1 || !kept.Add(glyph))
            {
                continue;
            }

            var data = outlines.AsSpan(offsets[glyph], offsets[glyph + 1] - offsets[glyph]);
            if (data.Length < 10 || BinaryPrimitives.ReadInt16BigEndian(data) >= 0)
            {
                continue;
            }

            var (at, flags) = (10, 0x20);
            while ((flags & 0x20) != 0)
            {
                if (at + 4 > data.Length)
                {
                    return null;
                }

                flags = BinaryPrimitives.ReadUInt16BigEndian(data[at..]);
                pending.Push(BinaryPrimitives.ReadUInt16BigEndian(data[(at + 2)..]));
                at += 4 + ((flags & 1) != 0 ? 4 : 2) + ((flags & 8) != 0 ? 2 : (flags & 0x40) != 0 ? 4 : (flags & 0x80) != 0 ? 8 : 0);
            }
        }

        return kept;
    }

    // The width of a letter tells which one it was; the last one stands for all that follow.
    private static void EmptyWidths(SortedDictionary<string, byte[]> tables, HashSet<int> kept, int count)
    {
        if (!tables.TryGetValue("hmtx", out var widths) || !tables.TryGetValue("hhea", out var header) || header.Length < 36)
        {
            return;
        }

        var full = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(34));
        var clean = (byte[])widths.Clone();
        for (var glyph = 0; glyph < count; glyph++)
        {
            var (at, size) = glyph < full ? (4 * glyph, 4) : ((4 * full) + (2 * (glyph - full)), 2);
            if (!kept.Contains(glyph) && glyph != full - 1 && at + size <= clean.Length)
            {
                clean.AsSpan(at, size).Clear();
            }
        }

        tables["hmtx"] = clean;
    }
}
