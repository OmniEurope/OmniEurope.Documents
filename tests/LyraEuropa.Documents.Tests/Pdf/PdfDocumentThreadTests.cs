// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Forms;
using LyraEuropa.Documents.Pdf.Rendering;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>Several threads may read one document at once: each gets what it would get alone.</summary>
public sealed class PdfDocumentThreadTests
{
    private const int Pages = 12;
    private const int Threads = 6;
    private const int Rounds = 6;

    private static byte[] Source()
    {
        var kids = string.Concat(Enumerable.Range(9, Pages).Select(i => $"{i} 0 R "));
        var fields = string.Concat(Enumerable.Range(9 + Pages, Pages).Select(i => $"{i} 0 R "));
        return RawPdf.Objects(
        [
            $"<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [{fields}] /DA (/F1 9 Tf 0 g) /DR << /Font << /F1 7 0 R >> >> >> >>",
            $"<< /Type /Pages /Kids [{kids}] /Count {Pages} >>",
            RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 90 90]", RawPdf.Ascii(string.Concat(Enumerable.Repeat("/Own Do 0 0 1 1 re f\n", 200)))),
            RawPdf.Stream("/Type /XObject /Subtype /Image /Width 6 /Height 1 /ColorSpace 8 0 R /BitsPerComponent 8", RawPdf.Ascii("needed")),
            "<< /Type /Font /Subtype /Type3 /FontBBox [0 0 9 9] /FontMatrix [1 0 0 1 0 0] /CharProcs << /a 6 0 R >> /Encoding << /Differences [97 /a] >> /FirstChar 97 /LastChar 97 /Widths [9] >>",
            RawPdf.Stream("", RawPdf.Ascii("9 0 d0 /Own Do")),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "/DeviceGray",
            .. Enumerable.Range(0, Pages).Select(i => $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 90 90] /Contents {9 + (2 * Pages) + i} 0 R /Annots [{9 + Pages + i} 0 R] /Resources << /XObject << /F 3 0 R /Own 4 0 R >> /Font << /T 5 0 R /F1 7 0 R >> >> >>"),
            .. Enumerable.Range(0, Pages).Select(i => $"<< /Type /Annot /Subtype /Widget /Rect [1 1 9 9] /FT /Tx /T (f{i}) /V (value {i}) >>"),
            .. Enumerable.Range(0, Pages).Select(i => RawPdf.Stream("", RawPdf.Ascii($"q 30 0 0 30 9 9 cm /F Do Q BT /T 9 Tf (a) Tj /F1 9 Tf 9 50 Td (page {i}) Tj ET"))),
        ]);
    }

    public static TheoryData<string> Kinds => ["plain", "encrypted", "compressed"];

    private static byte[] Source(string kind) => kind switch
    {
        "encrypted" => PdfEditor.Encrypt(PdfDocument.Open(Source()), new PdfEncryption("", "owner")),
        "compressed" => PdfCompressor.Compress(PdfDocument.Open(Source())),
        _ => Source(),
    };

    // Each reading starts with nothing loaded: all of them ask for the same objects at the same time.
    [Theory]
    [MemberData(nameof(Kinds))]
    public void Threads_that_split_one_document_make_the_same_files(string kind) =>
        Together(Source(kind), document => PdfEditor.Split(document).Select(Convert.ToHexString));

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Threads_that_read_one_document_find_the_same_things(string kind) => Together(Source(kind), document =>
    [
        .. document.Pages.Select(p => p.Text),
        .. PdfForm.Read(document).Select(f => $"{f.Name}={f.Value}"),
        Convert.ToHexString(PdfRenderer.RenderToPng(document, 1)),
        .. PdfRedactor.FindText(document, "page 7").Select(r => r.ToString()),
    ]);

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Threads_that_rewrite_one_document_make_the_same_files(string kind) => Together(Source(kind), document =>
    [
        Convert.ToHexString(PdfRedactor.Redact(document, [new PdfRedaction(3, new PdfRectangle(0, 40, 90, 70))]).Pdf),
        Convert.ToHexString(PdfCompressor.Compress(document)),
    ]);

    private static void Together(byte[] source, Func<PdfDocument, IEnumerable<string>> read)
    {
        var expected = read(PdfDocument.Open(source)).ToList();
        Assert.NotEmpty(expected);
        using var start = new Barrier(Threads);
        for (var round = 0; round < Rounds; round++)
        {
            var document = PdfDocument.Open(source);
            var results = new List<string>[Threads];
            var threads = Enumerable.Range(0, Threads).Select(i => new Thread(() =>
            {
                start.SignalAndWait();
                results[i] = Read(document, read);
            })).ToList();
            threads.ForEach(t => t.Start());
            threads.ForEach(t => t.Join());
            Assert.All(results, result => Assert.Equal(expected, result));
        }
    }

    // What a thread throws is what it found: the comparison shows it, instead of ending the process.
    private static List<string> Read(PdfDocument document, Func<PdfDocument, IEnumerable<string>> read)
    {
        try
        {
            return read(document).ToList();
        }
        catch (Exception exception)
        {
            return [exception.ToString()];
        }
    }
}
