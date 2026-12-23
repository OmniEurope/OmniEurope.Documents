// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Rendering;
using LyraEuropa.Documents.Pdf.Text;
using static LyraEuropa.Documents.Tests.Pdf.PdfRedactionGlyphNameTests;
using static LyraEuropa.Documents.Tests.Pdf.PdfRedactionLetterShapeTests;
using static LyraEuropa.Documents.Tests.Pdf.RedactionPdf;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>A Type 1 font program may be cut in segments, several of them encrypted, and what says where they stop may be wrong. Every glyph
/// is drawn and every name compared with the removed text, or a gap says that something was not read.</summary>
public sealed class Type1SegmentTests
{
    private const string Unreadable = "RedactUnreadableContentKept";
    private const string Header = "%!PS-AdobeFont-1.0: Test 001\n/FontMatrix [0.001 0 0 0.001 0 0] readonly def\n/Encoding StandardEncoding def\ncurrentfile eexec\n";
    private const string Close = "end\nend\nreadonly put\nnoaccess put\ndup/FontName get exch definefont pop\nmark currentfile closefile\n";
    private const string Square = "0 500 hsbw 100 0 rmoveto 300 hlineto 300 vlineto -300 hlineto closepath endchar";
    private static readonly byte[] Clear = Encoding.ASCII.GetBytes(Header);
    private static readonly byte[] Zeros = Encoding.ASCII.GetBytes("\n" + string.Concat(Enumerable.Repeat(new string('0', 64) + "\n", 8)) + "cleartomark\n");
    private static readonly byte[] Whole = [.. Clear, .. Cipher(), .. Zeros];

    // An entry of the list of glyphs; the length is written as asked.
    private static string Entry(string name, string program = "0 500 hsbw endchar", string? length = null, string read = "RD")
    {
        var data = FontPrograms.Encrypt(CharStringAssembler.Type1(program), 4330);
        return $"/{name} {length ?? data.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)} {read} {Encoding.Latin1.GetString(data)} ND\n";
    }

    private static string List(params string[] entries) =>
        $"dup /Private 8 dict dup begin\n/lenIV 4 def\n2 index /CharStrings {entries.Length} dict dup begin\n" + string.Concat(entries);

    private static string Glyphs(string name = Secret) => List(Entry(".notdef"), Entry("A", Square), Entry(name)) + Close;

    private static byte[] Cipher(string? text = null) => FontPrograms.Encrypt(Encoding.Latin1.GetBytes(text ?? Glyphs()), 55665);

    // The encrypted text cut before what is given, each part in a segment of its own.
    private static byte[] Encrypted(string text, params string[] before)
    {
        int[] cuts = [0, .. before.Select(b => text.IndexOf(b, StringComparison.Ordinal) + 4), text.Length + 4];
        return [.. cuts.Zip(cuts.Skip(1)).SelectMany(c => FontPrograms.Segment(2, Cipher(text)[c.First..c.Second]))];
    }

    private static byte[] Source(byte[] program, string lengths = "") =>
        PdfRedactionGlyphNameTests.Source(Secret, Simple("Type1", "/Encoding << /Differences [1 /A] >>"), Described("FontFile"), program, lengths);

    private static PdfPageRendering Rendered(byte[] pdf, int page = 2) =>
        PdfRenderer.Render(PdfDocument.Open(pdf).GetPage(page), new PdfRenderOptions { Dpi = 72 }, TestContext.Current.CancellationToken);

    private static void AssertRead(byte[] program, string lengths = "")
    {
        var source = Source(program, lengths);
        var result = Redacted(source);

        Assert.Contains(TextRemains, Codes(result));
        Assert.DoesNotContain(Unreadable, Codes(result));
        Assert.Empty(Rendered(source).Gaps);
        Assert.Contains(Pixels(source), b => b < 128);
        Assert.Equal(Pixels(Source(Whole)), Pixels(source));
        Assert.Equal(Pixels(source), Pixels(result.Pdf));
    }

    private static void AssertUnread(byte[] program, string lengths = "") => Assert.Contains(Unreadable, Codes(Redacted(Source(program, lengths))));

    [Theory]
    [InlineData]
    [InlineData("/" + Secret)]
    [InlineData("/A ")]
    [InlineData("/A ", "/" + Secret)]
    [InlineData("SECRET ")]
    [InlineData("/lenIV", "/CharStrings", "/A ", "/TOP", "CRET ", "closefile")]
    public void Every_encrypted_segment_is_read(params string[] cuts)
    {
        var encrypted = Encrypted(Glyphs(), cuts);
        byte[] clear = FontPrograms.Segment(1, Clear), zeros = FontPrograms.Segment(1, Zeros), end = [0x80, 3];

        AssertRead([.. clear, .. encrypted, .. zeros, .. end]);
        AssertRead([.. clear, .. encrypted, .. zeros]);
        AssertRead([.. clear, .. encrypted, .. end]);
        AssertRead([.. clear, .. encrypted]);
        AssertRead([.. clear, .. encrypted, .. FontPrograms.Segment(1, []), .. FontPrograms.Segment(1, Zeros[..100]), .. FontPrograms.Segment(1, Zeros[100..]), .. end]);
        AssertRead([.. FontPrograms.Segment(1, Clear[..40]), .. FontPrograms.Segment(1, Clear[40..]), .. encrypted, .. zeros, .. end]);
    }

    [Fact]
    public void Clear_segments_between_the_encrypted_ones_do_not_hide_the_next_ones()
    {
        var text = Glyphs();
        var cut = text.IndexOf("/A ", StringComparison.Ordinal) + 4;
        byte[] Parts(byte[] between) => [.. FontPrograms.Segment(1, Clear), .. FontPrograms.Segment(2, Cipher(text)[..cut]), .. FontPrograms.Segment(1, between), .. FontPrograms.Segment(2, Cipher(text)[cut..]), 0x80, 3];

        AssertRead(Parts([]));
        AssertRead(Parts("0000\n"u8.ToArray()));
        AssertUnread(Parts("/more 5 RD"u8.ToArray()));
    }

    [Fact]
    public void A_font_without_the_removed_name_is_not_reported()
    {
        var text = Glyphs("other");
        byte[] pfb = [.. FontPrograms.Segment(1, Clear), .. Encrypted(text, "/A "), .. FontPrograms.Segment(1, Zeros), 0x80, 3];

        foreach (var program in new[] { pfb, [.. Clear, .. Cipher(text), .. Zeros] })
        {
            var codes = Codes(Redacted(Source(program)));
            Assert.DoesNotContain(TextRemains, codes);
            Assert.DoesNotContain(Unreadable, codes);
        }
    }

    // Lengths that no file has: the reading ends, says so, and takes no more memory than the file.
    [Theory]
    [InlineData(0u)]
    [InlineData(1u)]
    [InlineData(60u)]
    [InlineData(100_000u)]
    [InlineData(0x7FFFFFFFu)]
    [InlineData(0x80000000u)]
    [InlineData(0xFFFFFFFAu)]
    [InlineData(0xFFFFFFFFu)]
    public void A_wrong_segment_length_is_reported(uint length)
    {
        var cipher = Cipher(Glyphs("other"));
        byte[] end = [.. FontPrograms.Segment(1, Zeros), 0x80, 3];
        byte[] first = [.. FontPrograms.Segment(1, Clear, length), .. FontPrograms.Segment(2, cipher), .. end];
        byte[] second = [.. FontPrograms.Segment(1, Clear), .. FontPrograms.Segment(2, cipher, length), .. end];
        byte[] third = [.. FontPrograms.Segment(1, Clear), .. FontPrograms.Segment(2, cipher[..200]), .. FontPrograms.Segment(2, cipher[200..], length), .. end];

        foreach (var program in new[] { first, second, third })
        {
            AssertUnread(program);
            Assert.NotNull(Rendered(Source(program)).Image);
        }
    }

    [Fact]
    public void A_file_of_segment_headers_alone_is_read_in_one_go()
    {
        byte[] headers = [.. Enumerable.Repeat(new byte[] { 0x80, 2, 0, 0, 0, 0 }, 200_000).SelectMany(h => h)];

        var (codes, time) = ThreadCpuTime.Measure(() => Codes(Redacted(Source([.. FontPrograms.Segment(1, Clear), .. headers]))));

        Assert.Contains(Unreadable, codes);
        Assert.True(time < TimeSpan.FromSeconds(10), $"{time.TotalSeconds:0.0} s");
    }

    // Each one holds the removed text in the name of a glyph where the list of glyphs does not lead, or stops short of it.
    public static TheoryData<string, byte[]> Unreadables()
    {
        var other = Cipher(Glyphs("other"));
        var hidden = Cipher();
        byte[] clear = FontPrograms.Segment(1, Clear), read = FontPrograms.Segment(2, other), more = FontPrograms.Segment(2, hidden);
        byte[] Listed(params string[] entries) => [.. Clear, .. Cipher(List([Entry(".notdef"), Entry("A", Square), .. entries]) + Close), .. Zeros];
        return new()
        {
            { "encrypted again, in the next segment", [.. clear, .. read, .. more] },
            { "encrypted again, after a clear segment", [.. clear, .. read, .. FontPrograms.Segment(1, "\n000\n"u8.ToArray()), .. more, 0x80, 3] },
            { "a second clear text with its own part", [.. clear, .. read, .. clear, .. more, 0x80, 3] },
            { "after the end mark", [.. clear, .. read, 0x80, 3, .. clear, .. more] },
            { "after bytes that are no header", [.. clear, .. read, 0x80, 7, .. more] },
            { "a cut header", [.. clear, .. read, 0x80, 2, 0] },
            { "no segments, encrypted again", [.. Clear, .. other, .. hidden] },
            { "no segments, a second program", [.. Clear, .. other, .. Clear, .. hidden, .. Zeros] },
            { "a header before the encrypted part only", [.. Clear, .. more] },
            { "hexadecimal, encrypted again", [.. Clear, .. Encoding.ASCII.GetBytes(Convert.ToHexString(other) + "\n" + Convert.ToHexString(hidden))] },
            { "a length past the end", Listed(Entry("other", length: "100000"), Entry(Secret)) },
            { "a length no number holds", Listed(Entry("other", length: "99999999999999999999"), Entry(Secret)) },
            { "a length close to the largest number", Listed(Entry("other", length: "2147483647"), Entry(Secret)) },
            { "a length in another base, last", Listed(Entry(Secret, length: "8#15")) },
            { "a length in another base, not last", Listed(Entry(Secret, length: "8#15"), Entry("other")) },
            { "a space of another kind in the name", Listed(Entry("TOP\u00a0SECRET"), Entry("other")) },
            { "the end of the list is missing", [.. Clear, .. other[..^150]] },
        };
    }

    [Theory]
    [MemberData(nameof(Unreadables))]
    public void What_is_not_read_is_reported(string what, byte[] program)
    {
        Assert.NotEmpty(what);
        AssertUnread(program);
        Assert.NotNull(Rendered(Source(program)).Image);
    }

    // What the document says of the lengths is not needed to find the parts.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(0, 100)]
    [InlineData(0, 250)]
    [InlineData(-20, 0)]
    [InlineData(30, 0)]
    [InlineData(1_000_000, 5)]
    [InlineData(-1_000_000, -5)]
    public void Wrong_lengths_in_the_document_hide_nothing(int clear, int encrypted)
    {
        var lengths = $"/Length1 {Clear.Length + clear} /Length2 {(encrypted == 0 ? Cipher().Length : encrypted)} /Length3 {Zeros.Length}";
        byte[] hex = [.. Clear, .. Encoding.ASCII.GetBytes(Convert.ToHexString(Cipher())), .. Zeros];
        byte[] pfb = [.. FontPrograms.Segment(1, Clear), .. Encrypted(Glyphs(), "/A "), .. FontPrograms.Segment(1, Zeros), 0x80, 3];

        AssertRead(Whole, lengths);
        AssertRead(hex, lengths);
        AssertRead(pfb, lengths);
    }

    [Fact]
    public void A_font_with_its_own_word_for_reading_a_glyph_is_drawn()
    {
        var text = List(Entry(".notdef", read: "XX"), Entry("A", Square, read: "XX"), Entry(Secret, read: "XX")) + Close;

        AssertRead([.. Clear, .. Cipher(text), .. Zeros]);
    }

    [Fact]
    public void A_letter_missing_from_a_font_that_is_not_read_to_its_end_is_reported_when_it_is_drawn()
    {
        var text = List(Entry(".notdef"), Entry("B", Square), Entry("A", Square));
        var cut = text.IndexOf("/A ", StringComparison.Ordinal) + 4;
        byte[] partial = [.. Clear, .. Cipher(text)[..(cut + 8)]];
        byte[] whole = [.. Clear, .. Cipher(text[..(cut - 4)] + Close)];

        Assert.Equal(["unreadable drawing operation skipped"], Rendered(Source(partial)).Gaps);
        Assert.Empty(Rendered(Source(whole)).Gaps);
    }

    [Theory]
    [InlineData("nothing to read here")]
    [InlineData("")]
    public void A_font_without_a_glyph_is_replaced_and_reported(string rest) =>
        Assert.Contains("unreadable embedded fonts are drawn with bundled look-alikes", Rendered(Source([.. Clear, .. Encoding.ASCII.GetBytes(rest)])).Gaps);

    [Fact]
    public void A_code_that_no_number_holds_does_not_stop_the_drawing()
    {
        var clear = Encoding.ASCII.GetBytes(Header.Replace("/Encoding StandardEncoding def", "/Encoding 256 array\ndup 99999999999999999999 /B put\ndup 1 /A put\nreadonly def", StringComparison.Ordinal));

        AssertRead([.. clear, .. Cipher(), .. Zeros]);
    }

    // The letters of the page are told by the encoding of the program, wherever it stands before the encrypted part.
    [Theory]
    [InlineData(20)]
    [InlineData(0)]
    [InlineData(1_000_000)]
    public void The_encoding_of_the_program_is_read_whatever_length_the_document_gives(int length1)
    {
        var padding = string.Concat(Enumerable.Repeat("/Notice (x) def\n", 5000));
        var clear = Encoding.ASCII.GetBytes(Header.Replace("/Encoding StandardEncoding def", padding + "/Encoding 256 array\ndup 1 /Q put\ndup 2 /R put\nreadonly def", StringComparison.Ordinal));
        var font = "<< /Type /Font /Subtype /Type1 /BaseFont /Test /FirstChar 1 /LastChar 2 /Widths [500 500] /FontDescriptor 10 0 R >>";

        foreach (var program in new byte[][] { [.. clear, .. Cipher()], [.. FontPrograms.Segment(1, clear[..^60]), .. FontPrograms.Segment(1, clear[^60..]), .. FontPrograms.Segment(2, Cipher())] })
        {
            var pdf = PdfRedactionGlyphNameTests.Source(Secret, font, Described("FontFile"), program, $"/Length1 {length1}", "0102");
            Assert.Equal("QR", PdfDocument.Open(pdf).GetPage(2).Text.Trim());
        }
    }

    [Fact]
    public void The_notices_of_every_clear_segment_are_cleared_and_its_length_stays()
    {
        // The length of the second segment is written with the byte of an opening parenthesis, that of the third with a percent sign.
        const string First = "%!PS-AdobeFont-1.0: Test\n% TOPSECRET one";
        const string Second = " TOPSECRET two\n/Notice (TOPSECRET) def \n";
        const string Third = "/N (TOPSECRET) def\ncurrentfile eexec\n";
        Assert.Equal(('(', '%'), ((char)Second.Length, (char)Third.Length));
        byte[] font = [.. FontPrograms.Segment(1, Encoding.ASCII.GetBytes(First)), .. FontPrograms.Segment(1, Encoding.ASCII.GetBytes(Second)), .. FontPrograms.Segment(1, Encoding.ASCII.GetBytes(Third)), .. FontPrograms.Segment(2, Cipher())];

        var clean = DisplayedPrograms.Type1(font);

        Assert.Equal(-1, clean.AsSpan().IndexOf("TOPSECRET"u8));
        Assert.Equal(font.Length, clean.Length);
        foreach (var header in new[] { 0, 6 + First.Length, 12 + First.Length + Second.Length })
        {
            Assert.Equal(font[header..(header + 6)], clean[header..(header + 6)]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_letter_given_up_for_its_endless_subroutines_is_reported(bool isCompact)
    {
        // Each subroutine calls the next one 20 times, 9 levels deep.
        static string Calls(int target, int bias) => string.Concat(Enumerable.Repeat($"{target - bias} callsubr ", 20)) + "return";
        string[] subrs = [.. Enumerable.Range(1, 9).Select(level => level == 9 ? "return" : Calls(level, isCompact ? 107 : 0))];
        var letter = "10 20 rmoveto 30 hlineto " + (isCompact ? "-107" : "0") + " callsubr endchar";
        var source = isCompact
            ? PdfRedactionGlyphNameTests.Source(Secret, Simple("Type1", "/Encoding << /Differences [1 /A] >>"), Described("FontFile3"), GeneratedFonts.Compact(["A"], false, programs: new Dictionary<int, string> { [1] = letter }, own: subrs), "/Subtype /Type1C")
            : Source(FontPrograms.Type1([.. subrs.Select(CharStringAssembler.Type1)], [(".notdef", CharStringAssembler.Type1("0 500 hsbw endchar")), ("A", CharStringAssembler.Type1("0 500 hsbw " + letter))]).Program);

        Assert.Equal(["unreadable drawing operation skipped"], Rendered(source).Gaps);
    }

    private const string Closed = "mark currentfile closefile\n";
    private const string Defined = "end\nend\nreadonly put\nnoaccess put\ndup/FontName get exch definefont pop\n";

    // How fonts end; the page draws a code that no glyph has, which says whether the font was read to its end.
    [Theory]
    [InlineData(Defined + "dup/CharStrings /Courier findfont/CharStrings get put\ndup/FontName get exch definefont pop\n" + Closed, "\n0000\ncleartomark\n")]
    [InlineData("end end\nreadonly put\nput\ndup/FontName get exch definefont pop\n " + Closed, "\n0000\ncleartomark\n{restore}if\n")]
    [InlineData(Defined + Closed, "\n0000\ncleartomark\r{restore}if")]
    [InlineData(Defined + Closed, "cleartomark\n")]
    [InlineData(Defined + Closed, "")]
    [InlineData(Defined + "mark currentfile closefile", "0000cleartomark")]
    [InlineData(Defined, "")]
    public void A_usual_end_of_a_font_is_not_reported(string end, string trailer)
    {
        var (cipher, after) = (Cipher(List(Entry(".notdef"), Entry("A", Square)) + end), Encoding.ASCII.GetBytes(trailer));
        byte[] pfb = [.. FontPrograms.Segment(1, Clear), .. FontPrograms.Segment(2, cipher), .. FontPrograms.Segment(1, after), 0x80, 3];
        byte[] hex = [.. Clear, .. Encoding.ASCII.GetBytes(Convert.ToHexString(cipher)), .. after];

        foreach (var program in new[] { pfb, hex, [.. Clear, .. cipher, .. after] })
        {
            var source = PdfRedactionGlyphNameTests.Source(Secret, Simple("Type1", "/Encoding << /Differences [1 /A /missing] >>"), Described("FontFile"), program, "", "0102");
            var codes = Codes(Redacted(source));
            Assert.DoesNotContain(Unreadable, codes);
            Assert.DoesNotContain(TextRemains, codes);
            Assert.Empty(Rendered(source).Gaps);
        }
    }

    // What follows the list of glyphs is compared with the removed text, and reported when it may give a glyph without showing its name.
    [Theory]
    [InlineData(Defined + "dup/" + Secret + " get pop\n" + Closed, true, false)]
    [InlineData(Defined + "/T_O_P_S_E_C_R_E_T exch def\n" + Closed, true, false)]
    [InlineData("end\n2 index /CharStrings 1 dict dup begin\n/" + Secret + " 5 RD xxxxx ND\n" + Defined + Closed, true, false)]
    [InlineData("/" + Secret + " 8#5 RD xxxxx ND\n" + Defined + Closed, true, true)]
    [InlineData(Defined + "% " + Secret + "\n" + Closed, true, false)]
    [InlineData(Defined + Closed + "% " + Secret + "\n", true, false)]
    [InlineData(Defined + "(" + Secret + ") cvn pop\n" + Closed, true, true)]
    [InlineData(Defined + "<544F50534543524554> cvn pop\n" + Closed, false, true)]
    [InlineData(Defined + "currentfile eexec\n0a1b2c3d4e5f\n" + Closed, false, true)]
    [InlineData(Defined + Secret + "\n" + Closed, false, true)]
    [InlineData(Defined + "mark currentfile closefile" + Secret, false, true)]
    public void What_follows_the_list_of_glyphs_is_compared_or_reported(string end, bool isCompared, bool isUnread)
    {
        var cipher = Cipher(List(Entry(".notdef"), Entry("A", Square)) + end);

        foreach (var program in new byte[][] { [.. Clear, .. cipher, .. Zeros], [.. FontPrograms.Segment(1, Clear), .. FontPrograms.Segment(2, cipher), .. FontPrograms.Segment(1, Zeros), 0x80, 3] })
        {
            var codes = Codes(Redacted(Source(program)));
            Assert.Equal(isCompared, codes.Contains(TextRemains));
            Assert.Equal(isUnread, codes.Contains(Unreadable));
        }
    }

    [Fact]
    public void An_end_without_end_is_reported()
    {
        var text = List(Entry(".notdef"), Entry("A", Square)) + string.Concat(Enumerable.Repeat("dup pop ", 200_000)) + Closed;

        AssertUnread([.. Clear, .. Cipher(text), .. Zeros]);
    }

    [Theory]
    [InlineData("% " + Secret + "\n", "", "")]
    [InlineData("/Notice (a (b) " + Secret + ") def\n", "", "")]
    [InlineData("/Subrs 1 array\ndup 0 4 RD (((( NP\n% " + Secret + "\n", "", "")]
    [InlineData("", "% " + Secret + "\n", "")]
    [InlineData("", "", "% " + Secret + "\n")]
    public void The_comments_and_strings_of_the_encrypted_part_are_compared(string before, string between, string after)
    {
        var codes = Codes(Redacted(Source([.. Clear, .. Cipher(before + List(Entry(".notdef"), between, Entry("A", Square)) + after + Close), .. Zeros])));

        Assert.Contains(TextRemains, codes);
        Assert.DoesNotContain(Unreadable, codes);
    }

    // The word that starts the encrypted part may be cut, missing, or stand earlier in the clear text.
    [Theory]
    [InlineData("currentfile ee", "xec\n")]
    [InlineData("/Notice (TOPSECRET) def\n", "")]
    [InlineData("% for eexec\n/Notice (TOPSECRET) def\n", "currentfile eexec\n")]
    [InlineData("systemdict /eexec known not {stop} if\n/Notice (TOP", "SECRET) def\ncurrentfile eexec\n")]
    [InlineData("/Font", "Name /TOPSECRET def\ncurrentfile eexec\n")]
    [InlineData("/FontName /TOP", "SECRET def\ncurrentfile eexec\n")]
    public void The_encrypted_part_of_a_font_cut_in_segments_is_kept_as_it_is(string first, string second)
    {
        // The encrypted part looks like it has comments and texts.
        var encrypted = FontPrograms.Segment(2, Cipher(Glyphs("other")));
        Assert.True(encrypted.Contains((byte)'%') || encrypted.Contains((byte)'('));
        byte[] program = [.. FontPrograms.Segment(1, Encoding.ASCII.GetBytes(Header.Replace("currentfile eexec\n", first, StringComparison.Ordinal))), .. FontPrograms.Segment(1, Encoding.ASCII.GetBytes(second)), .. encrypted, .. FontPrograms.Segment(1, Zeros), 0x80, 3];
        var source = Source(program);
        var clean = DisplayedPrograms.Type1(program);
        var result = Redacted(source);

        Assert.True(clean.AsSpan().IndexOf(encrypted) > 0);
        Assert.Equal(-1, clean.AsSpan().IndexOf("SECRET"u8));
        Assert.Equal(program.Length, clean.Length);
        Assert.DoesNotContain(Unreadable, Codes(result));
        Assert.DoesNotContain(TextRemains, Codes(result));
        Assert.Contains(Pixels(source), b => b < 128);
        Assert.Equal(Pixels(source), Pixels(result.Pdf));
    }

    [Fact]
    public void An_encrypted_part_without_a_clear_text_is_kept_as_it_is()
    {
        byte[] program = [.. FontPrograms.Segment(2, Cipher()), .. FontPrograms.Segment(1, Zeros), 0x80, 3];

        Assert.Equal(program[..^2], DisplayedPrograms.Type1(program)[..^2]);
        AssertRead(program);
    }

    [Fact]
    public void A_length_that_stops_inside_the_end_of_the_line_is_read()
    {
        var clear = Encoding.ASCII.GetBytes(Header.Replace("eexec\n", "eexec\r\n", StringComparison.Ordinal));

        AssertRead([.. clear, .. Cipher(), .. Zeros], $"/Length1 {clear.Length - 1} /Length2 {Cipher().Length + 1} /Length3 {Zeros.Length}");
    }
}
