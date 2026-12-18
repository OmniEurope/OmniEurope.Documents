// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using OmniEurope.Documents.Internal;

namespace OmniEurope.Documents.Conversion.WordHtml;

/// <summary>
/// The HTML being written. Text and attribute values always go through <see cref="Encode"/>; tag and
/// attribute names are constants of the converter, never document content. A <c>style</c> attribute is never
/// written: its declarations become a class of <see cref="Classes"/>, added to the element's classes.
/// </summary>
internal sealed class HtmlOutput
{
    private readonly StringBuilder _html = new();

    /// <summary>The classes that replace the <c>style</c> attributes given to <see cref="Open"/>.</summary>
    public HtmlStyleClasses Classes { get; } = new();

    public void Raw(string markup) => _html.Append(markup);

    /// <summary>The text of a <c>style</c> element: every <c>&lt;/</c> is written <c>&lt;\/</c>, which a style sheet reads
    /// as the same characters inside a string, so the sheet can never close its element or open another one.</summary>
    public void StyleText(string css) => _html.Append(css.Replace("</", "<\\/", StringComparison.Ordinal));

    /// <summary>Appends the markup of another <see cref="HtmlOutput"/>. That markup was built through this class, so
    /// its text and attribute values are already encoded; no string of unknown origin can enter here.</summary>
    public void Append(HtmlOutput other) => _html.Append(other._html);

    public void Line() => _html.Append('\n');

    public void Text(string text) => Encode(text, _html);

    /// <summary>An opening tag; attributes whose value is null are left out, a <c>style</c> attribute becomes a
    /// class (joined to the <c>class</c> attribute when there is one).</summary>
    public void Open(string tag, params ReadOnlySpan<(string Name, string? Value)> attributes)
    {
        string? generated = null;
        foreach (var (name, value) in attributes)
        {
            if (name == "style" && value is not null)
            {
                generated = Classes.Of(value);
            }
        }

        _html.Append('<').Append(tag);
        foreach (var (name, value) in attributes)
        {
            if (name == "class")
            {
                Attribute(name, value is null ? generated : generated is null ? value : value + " " + generated);
                generated = null;
            }
            else if (name != "style")
            {
                Attribute(name, value);
            }
        }

        Attribute("class", generated);
        _html.Append('>');
    }

    private void Attribute(string name, string? value)
    {
        if (value is not null)
        {
            _html.Append(' ').Append(name).Append("=\"");
            Encode(value, _html);
            _html.Append('"');
        }
    }

    public void Close(string tag) => _html.Append("</").Append(tag).Append('>');

    public override string ToString() => _html.ToString();

    /// <summary>
    /// Escapes the characters that end text or a double-quoted attribute value (<c>&amp; &lt; &gt; "</c>) and drops
    /// the characters HTML does not allow: controls other than tab, line feed and carriage return, unpaired
    /// surrogates and the non-characters U+FFFE and U+FFFF.
    /// </summary>
    public static void Encode(string text, StringBuilder output)
    {
        TextRewriter.Append(output, text, static (target, source, i) =>
        {
            _ = source[i] switch
            {
                '&' => target.Append("&amp;"),
                '<' => target.Append("&lt;"),
                '>' => target.Append("&gt;"),
                '"' => target.Append("&quot;"),
                var c when IsAllowed(c) => target.Append(c),
                _ => target,
            };
        });
    }

    private static bool IsAllowed(char c) =>
        c is '\t' or '\n' or '\r' || (!char.IsControl(c) && !char.IsSurrogate(c) && c is not ('￾' or '￿'));
}
