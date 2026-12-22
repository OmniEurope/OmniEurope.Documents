// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using LyraEuropa.Documents.Internal;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>The gaps of one redaction, each once with the pages it concerns.</summary>
internal sealed class RedactionGaps
{
    // A list of pages stays readable: past this many ranges it ends with an ellipsis.
    private const int MaxRanges = 20;

    private readonly Dictionary<GapCode, SortedSet<int>> _pages = [];

    /// <summary>Records a gap of the document itself, whose message names no page.</summary>
    public void Add(GapCode code) => _pages.TryAdd(code, []);

    /// <summary>Records a gap on a page (1-based), or on 0 when what it concerns is reached from none.</summary>
    public void Add(GapCode code, int page)
    {
        Add(code);
        _pages[code].Add(page);
    }

    public GapSet ToGapSet() => new(_pages.Select(p => p.Value.Count == 0 ? DocumentGap.Of(p.Key) : DocumentGap.Of(p.Key, Ranges(p.Value))));

    private static string Ranges(SortedSet<int> pages)
    {
        var ranges = new List<(int First, int Last)>();
        foreach (var page in pages.Where(p => p > 0))
        {
            if (ranges.Count > 0 && ranges[^1].Last == page - 1)
            {
                ranges[^1] = (ranges[^1].First, page);
            }
            else
            {
                ranges.Add((page, page));
            }
        }

        var shown = ranges.Take(MaxRanges).Select(r => r.First == r.Last ? Text(r.First) : Text(r.First) + (r.Last == r.First + 1 ? ", " : "-") + Text(r.Last)).ToList();
        return string.Join(", ", shown.Concat(ranges.Count > MaxRanges ? ["..."] : []).Concat(pages.Contains(0) ? ["?"] : []));
    }

    private static string Text(int page) => page.ToString(CultureInfo.InvariantCulture);
}
