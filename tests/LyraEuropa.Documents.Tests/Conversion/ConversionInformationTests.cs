// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using LyraEuropa.Documents.Conversion;
using LyraEuropa.Documents.Excel;
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Writing;
using LyraEuropa.Documents.Tests.Pdf;
using LyraEuropa.Documents.Word;

namespace LyraEuropa.Documents.Tests.Conversion;

public sealed class ConversionInformationTests
{
    private static readonly byte[] Png = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Images", "rgb.png"));

    private static readonly PdfInformation Given = new()
    {
        Title = "Rapport annuel",
        Author = "Équipe finance",
        Subject = "Comptes",
        Keywords = "bilan, 2026",
        Creator = "Outil interne",
        Producer = "Chaîne documentaire 4.2",
    };

    [Fact]
    public void A_word_conversion_writes_the_given_information_with_the_producer_as_given()
    {
        var information = PdfDocument.Open(WordToPdf.Convert(Word(), new WordPdfOptions { Information = Given }, TestContext.Current.CancellationToken).Pdf).Information;

        Assert.Equal(Given, information with { CreationDate = null, ModificationDate = null });
    }

    [Fact]
    public void A_word_conversion_without_information_keeps_the_core_properties_and_the_default_producer()
    {
        var information = PdfDocument.Open(WordToPdf.Convert(Word(), null, TestContext.Current.CancellationToken).Pdf).Information;

        Assert.Equal("Titre propre", information.Title);
        Assert.Equal("Auteur propre", information.Author);
        Assert.Equal("LyraEuropa.Documents", information.Creator);
        Assert.Equal("LyraEuropa.Documents", information.Producer);
    }

    [Fact]
    public void An_entry_left_null_takes_the_document_value_and_an_empty_one_is_left_out()
    {
        var information = PdfDocument.Open(WordToPdf.Convert(Word(), new WordPdfOptions { Information = new PdfInformation { Author = string.Empty, Subject = "Sujet" } }, TestContext.Current.CancellationToken).Pdf).Information;

        Assert.Equal("Titre propre", information.Title);
        Assert.Null(information.Author);
        Assert.Equal("Sujet", information.Subject);
        Assert.Equal("LyraEuropa.Documents", information.Producer);
    }

    [Theory]
    [InlineData(PdfConformance.PdfA2b, 'B')]
    [InlineData(PdfConformance.PdfA2u, 'U')]
    public void An_archive_carries_the_same_information_in_its_xmp_and_stays_valid(PdfConformance conformance, char level)
    {
        var dated = Given with { CreationDate = new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.FromHours(1)), ModificationDate = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero) };

        var pdf = HtmlToPdf.Convert("<p>Bonjour</p>", new WordPdfOptions { Conformance = conformance, Information = dated }, TestContext.Current.CancellationToken).Pdf;

        var document = PdfDocument.Open(pdf);
        var metadata = Encoding.UTF8.GetString(((PdfStream)document.Store.Get(document.Store.Catalog, "Metadata")!).Data);
        Assert.Equal("Chaîne documentaire 4.2", document.Information.Producer);
        Assert.Equal(dated.CreationDate, document.Information.CreationDate);
        Assert.Equal(dated.ModificationDate, document.Information.ModificationDate);
        Assert.Contains("<pdf:Producer>Chaîne documentaire 4.2</pdf:Producer>", metadata, StringComparison.Ordinal);
        Assert.Contains("<rdf:li xml:lang=\"x-default\">Rapport annuel</rdf:li>", metadata, StringComparison.Ordinal);
        Assert.Contains("<rdf:li>Équipe finance</rdf:li>", metadata, StringComparison.Ordinal);
        Assert.Contains("<xmp:CreatorTool>Outil interne</xmp:CreatorTool>", metadata, StringComparison.Ordinal);
        Assert.Contains("<xmp:CreateDate>2026-12-01T09:30:00+01:00</xmp:CreateDate>", metadata, StringComparison.Ordinal);
        Assert.Contains("<xmp:ModifyDate>2026-12-02T10:00:00+00:00</xmp:ModifyDate>", metadata, StringComparison.Ordinal);
        Assert.Empty(PdfAChecker.Check(pdf, level));
    }

    [Fact]
    public void An_excel_conversion_writes_its_information_over_the_workbook_properties()
    {
        var workbook = new XlsxWorkbook { Title = "Classeur", Author = "Auteur classeur" };
        workbook.AddWorksheet("Feuille").Cell("A1").Value = "Valeur";

        var information = PdfDocument.Open(ExcelToPdf.Convert(workbook, new ExcelPdfOptions { Information = new PdfInformation { Title = "Ventes", Producer = "Export" } }, TestContext.Current.CancellationToken).Pdf).Information;

        Assert.Equal("Ventes", information.Title);
        Assert.Equal("Auteur classeur", information.Author);
        Assert.Equal("Export", information.Producer);
    }

    [Fact]
    public void An_image_conversion_writes_its_information()
    {
        var information = PdfDocument.Open(ImagesToPdf.Convert([Png], new ImagePdfOptions { Title = "Scan", Information = new PdfInformation { Author = "Scanner", Producer = "Numériseur" } })).Information;

        Assert.Equal("Scan", information.Title);
        Assert.Equal("Scanner", information.Author);
        Assert.Equal("Numériseur", information.Producer);
    }

    private static WordDocument Word()
    {
        var document = new WordDocument { Information = new WordInformation { Title = "Titre propre", Author = "Auteur propre" } };
        document.AddParagraph("Texte");
        return document;
    }
}
