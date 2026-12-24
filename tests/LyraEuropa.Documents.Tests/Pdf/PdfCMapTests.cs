// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>CMaps and glyph names, written from the PDF specification (§9.7.5, §9.10.3) and the Adobe Glyph List rules.</summary>
public sealed class PdfCMapTests
{
    [Fact]
    public void Reads_every_kind_of_cmap_section()
    {
        const string source = """
            /CIDInit /ProcSet findresource begin
            1 begincodespacerange <0000> <FFFF> endcodespacerange
            1 beginbfchar <0001> <0041> endbfchar
            2 beginbfrange <0010> <0012> [<0061> <0062> <0063>] <00FE> <0101> <00FE> endbfrange
            1 begincidchar <0020> 500 endcidchar
            1 begincidrange <0030> <0032> 700 endcidrange
            endcmap
            """;

        var cmap = PdfCMap.Parse(Encoding.ASCII.GetBytes(source));

        Assert.Equal("A", cmap.ToUnicode(0x01));
        Assert.Equal(["a", "b", "c"], new uint[] { 0x10, 0x11, 0x12 }.Select(cmap.ToUnicode));
        Assert.Equal(["þ", "ÿ", "Ā", "ā"], new uint[] { 0xFE, 0xFF, 0x100, 0x101 }.Select(cmap.ToUnicode));
        Assert.Equal((500, 700, 702), (cmap.ToCid(0x20), cmap.ToCid(0x30), cmap.ToCid(0x32)));
        Assert.Equal([(0x0001u, 2), (0x0010u, 2)], cmap.Codes([0x00, 0x01, 0x00, 0x10]));
    }

    [Fact]
    public void Usecmap_identity_adds_two_byte_codes()
    {
        var cmap = PdfCMap.Parse(Encoding.ASCII.GetBytes("/Identity-H usecmap 1 beginbfchar <0005> <0045> endbfchar"));

        Assert.Equal([(0x0005u, 2)], cmap.Codes([0x00, 0x05]));
        Assert.Equal("E", cmap.ToUnicode(5));
    }

    // The code after the last one is 0: a range that ends there once went round for ever, and its first codes were lost or given to others.
    [Theory]
    [InlineData("<FFFF0000> <FFFFFFFF> <0041>", 0xFFFF0000, 0x10000)]
    [InlineData("<00000000> <FFFFFFFF> <0041>", 0x00000000, 0x10000)]
    [InlineData("<FFFFFFFE> <FFFFFFFF> <0041>", 0xFFFFFFFE, 2)]
    [InlineData("<FFFFFFFF> <FFFFFFFF> <0041>", 0xFFFFFFFF, 1)]
    [InlineData("<FFFFFFFE> <FFFFFFFF> [<0041> <0042> <0043> <0044>]", 0xFFFFFFFE, 2)]
    [InlineData("<0012> <0010> <0041>", 0, 0)]
    [InlineData("<0012> <0010> [<0041> <0042> <0043>]", 0, 0)]
    [InlineData("<FFFFFFFF> <00000000> <0041>", 0, 0)]
    public async Task A_range_maps_its_codes_and_no_other(string range, uint first, int count)
    {
        var data = Encoding.ASCII.GetBytes($"2 beginbfrange {range} <30000000> <30000000> <0058> endbfrange");

        var cmap = await Task.Run(() => PdfCMap.Parse(data), TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        Assert.Equal(count + 1, cmap.Texts.Count());
        Assert.Equal("X", cmap.ToUnicode(0x30000000));
        Assert.Equal(Enumerable.Range(0, Math.Min(count, 4)).Select(i => ((char)('A' + i)).ToString()), Enumerable.Range(0, Math.Min(count, 4)).Select(i => cmap.ToUnicode(first + (uint)i)));
        Assert.Equal(count > 0, cmap.ToUnicode(first + (uint)Math.Max(0, count - 1)) is not null);
    }

    // Each line gives a text to 65,536 codes; the last one, to codes the first gave one to already.
    [Fact]
    public void Ranges_take_the_memory_of_their_lines_not_of_their_codes()
    {
        const int lines = 4000;
        var source = Encoding.ASCII.GetBytes($"{lines} beginbfrange {string.Concat(Enumerable.Range(0, lines).Select(i => $"<{i:X4}0000> <{i:X4}FFFF> <0041> "))} <00000001> <00000002> <0061> endbfrange");

        var before = GC.GetAllocatedBytesForCurrentThread();
        var cmap = PdfCMap.Parse(source);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.InRange(allocated, 0, 20_000_000);
        Assert.Equal(["A", "a", "b", "D", "C"], new uint[] { 0, 1, 2, 3, 0x0F9F0002 }.Select(cmap.ToUnicode));
        Assert.Null(cmap.ToUnicode(0x0FA00000));
        Assert.Equal(lines, cmap.Spaces);
        Assert.Empty(cmap.Words);
    }

    // The same code given a text again and again is one code.
    [Fact]
    public void A_text_replaced_is_not_kept()
    {
        const int times = 200_000;
        var source = Encoding.ASCII.GetBytes($"1 beginbfrange {string.Concat(Enumerable.Repeat("<01> <02> <0041> <01> <01> <0042> ", times))} endbfrange");

        var cmap = PdfCMap.Parse(source);

        Assert.Equal(["B", "B"], cmap.Texts);
        Assert.Equal(["B", "B"], new uint[] { 1, 2 }.Select(cmap.ToUnicode));
    }

    // Against what the format says, written one code after the other: lines of all kinds that overlap, in one map and in the map it completes.
    [Fact]
    public void Every_code_has_the_last_text_given_to_it()
    {
        for (var seed = 0; seed < 400; seed++)
        {
            var random = new Random(seed);
            var (own, expected) = (Map(random), new Dictionary<uint, (string Text, int Length)>());
            var parent = Map(random);
            var cmap = PdfCMap.Parse(Encoding.ASCII.GetBytes(own.Source));
            if (seed % 2 == 0)
            {
                cmap.Extend(PdfCMap.Parse(Encoding.ASCII.GetBytes(parent.Source)));
                expected = parent.Texts;
            }

            foreach (var (code, text) in own.Texts)
            {
                expected[code] = text;
            }

            var codes = expected.Keys.SelectMany(c => new[] { c, unchecked(c - 1), unchecked(c + 1) }).Distinct().ToList();
            Assert.Equal(codes.Select(c => expected.TryGetValue(c, out var e) ? e.Text : null), codes.Select(cmap.ToUnicode));
            Assert.Equal(codes.Select(c => expected.TryGetValue(c, out var e) ? e.Length : 0), codes.Select(cmap.TextCodeLength));
            Assert.Equal(expected.Values.Select(e => e.Text).Order(StringComparer.Ordinal), cmap.Texts.Order(StringComparer.Ordinal));
            Assert.Equal(expected.Values.Select(e => e.Text).Where(t => t.Length > 1).Order(StringComparer.Ordinal), cmap.Words.Order(StringComparer.Ordinal));
            Assert.Equal(expected.Values.Count(e => e.Text == " "), cmap.Spaces);
        }
    }

    private static (string Source, Dictionary<uint, (string Text, int Length)> Texts) Map(Random random)
    {
        var texts = new Dictionary<uint, (string Text, int Length)>();
        var source = new StringBuilder();
        for (var line = random.Next(1, 40); line > 0; line--)
        {
            // Codes near 0, near a carry and near the last one, and targets of any length that end near a space or a carry.
            var length = random.Next(1, 5);
            var last = uint.MaxValue >> (8 * (4 - length));
            var first = Math.Min(last, random.Next(3) switch { 0 => (uint)random.Next(300), 1 => last - (uint)random.Next((int)Math.Min(last, 300)), _ => (uint)random.Next(0x80, 0x400) });
            var count = (int)Math.Min(last - first + 1L, random.Next(3) == 0 ? random.Next(1, 700) : random.Next(1, 6));
            var target = new byte[random.Next(1, 6)];
            random.NextBytes(target);
            target[^1] = (byte)(random.Next(2) == 0 ? random.Next(0x10, 0x30) : random.Next(0xF0, 0x100));
            if (target.Length > 1 && random.Next(2) == 0)
            {
                target[^2] = (byte)random.Next(2);
            }

            if (target.Length > 2)
            {
                target[^3] = (byte)(random.Next(2) == 0 ? 0x1F : 0);
            }

            string Hex(uint code) => code.ToString("X" + (2 * length), System.Globalization.CultureInfo.InvariantCulture);
            var kind = random.Next(3);
            var given = Enumerable.Range(0, kind == 0 ? 1 : count).Select(i => Plus(target, kind == 2 ? 7 * i : i)).ToList();
            source.Append(kind switch
            {
                0 => $"1 beginbfchar <{Hex(first)}> <{Convert.ToHexString(target)}> endbfchar ",
                1 => $"1 beginbfrange <{Hex(first)}> <{Hex(first + (uint)count - 1)}> <{Convert.ToHexString(target)}> endbfrange ",
                _ => $"1 beginbfrange <{Hex(first)}> <{Hex(first + (uint)count - 1)}> [{string.Concat(given.Select(t => $"<{Convert.ToHexString(t)}>"))}] endbfrange ",
            });
            foreach (var (i, text) in given.Index())
            {
                texts[first + (uint)i] = (text.Length == 1 ? ((char)text[0]).ToString() : Encoding.BigEndianUnicode.GetString(text, 0, text.Length / 2 * 2), length);
            }
        }

        return (source.ToString(), texts);
    }

    // A number of as many bytes, which starts again from 0 after the last one.
    private static byte[] Plus(byte[] number, int add)
    {
        var sum = (new System.Numerics.BigInteger(number, isUnsigned: true, isBigEndian: true) + add) % System.Numerics.BigInteger.Pow(256, number.Length);
        var bytes = sum.ToByteArray(isUnsigned: true, isBigEndian: true);
        return [.. new byte[number.Length - bytes.Length], .. bytes];
    }

    [Theory]
    [InlineData("1 begincodespacerange <> <> endcodespacerange", 1)]
    [InlineData("2 begincodespacerange <> <> <0000> <FFFF> endcodespacerange", 2)]
    [InlineData("1 begincodespacerange <0000000000> <FFFFFFFFFF> endcodespacerange", 1)]
    public void Code_spaces_outside_one_to_four_bytes_are_ignored(string ranges, int length)
    {
        // An empty range would match codes of no byte, and splitting the text would never advance.
        var cmap = PdfCMap.Parse(Encoding.ASCII.GetBytes(ranges));

        var codes = cmap.Codes([0x00, 0x41, 0x00, 0x42]).Take(10).ToList();

        Assert.Equal(4 / length, codes.Count);
        Assert.All(codes, c => Assert.Equal(length, c.Length));
    }

    [Theory]
    [InlineData("A", "A")]
    [InlineData("uni00410042", "AB")]
    [InlineData("uni004", null)]
    [InlineData("u1F600", "\U0001F600")]
    [InlineData("uD800", null)]
    [InlineData("u110000", null)]
    [InlineData("afii10017", "А")]
    [InlineData("afii99999", null)]
    [InlineData("", null)]
    [InlineData("f_f_i", "ffi")]
    [InlineData("f_f_qzx", null)]
    [InlineData("Ccedilla", "Ç")]
    [InlineData("Gcommaaccent", "Ģ")]
    public void Glyph_names_follow_the_glyph_list_rules(string name, string? text)
    {
        Assert.Equal(text, GlyphNames.ToUnicode(name));
    }

    [Fact]
    public void Codes_follow_the_code_space_or_fall_back_to_its_shortest_length()
    {
        // Without a code space, single bytes; with a two-byte space, a final lone byte still takes the shortest length.
        var none = PdfCMap.Parse(Encoding.ASCII.GetBytes("1 beginbfchar <41> <0042> endbfchar"));
        var twoBytes = PdfCMap.Parse(Encoding.ASCII.GetBytes("1 begincodespacerange <0000> <FFFF> endcodespacerange"));

        Assert.Equal([(0x41u, 1), (0x42u, 1)], none.Codes([0x41, 0x42]));
        Assert.Equal("B", none.ToUnicode(0x41));
        Assert.Equal([(0x0102u, 2), (0x03u, 2)], twoBytes.Codes([0x01, 0x02, 0x03]));
    }

    [Fact]
    public void Ranges_with_a_bound_that_is_not_a_string_are_skipped()
    {
        var cmap = PdfCMap.Parse(Encoding.ASCII.GetBytes("2 beginbfrange 5 <0002> <0041> <0003> <0003> <0043> endbfrange"));

        Assert.Equal((null, "C"), (cmap.ToUnicode(2), cmap.ToUnicode(3)));
    }
}
