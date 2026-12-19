// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Internal;

namespace LyraEuropa.Documents.Excel;

/// <summary>
/// What a workbook shares with its worksheets and cells: the date system, the gaps met while loading and the
/// rule that keeps sheet names unique. Worksheets and cells hold this context rather than their workbook, so the
/// model is a tree with no reference back to its root.
/// </summary>
/// <param name="isNameTaken">True when a sheet other than the one currently named by the second argument already
/// has the name given by the first (case-insensitive).</param>
internal sealed class XlsxBookContext(Func<string, string, bool> isNameTaken)
{
    /// <summary>True when serial numbers count from 1904 (old Mac workbooks).</summary>
    public bool Date1904 { get; set; }

    /// <summary>Features met while loading that the model does not hold.</summary>
    public GapLog Gaps { get; } = new();

    public bool IsNameTaken(string name, string currentName) => isNameTaken(name, currentName);
}

/// <summary>A workbook as its readers, writer and formula adapter see it: they fill or read it without
/// depending on the public workbook type, which in turn uses them to load, save and recalculate.</summary>
internal interface IXlsxBook
{
    XlsxBookContext Context { get; }

    IReadOnlyList<XlsxWorksheet> Worksheets { get; }

    string? Title { get; set; }

    string? Author { get; set; }

    bool ProtectFormulaLikeText { get; }

    XlsxWorksheet AddWorksheet(string name);
}
