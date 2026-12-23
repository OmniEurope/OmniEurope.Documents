// SPDX-License-Identifier: EUPL-1.2
using System.IO.Compression;
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>Two-page documents that show a secret under an area, in every form a drawing can take, and what the tests of the
/// redaction look for in the result.</summary>
internal static class RedactionPdf
{
    internal const string Secret = "TOPSECRET";
    internal const string Helvetica = "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>";
    internal const string StillDrawn = "RedactContentStillDrawnElsewhere";
    internal const string TextRemains = "RedactTextRemainsElsewhere";
    internal const string MetadataRemoved = "RedactMetadataRemoved";
    internal const string EmbeddedKept = "RedactEmbeddedFilesKept";

    // The secret is drawn between y = 10 and y = 40 in every document of these tests.
    internal static readonly PdfRectangle Area = new(0, 0, 200, 45);
    internal static readonly PdfRectangle TopHalf = new(0, 25, 200, 45);

    internal const string FormHead = "/Type /XObject /Subtype /Form /BBox [0 0 200 200] ";
    internal const string TilingHead = "/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 100 40] /XStep 100 /YStep 40 ";
    internal const string OwnFont = "/Resources << /Font << /F1 7 0 R >> >>";
    internal const string FontOnly = "<< /Font << /F1 7 0 R >> >>";
    internal const string WithForm = "<< /Font << /F1 7 0 R >> /XObject << /X1 8 0 R >> >>";
    internal const string SecretText = "BT /F1 12 Tf 10 20 Td (TOPSECRET) Tj ET";
    internal const string Public = "BT /F1 12 Tf 10 150 Td (Public) Tj ET\n";
    internal const string DrawImage = "q 90 0 0 30 10 10 cm /X1 Do Q";
    internal const string FillPattern = "/Pattern cs /P1 scn 0 0 100 40 re f";
    internal const string GlyphOfText = "1000 0 0 0 1000 1000 d1 BT /F1 200 Tf (TOPSECRET) Tj ET";
    internal const string MaskGroup = "/Group << /S /Transparency /CS /DeviceGray >>";

    internal static byte[] SecretForm(string extra = "") => Raw(FormHead + OwnFont + extra, SecretText);

    // 9 x 2 grey pixels: the first row spells the secret, the second does not.
    internal static byte[] SecretImage(string extra = "") =>
        Raw("/Type /XObject /Subtype /Image /Width 9 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8 " + extra, "TOPSECRETpublicrow");

    internal static byte[] Raw(string dictionary, string data) => RawPdf.Stream(dictionary, RawPdf.Ascii(data));

    internal static string Annotation(string subtype, string rect, string entries) => $"<< /Type /Annot /Subtype /{subtype} /Rect [{rect}] {entries} >>";

    internal const string InArea = "10 10 90 30";
    internal const string Outside = "100 100 120 120";

    // Two pages with contents 5 and 6; object 7 is Helvetica, the extra objects start at 8.
    internal static byte[] TwoPages(string first, string second, string resources, object[] extra, bool inherited = false, string page1 = "", string page2 = "", string catalog = "")
    {
        var (onTree, onPage) = inherited ? ("/Resources " + resources, "") : ("", "/Resources " + resources);
        return RawPdf.Objects(
        [
            "<< /Type /Catalog /Pages 2 0 R " + catalog + " >>",
            "<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 " + onTree + " >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 5 0 R " + onPage + page1 + " >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 6 0 R " + onPage + page2 + " >>",
            Raw("", first),
            Raw("", second),
            Helvetica,
            .. extra,
        ]);
    }

    // Everything beside the pages is kept, and compared with the removed text.
    internal static readonly PdfRedactionOptions Comparing = new() { KeepOnlyDisplayedContent = false };

    /// <summary>Redacts by comparing; the same document written with what its pages display holds the secret nowhere
    /// either, unless the pages still show it and the gaps say so.</summary>
    internal static PdfRedactionResult Redact(byte[] source, params PdfRedaction[] areas)
    {
        areas = areas.Length == 0 ? [new PdfRedaction(1, Area)] : areas;
        var displayed = PdfRedactor.Redact(PdfDocument.Open(source), areas);
        if (PdfLeakScan.Find(displayed.Pdf, Secret).Count > 0)
        {
            Assert.Contains(displayed.GapDetails, g => g.Code is StillDrawn or TextRemains or "RedactSimilarTextKept");
        }

        return PdfRedactor.Redact(PdfDocument.Open(source), areas, Comparing);
    }

    internal static void AssertGone(byte[] source, PdfRedactionResult result)
    {
        Assert.NotEmpty(PdfLeakScan.Find(source, Secret));
        Assert.Equal([], PdfLeakScan.Find(result.Pdf, Secret));
        Assert.DoesNotContain(result.GapDetails, g => g.Code is StillDrawn or TextRemains);
    }

    internal static string Type3(string glyph, string resources = "/Font << /F1 7 0 R >>") =>
        "<< /Type /Font /Subtype /Type3 /FontBBox [0 0 1000 1000] /FontMatrix [0.001 0 0 0.001 0 0] /CharProcs << /a " + glyph + " >> "
        + "/Encoding << /Type /Encoding /Differences [97 /a] >> /FirstChar 97 /LastChar 97 /Widths [1000] /Resources << " + resources + " >> >>";

    internal static byte[] Deflated(string content)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal))
        {
            zlib.Write(RawPdf.Ascii(content));
        }

        return output.ToArray();
    }
}
