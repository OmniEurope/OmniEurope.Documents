// SPDX-License-Identifier: EUPL-1.2
using System.Xml.Linq;
using static LyraEuropa.Documents.Word.WordXml;

namespace LyraEuropa.Documents.Word;

/// <summary>The kind of a content control (<c>w:sdt</c>), from the type element of its properties.</summary>
public enum WordContentControlKind
{
    /// <summary>Plain text (<c>w:text</c>).</summary>
    Text,

    /// <summary>Rich text (<c>w:richText</c>, or no type element at all).</summary>
    RichText,

    /// <summary>A date picker (<c>w:date</c>).</summary>
    Date,

    /// <summary>A combo box (<c>w:comboBox</c>).</summary>
    ComboBox,

    /// <summary>A drop-down list (<c>w:dropDownList</c>).</summary>
    DropDownList,

    /// <summary>A check box (<c>w14:checkbox</c>).</summary>
    Checkbox,

    /// <summary>A picture (<c>w:picture</c>).</summary>
    Picture,

    /// <summary>Any other control: building block, citation, bibliography, equation, group, repeating section.</summary>
    Other,
}

/// <summary>
/// A content control (<c>w:sdt</c>) that a block or an inline was read from, as <see cref="WordBlock.ContentControls"/>
/// and <see cref="WordInline.ContentControls"/> list them. The control stays transparent to every consumer of the
/// model; only the HTML conversion reads the marks. Two items belong to the same control when they share the same
/// mark instance.
/// </summary>
public sealed class WordContentControlMark
{
    internal WordContentControlMark()
    {
    }

    /// <summary>The tag (<c>w:tag</c>); null when absent.</summary>
    public string? Tag { get; internal init; }

    /// <summary>The title shown by Word (<c>w:alias</c>); null when absent.</summary>
    public string? Alias { get; internal init; }

    /// <summary>The identifier (<c>w:id</c>); null when absent.</summary>
    public int? Id { get; internal init; }

    /// <summary>What the control holds.</summary>
    public WordContentControlKind Kind { get; internal init; }

    /// <summary>True while the control shows its placeholder text (<c>w:showingPlcHdr</c>).</summary>
    public bool ShowingPlaceholder { get; internal init; }

    internal static IReadOnlyList<WordContentControlMark> None { get; } = [];

    private static readonly HashSet<string> OtherTypes = new(StringComparer.Ordinal)
    {
        "docPartObj", "docPartList", "citation", "bibliography", "equation", "group", "repeatingSection", "repeatingSectionItem",
    };

    /// <summary>The boundary of a control as the model carries it.</summary>
    internal static WordContentControlMark Read(XElement sdt)
    {
        var properties = sdt.Element(W + "sdtPr");
        return new WordContentControlMark
        {
            Tag = Val(properties, "tag"),
            Alias = Val(properties, "alias"),
            Id = Int(Val(properties, "id")),
            Kind = KindOf(properties),
            ShowingPlaceholder = properties?.Element(W + "showingPlcHdr") is not null,
        };
    }

    internal static WordContentControlKind KindOf(XElement? properties)
    {
        foreach (var child in properties?.Elements() ?? [])
        {
            var kind = child.Name switch
            {
                var n when n == W + "text" => WordContentControlKind.Text,
                var n when n == W + "richText" => WordContentControlKind.RichText,
                var n when n == W + "date" => WordContentControlKind.Date,
                var n when n == W + "comboBox" => WordContentControlKind.ComboBox,
                var n when n == W + "dropDownList" => WordContentControlKind.DropDownList,
                var n when n == W14 + "checkbox" => WordContentControlKind.Checkbox,
                var n when n == W + "picture" => WordContentControlKind.Picture,
                var n when OtherTypes.Contains(n.LocalName) => WordContentControlKind.Other,
                _ => (WordContentControlKind?)null,
            };
            if (kind is not null)
            {
                return kind.Value;
            }
        }

        return WordContentControlKind.RichText;
    }
}
