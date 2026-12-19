// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Markdown;

/// <summary>
/// The line being read by the block parser, its position, and the operations the block starts, list markers and
/// tables use on it: advancing, rewinding, closing the unmatched blocks and adding a child. <see cref="BlockParser"/>
/// provides it, so those syntax readers depend on this contract and never on the parser that calls them.
/// </summary>
internal interface IBlockCursor
{
    MarkdownOptions Options { get; }

    string Line { get; }

    int LineNumber { get; }

    int Offset { get; }

    int Column { get; }

    int NextNonspace { get; }

    int Indent { get; }

    bool Indented { get; }

    bool Blank { get; }

    bool AllClosed { get; }

    MarkdownBlock Tip { get; set; }

    char Peek(int position);

    void AdvanceOffset(int count, bool columns);

    void Rewind(int offset, int column);

    void AdvanceNextNonspace();

    void CloseUnmatchedBlocks();

    void Finalize(MarkdownBlock block);

    bool ExtractReferences(MarkdownParagraph paragraph);

    T AddChild<T>(T block)
        where T : MarkdownBlock;
}
