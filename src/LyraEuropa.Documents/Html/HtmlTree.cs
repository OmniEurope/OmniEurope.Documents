// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Html;

/// <summary>Element navigation shared by the selector engine and the public query members, written against the
/// node and element types only so neither of them depends on the code that walks them.</summary>
internal static class HtmlTree
{
    public static HtmlElement? ParentElement(HtmlNode node) => node.Parent as HtmlElement;

    public static HtmlElement? PreviousElement(HtmlElement element)
    {
        for (var node = element.PreviousSibling; node is not null; node = node.PreviousSibling)
        {
            if (node is HtmlElement sibling)
            {
                return sibling;
            }
        }

        return null;
    }

    public static HtmlElement? NextElement(HtmlElement element)
    {
        for (var node = element.NextSibling; node is not null; node = node.NextSibling)
        {
            if (node is HtmlElement sibling)
            {
                return sibling;
            }
        }

        return null;
    }
}
