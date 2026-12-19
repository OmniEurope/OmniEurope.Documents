// SPDX-License-Identifier: EUPL-1.2
using System.Text;

namespace LyraEuropa.Documents.Html;

/// <summary>
/// The navigation, serialization and CSS selector members of the HTML tree. They live beside the node types
/// rather than on them, so the nodes depend on neither the serializer nor the selector engine; the call syntax is
/// the same (<c>node.QuerySelector("p")</c>, <c>node.OuterHtml</c>).
/// </summary>
public static class HtmlQueries
{
    extension(HtmlNode node)
    {
        /// <summary>The parent when it is an element.</summary>
        public HtmlElement? ParentElement => HtmlTree.ParentElement(node);

        /// <summary>The child elements, in order.</summary>
        public IEnumerable<HtmlElement> Children => node.ChildNodes.OfType<HtmlElement>();

        /// <summary>The HTML of this node's children.</summary>
        public string InnerHtml
        {
            get
            {
                var builder = new StringBuilder();
                foreach (var child in node.ChildNodes)
                {
                    HtmlSerializer.Write(child, builder);
                }

                return builder.ToString();
            }
        }

        /// <summary>The HTML of this node and its descendants.</summary>
        public string OuterHtml
        {
            get
            {
                var builder = new StringBuilder();
                HtmlSerializer.Write(node, builder);
                return builder.ToString();
            }
        }

        /// <summary>Every descendant element in document order.</summary>
        public IEnumerable<HtmlElement> DescendantElements() => node.Descendants().OfType<HtmlElement>();

        /// <summary>The first descendant element matching a CSS selector, or null.</summary>
        public HtmlElement? QuerySelector(string selector) => node.QuerySelectorAll(selector).FirstOrDefault();

        /// <summary>The descendant elements matching a CSS selector, in document order.</summary>
        public IReadOnlyList<HtmlElement> QuerySelectorAll(string selector)
        {
            ArgumentNullException.ThrowIfNull(node);
            var parsed = HtmlSelector.Parse(selector);
            return node.Descendants().OfType<HtmlElement>().Where(parsed.Matches).ToList();
        }
    }

    extension(HtmlElement element)
    {
        /// <summary>True when this element matches the CSS selector.</summary>
        public bool Matches(string selector)
        {
            ArgumentNullException.ThrowIfNull(element);
            return HtmlSelector.Parse(selector).Matches(element);
        }

        /// <summary>The closest ancestor-or-self matching the CSS selector.</summary>
        public HtmlElement? Closest(string selector)
        {
            ArgumentNullException.ThrowIfNull(element);
            var parsed = HtmlSelector.Parse(selector);
            for (var current = element; current is not null; current = HtmlTree.ParentElement(current))
            {
                if (parsed.Matches(current))
                {
                    return current;
                }
            }

            return null;
        }
    }
}
