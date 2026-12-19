// SPDX-License-Identifier: EUPL-1.2
using System.Text.RegularExpressions;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Text;
using LyraEuropa.Documents.Pdf.Writing;
using LyraEuropa.Documents.Pdf;

namespace LyraEuropa.Documents.Tests.Pdf;

public sealed class PdfOverlayTests
{
    private static readonly byte[] Png = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Images", "rgb.png"));

    [Fact]
    public void Text_is_added_at_its_position_on_the_selected_pages_only()
    {
        var original = Pages("Contenu 1", "Contenu 2");

        var stamped = PdfStamper.AddText(original, "Copie conforme", 200, 300, new PdfTextOverlayOptions { Pages = [2], Size = 10, Opacity = 0.5 });

        Assert.Equal(original, stamped[..original.Length]);
        var document = PdfDocument.Open(stamped);
        Assert.DoesNotContain("Copie conforme", document.GetPage(1).Text, StringComparison.Ordinal);
        Assert.Contains("Copie conforme", document.GetPage(2).Text, StringComparison.Ordinal);
        Assert.Contains("Contenu 2", document.GetPage(2).Text, StringComparison.Ordinal);
        var first = document.GetPage(2).Letters.First(l => l.Value == "C" && l.FontSize < 12);
        Assert.Equal(200, first.X, 3);
        Assert.Equal(841.89 - 300, first.Y, 3);
    }

    [Fact]
    public void Rotated_text_runs_along_its_angle()
    {
        var stamped = PdfStamper.AddText(Pages("Corps"), "Vertical", 50, 500, new PdfTextOverlayOptions { Rotation = 90 });

        var letters = PdfDocument.Open(stamped).GetPage(1).Letters.Where(l => l.Rotation != 0).ToList();
        Assert.Equal("Vertical", string.Concat(letters.Select(l => l.Value)));
        Assert.True(letters[^1].Y > letters[0].Y);
    }

    [Fact]
    public void A_page_outside_the_document_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfStamper.AddText(Pages("Un"), "x", 10, 10, new PdfTextOverlayOptions { Pages = [2] }));
    }

    [Fact]
    public void An_image_is_stamped_once_on_the_selected_pages_only()
    {
        var stamped = PdfStamper.StampImage(Pages("Un", "Deux", "Trois"), Png, new PdfImageStampOptions { Pages = [1, 3], Width = 100, Anchor = PdfPageAnchor.BottomRight, Opacity = 0.4 });

        var document = PdfDocument.Open(stamped);
        Assert.Single(document.GetPage(1).Images);
        Assert.Empty(document.GetPage(2).Images);
        Assert.Single(document.GetPage(3).Images);
        var bounds = document.GetPage(1).Images[0].Bounds;
        Assert.Equal(595.28 - 36 - 100, bounds.Left, 3);
        Assert.Equal(36, bounds.Bottom, 3);
        Assert.Equal(100, bounds.Width, 3);
        Assert.Equal(1, System.Text.Encoding.Latin1.GetString(stamped).Split("/Subtype /Image").Length - 1);
    }

    [Fact]
    public void An_image_goes_at_an_explicit_position_and_size()
    {
        var stamped = PdfStamper.StampImage(Pages("Un"), Png, new PdfImageStampOptions { X = 20, Y = 30, Width = 50, Height = 40 });

        var bounds = PdfDocument.Open(stamped).GetPage(1).Images[0].Bounds;
        Assert.Equal(new PdfRectangle(20, 841.89 - 70, 70, 841.89 - 30), bounds with
        {
            Left = Math.Round(bounds.Left, 2), Bottom = Math.Round(bounds.Bottom, 2), Right = Math.Round(bounds.Right, 2), Top = Math.Round(bounds.Top, 2),
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_watermark_is_centred_diagonally_on_every_page(bool behind)
    {
        var stamped = PdfStamper.Watermark(Pages("Un", "Deux"), "CONFIDENTIEL", new PdfWatermarkOptions { Behind = behind });

        var document = PdfDocument.Open(stamped);
        foreach (var page in document.Pages)
        {
            var letters = page.Letters.Where(l => Math.Abs(l.Rotation - 45) < 0.5).ToList();
            Assert.Equal("CONFIDENTIEL", string.Concat(letters.Select(l => l.Value)));
            var box = letters.Select(l => l.BoundingBox).Aggregate((a, b) => a.Union(b));
            Assert.InRange((box.Left + box.Right) / 2, (595.28 / 2) - 2, (595.28 / 2) + 2);
            Assert.InRange((box.Bottom + box.Top) / 2, (841.89 / 2) - 2, (841.89 / 2) + 2);
            Assert.True(box.Width > 595.28 * 0.6);
        }

        Assert.Contains("Deux", document.GetPage(2).Text, StringComparison.Ordinal);
        var content = System.Text.Encoding.Latin1.GetString(document.GetPage(1).ContentBytes());
        Assert.Equal(behind, content.IndexOf("/OEStamp", StringComparison.Ordinal) < content.IndexOf("/F1 ", StringComparison.Ordinal));
    }

    [Fact]
    public void A_rewritten_watermark_leaves_a_single_revision()
    {
        var builder = new PdfDocumentBuilder { Title = "Source" };
        var first = builder.AddPage();
        first.DrawText("Un", 72, 100, PdfFont.Sans, 14);
        builder.AddBookmark("Chapitre", first, 100);
        var original = builder.ToArray();

        var rewritten = PdfStamper.Watermark(original, "COPIE", new PdfWatermarkOptions { Incremental = false });

        var text = System.Text.Encoding.Latin1.GetString(rewritten);
        Assert.Equal(1, text.Split("%%EOF").Length - 1);
        var document = PdfDocument.Open(rewritten);
        Assert.Contains("COPIE", document.GetPage(1).Text, StringComparison.Ordinal);
        Assert.Contains("Un", document.GetPage(1).Text, StringComparison.Ordinal);
        Assert.Equal("Source", document.Information.Title);
        Assert.NotNull(document.Store.Get(document.Store.Catalog, "Outlines"));
    }

    [Fact]
    public void Redacting_a_string_removes_every_occurrence_and_keeps_its_neighbours()
    {
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage();
        page.DrawText("Client: Dupont, ville Lyon", 72, 100, PdfFont.Sans, 12);
        page.DrawText("Contact dupont@example.org", 72, 130, PdfFont.Sans, 12);
        builder.AddPage().DrawText("Signé DUPONT ici", 72, 100, PdfFont.Sans, 12);
        var document = PdfDocument.Open(builder.ToArray());

        var areas = PdfRedactor.FindText(document, "dupont", ignoreCase: true);
        var result = PdfRedactor.RedactText(document, "dupont", ignoreCase: true);

        Assert.Equal([1, 1, 2], areas.Select(a => a.PageNumber));
        var redacted = PdfDocument.Open(result.Pdf);
        var first = redacted.GetPage(1).Text;
        var second = redacted.GetPage(2).Text;
        Assert.DoesNotContain("upon", first, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("UPON", second, StringComparison.Ordinal);
        Assert.Contains("Client:", first, StringComparison.Ordinal);
        Assert.Contains(", ville Lyon", first, StringComparison.Ordinal);
        Assert.Contains("@example.org", first, StringComparison.Ordinal);
        Assert.Contains("Signé", second, StringComparison.Ordinal);
        Assert.Contains("ici", second, StringComparison.Ordinal);
        Assert.Equal(18, result.RemovedGlyphs);
        Assert.Empty(PdfRedactor.FindText(redacted, "dupont", ignoreCase: true));
    }

    [Fact]
    public void Redacting_a_pattern_spans_words_of_one_line()
    {
        var builder = new PdfDocumentBuilder();
        builder.AddPage().DrawText("IBAN FR76 3000 6000 0112 fin", 72, 100, PdfFont.Sans, 12);
        var document = PdfDocument.Open(builder.ToArray());

        var result = PdfRedactor.RedactText(document, new Regex(@"FR\d{2}( \d{4})+", RegexOptions.None, TimeSpan.FromSeconds(1)));

        var text = PdfDocument.Open(result.Pdf).GetPage(1).Text;
        Assert.DoesNotContain("3000", text, StringComparison.Ordinal);
        Assert.DoesNotContain("FR", text, StringComparison.Ordinal);
        Assert.Contains("IBAN", text, StringComparison.Ordinal);
        Assert.Contains("fin", text, StringComparison.Ordinal);
        Assert.Equal("FR76300060000112", result.RemovedText.Replace(" ", string.Empty, StringComparison.Ordinal));
    }

    [Fact]
    public void Searching_an_empty_string_is_refused()
    {
        var document = PdfDocument.Open(Pages("Un"));

        Assert.Throws<ArgumentException>(() => PdfRedactor.FindText(document, string.Empty));
    }

    private static byte[] Pages(params string[] texts)
    {
        var builder = new PdfDocumentBuilder();
        foreach (var text in texts)
        {
            builder.AddPage().DrawText(text, 72, 100, PdfFont.Sans, 14);
        }

        return builder.ToArray();
    }
}
