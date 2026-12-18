// SPDX-License-Identifier: EUPL-1.2
using OmniEurope.Documents.Conversion;
using OmniEurope.Documents.Conversion.WordHtml;
using OmniEurope.Documents.Excel;
using OmniEurope.Documents.Html;
using OmniEurope.Documents.Word;

namespace OmniEurope.Documents.Tests.Conversion;

/// <summary>
/// Document text reaches the HTML only through <see cref="HtmlOutput"/>, which encodes it: the markup of a
/// finished output is joined to another output as it is (never encoded twice), and what follows a list label
/// is written as text.
/// </summary>
public sealed class HtmlOutputEncodingTests
{
    private const string Hostile = "<script>alert(1)</script> & \"quote\" 'apostrophe'";

    [Fact]
    public void Text_is_written_with_its_markup_characters_escaped()
    {
        var output = new HtmlOutput();

        output.Text(Hostile);

        Assert.Equal("&lt;script&gt;alert(1)&lt;/script&gt; &amp; &quot;quote&quot; 'apostrophe'", output.ToString());
    }

    [Fact]
    public void Attribute_values_are_written_with_their_quotes_and_ampersands_escaped()
    {
        var output = new HtmlOutput();

        output.Open("a", ("title", "\" onmouseover=\"alert(1)\" & <b>"));

        Assert.Equal("<a title=\"&quot; onmouseover=&quot;alert(1)&quot; &amp; &lt;b&gt;\">", output.ToString());
    }

    [Fact]
    public void Appending_an_output_keeps_its_markup_and_its_encoded_text_unchanged()
    {
        var body = new HtmlOutput();
        body.Open("p");
        body.Text(Hostile);
        body.Close("p");
        var page = new HtmlOutput();
        page.Text("<head>");

        page.Append(body);

        Assert.Equal("&lt;head&gt;<p>&lt;script&gt;alert(1)&lt;/script&gt; &amp; &quot;quote&quot; 'apostrophe'</p>", page.ToString());
    }

    [Fact]
    public void Appending_an_empty_output_changes_nothing()
    {
        var page = new HtmlOutput();
        page.Text("a & b");

        page.Append(new HtmlOutput());

        Assert.Equal("a &amp; b", page.ToString());
    }

    [Fact]
    public void An_excel_page_holds_the_workbook_text_escaped_and_never_as_markup()
    {
        var workbook = new XlsxWorkbook { Title = Hostile };
        var sheet = workbook.AddWorksheet("<i>Sheet & co");
        sheet.Cell("A1").Value = Hostile;

        var html = ExcelToHtml.Convert(workbook);

        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<b>", html, StringComparison.Ordinal);
        Assert.Equal(2, Count(html, "&lt;script&gt;alert(1)&lt;/script&gt; &amp; &quot;quote&quot; 'apostrophe'"));
        Assert.Contains("&lt;i&gt;Sheet &amp; co", html, StringComparison.Ordinal);
        var document = HtmlParser.ParseDocument(html);
        Assert.Equal(Hostile, document.Title);
        Assert.Equal(Hostile, document.QuerySelector("td")!.TextContent);
    }

    [Theory]
    [InlineData(WordLabelSuffix.Tab, "\t")]
    [InlineData(WordLabelSuffix.Space, " ")]
    [InlineData(WordLabelSuffix.Nothing, "")]
    public void What_follows_a_list_label_is_the_suffix_of_its_level_and_nothing_else(WordLabelSuffix suffix, string expected)
    {
        var document = new WordDocument();
        var list = document.Numbering.AddBulletList();
        document.Numbering.Abstracts[document.Numbering.Instances[list].AbstractId].Levels[0] =
            new WordNumberingLevel(0) { Format = WordNumberFormat.Bullet, Text = "<b>&", Suffix = suffix };
        document.AddParagraph("item").AsListItem(list);

        var html = WordToHtml.Convert(document).Html;

        Assert.Contains("&lt;b&gt;&amp;</span>" + expected + "item", html.Replace("\r", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("<b>", html, StringComparison.Ordinal);
    }

    private static int Count(string text, string part)
    {
        var count = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
