// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using LyraEuropa.Documents.Conversion;
using LyraEuropa.Documents.Imaging;
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Writing;
using LyraEuropa.Documents.Word;

namespace LyraEuropa.Documents.Tests.Conversion;

/// <summary>
/// PDF to Word, Markdown and HTML from the text layer. The input PDFs are written by the package itself (Word to PDF,
/// the PDF builder, images to PDF) and converted back; the structure of the result is compared with what was written.
/// The recognizer of scanned pages is a test double that returns fixed lines: the package ships no recognizer.
/// </summary>
public sealed class PdfToWordTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void A_word_written_pdf_comes_back_with_its_headings_paragraphs_runs_table_and_picture()
    {
        var result = PdfToWord.Convert(ReportPdf(), null, Token);

        var blocks = result.Document.Body;
        var paragraphs = blocks.OfType<WordParagraph>().ToList();
        Assert.Equal("Heading1", paragraphs[0].StyleId);
        Assert.Equal("Rapport annuel", paragraphs[0].Text);
        Assert.Contains(paragraphs, p => p.StyleId == "Heading2" && p.Text == "Chiffres");
        Assert.Contains(paragraphs, p => p.Text == LongText);
        var runs = paragraphs.Single(p => p.Text.StartsWith("Un mot", StringComparison.Ordinal)).Inlines.OfType<WordText>().ToList();
        Assert.Equal("important", Assert.Single(runs, r => r.Properties.Bold == true).Value);
        Assert.Equal("italique", Assert.Single(runs, r => r.Properties.Italic == true).Value);
        var table = Assert.Single(blocks.OfType<WordTable>());
        Assert.Equal(3, table.Rows.Count);
        Assert.All(table.Rows, r => Assert.Equal(3, r.Cells.Count));
        Assert.Equal(["Nom", "Ville", "Âge"], table.Rows[0].Cells.Select(c => c.Text));
        Assert.Equal(["Bob", "Lyon", "45"], table.Rows[2].Cells.Select(c => c.Text));
        Assert.Equal(3, table.Columns.Count);
        var picture = Assert.Single(paragraphs.SelectMany(p => p.Inlines).OfType<WordPicture>());
        Assert.Equal(120, picture.Width, 1);
        Assert.Equal(80, picture.Height, 1);
        Assert.Equal("image/png", picture.Image.ContentType);
        Assert.Empty(result.ScannedPages);
        Assert.Empty(result.Gaps);
    }

    [Fact]
    public void The_reading_order_puts_the_table_after_its_heading_and_the_picture_before_the_last_paragraph()
    {
        var blocks = PdfToWord.Convert(ReportPdf(), null, Token).Document.Body;

        var heading = blocks.FindIndex(b => b is WordParagraph { StyleId: "Heading2" });
        var table = blocks.FindIndex(b => b is WordTable);
        var picture = blocks.FindIndex(b => b is WordParagraph p && p.Inlines.OfType<WordPicture>().Any());
        var last = blocks.FindIndex(b => b.Text == "Dernier paragraphe.");
        Assert.Equal(heading + 1, table);
        Assert.Equal(table + 1, picture);
        Assert.Equal(picture + 1, last);
    }

    [Fact]
    public void Every_page_after_the_first_starts_on_a_new_page_unless_turned_off()
    {
        var pdf = ReportPdf();

        var breaks = PdfToWord.Convert(pdf, null, Token).Document.Body.OfType<WordParagraph>().SelectMany(p => p.Inlines).OfType<WordBreak>();
        var none = PdfToWord.Convert(pdf, new PdfWordOptions { PageBreaks = false }, Token).Document.Body.OfType<WordParagraph>().SelectMany(p => p.Inlines).OfType<WordBreak>();

        Assert.Equal(WordBreakKind.Page, Assert.Single(breaks).Kind);
        Assert.Empty(none);
    }

    [Fact]
    public void The_converted_document_saves_and_loads_as_a_docx()
    {
        var document = PdfToWord.Convert(ReportPdf(), null, Token).Document;

        var loaded = WordDocument.Load(document.ToArray());

        Assert.Equal("Rapport annuel", loaded.Body.OfType<WordParagraph>().First().Text);
        Assert.Single(loaded.Body.OfType<WordTable>());
    }

    [Fact]
    public void Markdown_shows_the_heading_the_emphasis_the_table_and_the_picture()
    {
        var result = PdfToMarkdown.Convert(ReportPdf(), null, null, Token);

        Assert.StartsWith("# Rapport annuel\n\n", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("## Chiffres\n", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("Un mot **important** au milieu et un *italique*.", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("| Nom | Ville | Âge |\n| --- | --- | --- |\n| Alice | Paris | 31 |\n| Bob | Lyon | 45 |", result.Markdown, StringComparison.Ordinal);
        Assert.Contains("![][image1]", result.Markdown, StringComparison.Ordinal);
        Assert.Equal("image/png", Assert.Single(result.Images).ContentType);
        Assert.Empty(result.ScannedPages);
    }

    [Fact]
    public void Html_shows_the_heading_the_emphasis_the_table_and_the_picture()
    {
        var result = PdfToHtml.Convert(ReportPdf(), null, null, Token);

        Assert.Matches("<h1[^>]*>(<strong>)?Rapport annuel(</strong>)?</h1>", result.Html);
        Assert.Matches("<h2[^>]*>(<strong>)?Chiffres(</strong>)?</h2>", result.Html);
        Assert.Contains("<strong>important</strong>", result.Html, StringComparison.Ordinal);
        Assert.Equal(1, Count(result.Html, "<table"));
        Assert.Equal(3, Count(result.Html, "<tr"));
        Assert.Contains(">Alice<", result.Html, StringComparison.Ordinal);
        Assert.Contains("<img", result.Html, StringComparison.Ordinal);
        Assert.Empty(result.ScannedPages);
    }

    [Fact]
    public void An_image_only_page_is_reported_scanned_with_its_gap_and_kept_as_a_picture()
    {
        var pdf = MixedPdf();

        var result = PdfToWord.Convert(pdf, null, Token);

        Assert.Equal([2], result.ScannedPages);
        Assert.Empty(result.RecognizedPages);
        var gap = Assert.Single(result.GapDetails);
        Assert.Equal("PdfToWordScannedPage", gap.Code);
        Assert.Equal(["2"], gap.Arguments);
        Assert.Equal("page 2 is a scanned image without text: kept as a picture, its text not recognized", gap.Message);
        Assert.Equal("page 2 numérisée sans texte : gardée comme image, son texte non reconnu", gap.Describe(CultureInfo.GetCultureInfo("fr-FR")));
        Assert.Equal([gap.Message], result.Gaps);
        Assert.Contains(result.Document.Body, b => b.Text.StartsWith("Texte de la première page", StringComparison.Ordinal));
        Assert.Single(result.Document.Body.OfType<WordParagraph>().SelectMany(p => p.Inlines).OfType<WordPicture>());
    }

    [Fact]
    public void Markdown_and_html_carry_the_scanned_pages_and_their_gap()
    {
        var pdf = MixedPdf();

        var markdown = PdfToMarkdown.Convert(pdf, null, null, Token);
        var html = PdfToHtml.Convert(pdf, null, null, Token);

        Assert.Equal([2], markdown.ScannedPages);
        Assert.Equal([2], html.ScannedPages);
        Assert.Contains(markdown.GapDetails, g => g.Code == "PdfToWordScannedPage");
        Assert.Contains(html.GapDetails, g => g.Code == "PdfToWordScannedPage");
        Assert.Single(markdown.Images);
    }

    [Fact]
    public void A_pdf_of_images_reports_every_page_as_scanned()
    {
        var png = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Images", "rgb.png"));

        var result = PdfToWord.Convert(ImagesToPdf.Convert([png, png]), null, Token);

        Assert.Equal([1, 2], result.ScannedPages);
        Assert.Equal(["1", "2"], result.GapDetails.Select(g => g.Arguments.Single()));
        Assert.Equal(2, result.Document.Body.OfType<WordParagraph>().SelectMany(p => p.Inlines).OfType<WordPicture>().Count());
    }

    [Fact]
    public void The_recognizer_is_called_for_the_scanned_pages_only_and_its_lines_become_paragraphs()
    {
        var called = new List<int>();
        var options = new PdfWordOptions
        {
            TextRecognizer = (page, _) =>
            {
                called.Add(page.Number);
                return
                [
                    new PdfRecognizedLine("Ligne reconnue coupée en fin de ligne par un trait d'u-", new PdfRectangle(72, 700, 400, 712)),
                    new PdfRecognizedLine("nion, puis la suite.", new PdfRectangle(72, 686, 300, 698)),
                    new PdfRecognizedLine("Un second paragraphe plus bas.", new PdfRectangle(72, 600, 300, 612)),
                ];
            },
        };

        var result = PdfToWord.Convert(MixedPdf(), options, Token);

        Assert.Equal([2], called);
        Assert.Equal([2], result.ScannedPages);
        Assert.Equal([2], result.RecognizedPages);
        Assert.Equal("PdfToWordRecognizedPage", Assert.Single(result.GapDetails).Code);
        var texts = result.Document.Body.Select(b => b.Text).ToList();
        Assert.Contains("Ligne reconnue coupée en fin de ligne par un trait d'union, puis la suite.", texts);
        Assert.Contains("Un second paragraphe plus bas.", texts);
        Assert.Empty(result.Document.Body.OfType<WordParagraph>().SelectMany(p => p.Inlines).OfType<WordPicture>());
    }

    [Fact]
    public void Running_headers_and_page_numbers_are_left_out_unless_kept()
    {
        var pdf = PagesWithFooter();

        var dropped = PdfToWord.Convert(pdf, null, Token).Document.Text;
        var kept = PdfToWord.Convert(pdf, new PdfWordOptions { KeepDecorations = true }, Token).Document.Text;

        Assert.DoesNotContain("Rapport interne", dropped, StringComparison.Ordinal);
        Assert.DoesNotContain("Page 2", dropped, StringComparison.Ordinal);
        Assert.Contains("Corps de la page 2", dropped, StringComparison.Ordinal);
        Assert.Contains("Rapport interne", kept, StringComparison.Ordinal);
        Assert.Contains("Page 2", kept, StringComparison.Ordinal);
    }

    [Fact]
    public void Lines_of_a_paragraph_are_joined_and_a_word_hyphenated_at_a_line_end_is_joined_again()
    {
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage();
        page.DrawText("Le texte de ce paragraphe continue sur la ligne sui-", 72, 100, PdfFont.Serif, 11);
        page.DrawText("vante, puis se termine Jean-", 72, 113.5, PdfFont.Serif, 11);
        page.DrawText("Pierre en fin.", 72, 127, PdfFont.Serif, 11);

        var paragraph = Assert.Single(PdfToWord.Convert(builder.ToArray(), null, Token).Document.Body);

        Assert.Equal("Le texte de ce paragraphe continue sur la ligne suivante, puis se termine Jean-Pierre en fin.", paragraph.Text);
    }

    [Fact]
    public void Two_columns_of_running_text_side_by_side_are_no_table()
    {
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage();
        for (var i = 0; i < 8; i++)
        {
            page.DrawText($"ligne {i} de la colonne de gauche", 72, 100 + (i * 14), PdfFont.Serif, 11);
            page.DrawText($"ligne {i} de la colonne de droite", 320, 100 + (i * 14), PdfFont.Serif, 11);
        }

        var result = PdfToWord.Convert(builder.ToArray(), null, Token);

        Assert.Empty(result.Document.Body.OfType<WordTable>());
        Assert.Contains("ligne 7 de la colonne de droite", result.Document.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Aligned_columns_are_a_table_only_when_tables_are_detected()
    {
        var pdf = TablePdf();

        var table = Assert.Single(PdfToWord.Convert(pdf, null, Token).Document.Body.OfType<WordTable>());
        var none = PdfToWord.Convert(pdf, new PdfWordOptions { DetectTables = false }, Token).Document.Body;

        Assert.Equal(["Produit", "Prix"], table.Rows[0].Cells.Select(c => c.Text));
        Assert.Equal(["Pommes", "2,50"], table.Rows[1].Cells.Select(c => c.Text));
        Assert.Equal(["Poires", "3,10"], table.Rows[2].Cells.Select(c => c.Text));
        Assert.Empty(none.OfType<WordTable>());
    }

    [Fact]
    public void A_cancelled_token_stops_the_conversion()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var pdf = ReportPdf();

        Assert.Throws<OperationCanceledException>(() => PdfToWord.Convert(pdf, null, source.Token));
        Assert.Throws<OperationCanceledException>(() => PdfToMarkdown.Convert(pdf, null, null, source.Token));
        Assert.Throws<OperationCanceledException>(() => PdfToHtml.Convert(pdf, null, null, source.Token));
    }

    private const string LongText = "Premier paragraphe du rapport avec un texte assez long pour passer sur plusieurs lignes dans la page, afin de vérifier que les lignes d'un même bloc sont bien jointes en un seul paragraphe.";

    // A Word document with two headings, a long paragraph, bold and italic runs, a 3 x 3 table, a picture and a
    // second page, written to PDF by the package.
    private static byte[] ReportPdf()
    {
        var png = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Images", "rgb.png"));
        var document = new WordDocument();
        document.AddHeading("Rapport annuel", 1);
        document.AddParagraph(LongText);
        document.AddParagraph("Un mot ").AddText("important", new WordRunProperties { Bold = true }).AddText(" au milieu et un ")
            .AddText("italique", new WordRunProperties { Italic = true }).AddText(".");
        document.AddHeading("Chiffres", 2);
        var table = new WordTable(150, 150, 150);
        table.AddRow("Nom", "Ville", "Âge");
        table.AddRow("Alice", "Paris", "31");
        table.AddRow("Bob", "Lyon", "45");
        document.AddTable(table);
        document.AddParagraph().Add(new WordPicture(WordImage.FromBytes(png), 120, 80));
        document.AddParagraph("Dernier paragraphe.");
        document.AddPageBreak();
        document.AddParagraph("Deuxième page.");
        return WordToPdf.Convert(document, null, Token).Pdf;
    }

    // A text page followed by a page made of one image.
    private static byte[] MixedPdf()
    {
        var builder = new PdfDocumentBuilder();
        builder.AddPage().DrawText("Texte de la première page, lu depuis sa couche de texte.", 72, 100, PdfFont.Sans, 12);
        var scan = new RasterImage(100, 140, ImageColorType.Gray);
        builder.AddPage().DrawImage(builder.AddImage(scan), 0, 0, 595.28, 841.89);
        return builder.ToArray();
    }

    // Three pages with the same running header and a page number at the bottom.
    private static byte[] PagesWithFooter()
    {
        var builder = new PdfDocumentBuilder();
        for (var n = 1; n <= 3; n++)
        {
            var page = builder.AddPage();
            page.DrawText("Rapport interne", 72, 40, PdfFont.Sans, 9);
            page.DrawText($"Corps de la page {n}, un paragraphe ordinaire.", 72, 120, PdfFont.Serif, 11);
            page.DrawText($"Page {n}", 280, 810, PdfFont.Sans, 9);
        }

        return builder.ToArray();
    }

    private static byte[] TablePdf()
    {
        var builder = new PdfDocumentBuilder();
        var page = builder.AddPage();
        page.DrawText("Un tarif simple, suivi de son tableau.", 72, 100, PdfFont.Serif, 11);
        string[][] rows = [["Produit", "Prix"], ["Pommes", "2,50"], ["Poires", "3,10"]];
        for (var i = 0; i < rows.Length; i++)
        {
            page.DrawText(rows[i][0], 72, 130 + (i * 20), PdfFont.Serif, 11);
            page.DrawText(rows[i][1], 260, 130 + (i * 20), PdfFont.Serif, 11);
        }

        return builder.ToArray();
    }

    private static int Count(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
