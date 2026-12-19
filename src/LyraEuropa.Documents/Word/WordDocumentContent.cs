// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Internal;

namespace LyraEuropa.Documents.Word;

/// <summary>
/// What a Word document holds: its sections, styles, numbering, notes, comments, settings, properties and the gaps
/// met while loading. It is the data the package reader fills and the package writer serializes, so both depend on
/// this lower layer and never on <see cref="WordDocument"/>, the public facade that owns one and loads or saves it.
/// </summary>
internal sealed class WordDocumentContent
{
    private readonly GapLog _gaps = new();

    /// <summary>A content with no section, and the given styles.</summary>
    public WordDocumentContent(WordStyleSheet styles) => Styles = styles;

    public List<WordSection> Sections { get; } = [];

    public WordStyleSheet Styles { get; set; }

    public WordNumbering Numbering { get; set; } = new();

    public Dictionary<int, WordNote> Footnotes { get; } = [];

    public List<WordBlock>? FootnoteSeparator { get; set; }

    public Dictionary<int, WordNote> Endnotes { get; } = [];

    public List<WordComment> Comments { get; } = [];

    public WordSettings Settings { get; set; } = new();

    public WordInformation Information { get; set; } = new();

    /// <summary>The English texts of the gaps, a list the owner of the document may change.</summary>
    public List<string> Gaps => _gaps.Messages;

    public IReadOnlyList<DocumentGap> GapDetails => _gaps.Details;

    /// <summary>Records a gap of the engine: its English text in <see cref="Gaps"/>, its code in the details.</summary>
    public void AddGap(DocumentGap gap) => _gaps.Add(gap);
}
