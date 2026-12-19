// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Charts;

/// <summary>The codes of the gaps the Word and Excel readings both report when a chart or the theme its colours
/// come from cannot be read; each is a key of <c>Resources/GapMessages.resx</c>.</summary>
internal static class ChartGapCodes
{
    public static readonly GapCode ReadThemeUnreadable = new(nameof(ReadThemeUnreadable));
    public static readonly GapCode ReadChartUnreadable = new(nameof(ReadChartUnreadable));
}
