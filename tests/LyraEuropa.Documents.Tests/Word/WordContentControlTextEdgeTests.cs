// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Word.Editing;

namespace LyraEuropa.Documents.Tests.Word;

/// <summary>Edge shapes of a content control when its text is replaced: no content element, content that is not plain text,
/// a block control holding a table, and a glyph font set on a check box run that names none.</summary>
public sealed class WordContentControlTextEdgeTests
{
    private const string W14 = ContentControlTemplate.W14;

    private static WordEditor Open(string body) => WordEditor.Open(DocxFactory.Build(body));

    private static string MainXml(WordEditor editor) => DocxFactory.Part(editor.ToArray(), "word/document.xml");

    [Fact]
    public void A_control_without_content_element_receives_one_with_the_text()
    {
        var editor = Open("""<w:p><w:sdt><w:sdtPr><w:tag w:val="vide"/><w:text/></w:sdtPr></w:sdt></w:p>""");

        var result = editor.FillContentControls(new Dictionary<string, string> { ["vide"] = "Bonjour" });

        Assert.Equal(["vide"], result.Filled);
        Assert.Empty(result.Gaps);
        Assert.Equal("Bonjour", editor.ContentControls().Single().Text);
        Assert.Contains("<w:sdtContent>", MainXml(editor), StringComparison.Ordinal);
    }

    [Fact]
    public void An_inline_control_holding_more_than_text_is_left_unchanged_with_a_gap()
    {
        var editor = Open("""<w:p><w:sdt><w:sdtPr><w:tag w:val="mixte"/></w:sdtPr><w:sdtContent><w:r><w:t>avant</w:t></w:r><w:r><w:fldChar w:fldCharType="begin"/></w:r></w:sdtContent></w:sdt></w:p>""");

        var result = editor.FillContentControls(new Dictionary<string, string> { ["mixte"] = "apres" });

        Assert.Empty(result.Filled);
        Assert.Equal([nameof(ContentControlGapCodes.ContentControlHoldsMoreThanText)], result.Gaps.Select(g => g.ReasonDetail!.Code));
        Assert.Equal("avant", editor.ContentControls().Single().Text);
        Assert.Contains("fldChar", MainXml(editor), StringComparison.Ordinal);
    }

    [Fact]
    public void A_block_control_holding_a_table_is_left_unchanged_with_a_gap()
    {
        var editor = Open("""<w:sdt><w:sdtPr><w:tag w:val="bloc"/><w:richText/></w:sdtPr><w:sdtContent><w:tbl><w:tr><w:tc><w:p><w:r><w:t>cellule</w:t></w:r></w:p></w:tc></w:tr></w:tbl></w:sdtContent></w:sdt><w:p/>""");

        var result = editor.FillContentControls(new Dictionary<string, string> { ["bloc"] = "texte" });

        Assert.Empty(result.Filled);
        Assert.Equal([nameof(ContentControlGapCodes.ContentControlHoldsMoreThanParagraphs)], result.Gaps.Select(g => g.ReasonDetail!.Code));
        Assert.Contains("cellule", MainXml(editor), StringComparison.Ordinal);
        Assert.DoesNotContain("<w:t>texte</w:t>", MainXml(editor), StringComparison.Ordinal);
    }

    [Fact]
    public void A_check_box_glyph_run_gets_the_declared_font_after_its_character_style()
    {
        var editor = Open($"""<w:p><w:sdt xmlns:w14="{W14}"><w:sdtPr><w:tag w:val="case"/><w14:checkbox><w14:checked w14:val="0"/><w14:checkedState w14:val="2612" w14:font="Segoe UI Symbol"/><w14:uncheckedState w14:val="2610" w14:font="Segoe UI Symbol"/></w14:checkbox></w:sdtPr><w:sdtContent><w:r><w:rPr><w:rStyle w:val="Forte"/></w:rPr><w:t>☐</w:t></w:r></w:sdtContent></w:sdt></w:p>""");

        var result = editor.SetChecked("case", true);

        Assert.Equal(["case"], result.Filled);
        var xml = MainXml(editor);
        Assert.Matches("<w:rStyle w:val=\"Forte\" ?/><w:rFonts w:ascii=\"Segoe UI Symbol\" w:hAnsi=\"Segoe UI Symbol\" w:eastAsia=\"Segoe UI Symbol\" ?/>", xml);
        Assert.True(editor.ContentControls().Single().Checked);
    }

    [Fact]
    public void A_check_box_glyph_run_without_properties_gets_the_declared_font_first()
    {
        var editor = Open($"""<w:p><w:sdt xmlns:w14="{W14}"><w:sdtPr><w:tag w:val="case"/><w14:checkbox><w14:checked w14:val="1"/><w14:checkedState w14:val="2612" w14:font="MS Gothic"/><w14:uncheckedState w14:val="2610" w14:font="MS Gothic"/></w14:checkbox></w:sdtPr><w:sdtContent><w:r><w:t>☒</w:t></w:r></w:sdtContent></w:sdt></w:p>""");

        editor.SetChecked("case", false);

        Assert.Matches("<w:rPr><w:rFonts w:ascii=\"MS Gothic\" w:hAnsi=\"MS Gothic\" w:eastAsia=\"MS Gothic\" ?/></w:rPr><w:t>☐</w:t>", MainXml(editor));
        Assert.False(editor.ContentControls().Single().Checked);
    }
}
