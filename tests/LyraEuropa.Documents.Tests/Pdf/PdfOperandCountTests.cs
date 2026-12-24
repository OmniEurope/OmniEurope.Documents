// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Rendering;
using LyraEuropa.Documents.Pdf.Text;
using static LyraEuropa.Documents.Tests.Pdf.RedactionPdf;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>An operator takes its last operands: one too many before them changes nothing, for whoever reads the content.</summary>
public sealed class PdfOperandCountTests
{
    // Everything a page can draw, one operator on each line.
    private const string Drawing = """
        q
        0.5 0.5 0.5 rg
        10 150 30 20 re
        f
        0 0 1 RG
        3 w
        1 J
        1 j
        5 M
        [6 3] 1 d
        10 100 m
        60 120 l
        70 130 80 140 90 100 c
        95 90 100 80 v
        110 70 120 100 y
        S
        [] 0 d
        0.2 G
        0.7 g
        10 60 20 20 re
        B
        0 1 1 0 K
        1 0 1 0 k
        40 60 20 20 re
        b*
        /DeviceRGB cs
        1 0 0 sc
        70 60 20 20 re
        f*
        /DeviceRGB CS
        0 1 0 SC
        0 0.5 1 scn
        1 0.5 0 SCN
        100 60 20 20 re
        B*
        /G1 gs
        130 60 20 20 re
        f
        Q
        q
        1 0 0 1 120 120 cm
        /X1 Do
        Q
        /Span BMC
        /Span << /MCID 0 >> BDC
        BT
        /F1 12 Tf
        1 Tc
        2 Tw
        90 Tz
        14 TL
        1 Ts
        0 Tr
        1 0 0 1 10 40 Tm
        (Ab c) Tj
        60 0 Td
        [(De) -200 (f)] TJ
        5 -12 TD
        (Gh) '
        3 1 (I j) "
        T*
        (K) Tj
        ET
        EMC
        EMC
        """;

    private const string Resources = "<< /Font << /F1 7 0 R >> /XObject << /X1 8 0 R /Other 9 0 R >> /ExtGState << /G1 << /ca 0.5 >> >> >>";

    public static TheoryData<string> Excess => ["(x)", "9", "/Other", "[1 2]", "9 8 7 6 5 4 3"];

    [Theory]
    [MemberData(nameof(Excess))]
    public void An_operand_too_many_changes_neither_the_drawing_nor_the_text(string excess)
    {
        var lines = Drawing.ReplaceLineEndings("\n").Split('\n');
        var expected = PdfDocument.Open(Page(string.Join('\n', lines))).GetPage(1);

        var actual = PdfDocument.Open(Page(string.Join('\n', lines.Select(l => excess + " " + l)))).GetPage(1);

        Assert.Equal(expected.Letters.Select(l => (l.Value, l.X, l.Y)), actual.Letters.Select(l => (l.Value, l.X, l.Y)));
        Assert.Equal(Render(expected), Render(actual));
        Assert.Equal(expected.Images.Select(i => i.Bounds), actual.Images.Select(i => i.Bounds));
    }

    [Theory]
    [InlineData("(x) 1 0 0 1 60 20 Tm (TOPSECRET) Tj")]
    [InlineData("9 60 20 Td (TOPSECRET) Tj")]
    [InlineData("/F1 60 20 TD (TOPSECRET) Tj")]
    [InlineData("60 100 Td 0 80 TL T* (TOPSECRET) Tj")]
    [InlineData("60 100 Td 0 80 TL (x) (TOPSECRET) '")]
    [InlineData("0 60 100 Td 80 TL 9 0 0 (TOPSECRET) \"")]
    [InlineData("0 /F1 12 Tf 60 20 Td (TOPSECRET) Tj")]
    [InlineData("60 100 Td 0 -80 Ts (TOPSECRET) Tj")]
    public void A_text_under_an_area_leaves_whatever_operand_comes_before_those_that_place_it(string text)
    {
        var source = TwoPages(Public + "BT /F1 12 Tf " + text + " ET", Public, FontOnly, []);

        AssertGone(source, Redact(source, new PdfRedaction(1, new PdfRectangle(50, 10, 200, 45))));
    }

    [Theory]
    [InlineData("/None /X1 Do")]
    [InlineData("/Other /X1 Do")]
    [InlineData("(x) 1 0 0 1 0 0 cm /X1 Do")]
    [InlineData("/Other /G1 gs /X1 Do")]
    public void A_drawing_under_an_area_leaves_whatever_name_comes_before_its_own(string draws)
    {
        var source = TwoPages(Public + draws, Public, Resources, [SecretForm(), Raw(FormHead + OwnFont, "BT /F1 12 Tf 10 100 Td (Seen) Tj ET")]);

        AssertGone(source, Redact(source));
    }

    [Fact]
    public void An_operator_gets_the_operands_it_takes_and_an_unknown_one_all_of_them()
    {
        ContentOperation[] operations = [.. ContentStreamReader.Read(RawPdf.Ascii("1 2 3 Td 5 w (a) q 1 2 what 1 0 0 1 Tm 9 /P1 scn"))];

        Assert.Equal(["2 3 Td", "5 w", "q", "1 2 what", "1 0 0 1 Tm", "9 /P1 scn"], ContentStreamWriter.ToText(operations).TrimEnd('\n').Split('\n'));
    }

    private static byte[] Render(PdfPage page) => PdfRenderer.Render(page, new PdfRenderOptions { Dpi = 72 }, TestContext.Current.CancellationToken).Image.Pixels;

    private static byte[] Page(string content) => TwoPages(content, Public, Resources,
    [
        Raw("/Type /XObject /Subtype /Image /Width 1 /Height 1 /ColorSpace /DeviceGray /BitsPerComponent 8", "U"),
        Raw(FormHead, "1 0 0 rg 0 0 200 200 re f"),
    ]);
}
