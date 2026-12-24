// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Objects;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>Content the redaction has to carry through unchanged or refuse to follow: drawings that are not images or forms,
/// forms that do not touch an area, forms that draw themselves or cannot be decoded, and inline images next to removed text.</summary>
public sealed class PdfRedactionEdgeTests
{
    private const string Helvetica = "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>";

    private static readonly PdfRectangle TextArea = new(5, 95, 150, 115);

    private static PdfRedactionResult Redact(byte[] source) => PdfRedactor.Redact(PdfDocument.Open(source), [new PdfRedaction(1, TextArea)], RedactionPdf.Comparing);

    // Every decoded stream of the file, as Latin-1 text.
    private static string Streams(byte[] pdf)
    {
        var store = PdfDocument.Open(pdf).Store;
        var text = new StringBuilder();
        foreach (var number in store.ObjectNumbers)
        {
            if (store.Resolve(new PdfReference(number, 0)) is PdfStream stream)
            {
                text.Append(Encoding.Latin1.GetString(store.DecodeBytes(stream))).Append('\n');
            }
        }

        return text.ToString();
    }

    [Fact]
    public void An_inline_image_outside_the_areas_is_written_back_with_its_data_when_text_is_removed()
    {
        var source = RawPdf.Page(
            "BT /F1 12 Tf 10 100 Td (SECRET42) Tj ET\nq 10 0 0 10 150 20 cm BI /W 2 /H 2 /CS /G /BPC 8 ID ABCD\nEI Q",
            "/Font << /F1 5 0 R >>",
            string.Empty,
            Helvetica);

        var result = Redact(source);

        Assert.Equal("SECRET42", result.RemovedText);
        var content = Streams(result.Pdf);
        Assert.DoesNotContain("SECRET", content, StringComparison.Ordinal);
        Assert.Contains("BI\n/W 2\n/H 2\n/CS /G\n/BPC 8\nID ABCD\nEI", content, StringComparison.Ordinal);
        Assert.Equal(0, result.RemovedImages + result.BlankedImages);
    }

    [Fact]
    public void An_empty_string_shown_without_any_font_is_kept_while_other_text_is_removed()
    {
        var source = RawPdf.Page(
            "BT 10 100 Td () Tj ET\nBT /F1 12 Tf 10 100 Td (SECRET42) Tj ET",
            "/Font << /F1 5 0 R >>",
            string.Empty,
            Helvetica);

        var result = Redact(source);

        Assert.Equal("SECRET42", result.RemovedText);
        Assert.DoesNotContain("SECRET", Streams(result.Pdf), StringComparison.Ordinal);
    }

    [Fact]
    public void A_drawing_that_is_not_an_xobject_of_the_page_or_not_an_image_or_form_is_left_alone()
    {
        var source = RawPdf.Page(
            "/Absent Do\n/Ps Do\nBT /F1 12 Tf 10 100 Td (SECRET42) Tj ET",
            "/Font << /F1 5 0 R >> /XObject << /Ps 6 0 R >>",
            string.Empty,
            Helvetica,
            RawPdf.Stream("/Type /XObject /Subtype /PS", RawPdf.Ascii("%!")));

        var result = Redact(source);

        var content = Streams(result.Pdf);
        Assert.Contains("/Absent Do", content, StringComparison.Ordinal);
        Assert.Contains("/Ps Do", content, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", content, StringComparison.Ordinal);
        Assert.Equal(0, result.RemovedImages + result.BlankedImages);
    }

    [Fact]
    public void A_form_outside_every_area_is_kept_untouched()
    {
        var source = RawPdf.Page(
            "/Fm1 Do\nBT /F1 12 Tf 10 100 Td (SECRET42) Tj ET",
            "/Font << /F1 5 0 R >> /XObject << /Fm1 6 0 R >>",
            string.Empty,
            Helvetica,
            RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 40 40] /Resources << /Font << /F1 5 0 R >> >>", RawPdf.Ascii("BT /F1 12 Tf 150 150 Td (OUTSIDE) Tj ET")));

        var result = Redact(source);

        var content = Streams(result.Pdf);
        Assert.Contains("(OUTSIDE)", content, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", content, StringComparison.Ordinal);
        Assert.Equal("SECRET42", result.RemovedText);
    }

    [Fact]
    public void A_form_drawing_itself_under_an_area_is_dropped_and_reported()
    {
        var source = RawPdf.Page(
            "/Fm1 Do",
            "/XObject << /Fm1 5 0 R >>",
            string.Empty,
            RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 200 200] /Resources << /XObject << /Fm1 5 0 R >> >>", RawPdf.Ascii("/Fm1 Do")));

        var result = Redact(source);

        Assert.Contains(result.GapDetails, g => g.Code == "RedactFormsNestedTooDeep");
        Assert.Equal(0, result.RemovedGlyphs);
    }

    // The image is beside the area: either its size covers a text some viewers show, or a reader that stops at the first EI
    // takes the text after it for a string left open.
    [Theory]
    [InlineData("BI /W 54 /H 1 /BPC 8 /CS /G ID x EI Q BT /F1 12 Tf 10 20 Td (TOPSECRET) Tj ET 0 0 m n EI Q")]
    [InlineData("BI /W 4 /H 2 /BPC 8 /CS /G ID a EI (bc EI Q BT /F1 12 Tf 10 20 Td (TOPSECRET) Tj ET")]
    public void An_inline_image_that_holds_its_own_end_is_refused_beside_an_area(string image)
    {
        var source = RedactionPdf.TwoPages("q 10 0 0 10 10 160 cm " + image, "0 g", RedactionPdf.FontOnly, []);

        foreach (var options in new[] { new PdfRedactionOptions(), RedactionPdf.Comparing })
        {
            Assert.Throws<PdfRedactionException>(() => PdfRedactor.Redact(PdfDocument.Open(source), [new PdfRedaction(1, RedactionPdf.Area)], options));
        }
    }

    [Fact]
    public void A_form_that_cannot_be_decoded_under_an_area_is_dropped_and_reported()
    {
        var source = RawPdf.Page(
            "/Fm1 Do",
            "/XObject << /Fm1 5 0 R >>",
            string.Empty,
            RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 200 200] /Filter /FlateDecode", RawPdf.Ascii("this is not a deflate stream")));

        var result = Redact(source);

        Assert.Contains(result.GapDetails, g => g.Code == "RedactUndecodableForms");
        Assert.DoesNotContain("not a deflate", Streams(result.Pdf), StringComparison.Ordinal);
    }
}
