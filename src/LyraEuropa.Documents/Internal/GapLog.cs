// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Internal;

/// <summary>The gaps a loaded document records: their English texts in a public list the caller may change, and the gap of each
/// engine-recorded text with its code.</summary>
internal sealed class GapLog
{
    private readonly List<DocumentGap> _details = [];

    /// <summary>The English texts, in order; the caller may add to or change this list.</summary>
    public List<string> Messages { get; } = [];

    /// <summary>The gaps in the order of <see cref="Messages"/>; a text the caller added is a gap without a code.</summary>
    public IReadOnlyList<DocumentGap> Details => GapSet.Of(Messages, _details).ToList();

    /// <summary>Records a gap of the engine: its English text in <see cref="Messages"/>, its code in the details.</summary>
    public void Add(DocumentGap gap)
    {
        _details.Add(gap);
        Messages.Add(gap.Message);
    }
}
