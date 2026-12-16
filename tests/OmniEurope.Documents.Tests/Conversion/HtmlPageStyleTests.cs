// SPDX-License-Identifier: EUPL-1.2
using OmniEurope.Documents.Conversion.WordHtml;
using OmniEurope.Documents.Html;

namespace OmniEurope.Documents.Tests.Conversion;

/// <summary>The style element written into a page head can never be closed by the style sheet text itself.</summary>
public sealed class HtmlPageStyleTests
{
    [Theory]
    [InlineData("a{content:'</style><script>alert(1)</script>'}")]
    [InlineData("a{content:'</STYLE ><img src=x onerror=alert(1)>'}")]
    public void A_style_sheet_holding_a_closing_tag_stays_inside_one_style_element(string css)
    {
        var output = new HtmlOutput();
        output.Raw("<!DOCTYPE html><html><head>");
        HtmlPageStyle.Write(output, css, href: null, nonce: null);
        output.Raw("</head><body></body></html>");

        var page = HtmlParser.ParseDocument(output.ToString());

        var style = Assert.Single(page.Head.QuerySelectorAll("style"));
        Assert.DoesNotContain(page.DescendantElements(), e => e.TagName is "script" or "img");
        Assert.Equal(css.Replace("</", "<\\/", StringComparison.Ordinal), style.TextContent);
    }

    [Fact]
    public void An_ordinary_style_sheet_is_written_unchanged()
    {
        const string Css = "html{background:#fff}\n.a>b{color:red}\n";
        var output = new HtmlOutput();

        HtmlPageStyle.Write(output, Css, href: null, nonce: null);

        Assert.Equal("<style>" + Css + "</style>", output.ToString());
    }
}
