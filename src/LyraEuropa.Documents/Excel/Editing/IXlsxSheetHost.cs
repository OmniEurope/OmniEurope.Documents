// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Internal;

namespace LyraEuropa.Documents.Excel.Editing;

/// <summary>
/// The workbook services an <see cref="XlsxEditableSheet"/> reads and edits with: the package, the date system, the
/// shared strings and the notice of a changed cell. <see cref="XlsxEditor"/> provides them, so a sheet depends on this
/// contract and never on the editor that opens it.
/// </summary>
internal interface IXlsxSheetHost
{
    OpcPackage Package { get; }

    /// <summary>True when the workbook counts dates from 1904.</summary>
    bool Date1904 { get; }

    /// <summary>The shared string at <paramref name="index"/>, or null when there is none.</summary>
    string? SharedString(int index);

    /// <summary>Records that a cell changed (and whether a formula was written or removed).</summary>
    void CellChanged(bool formulaChanged);
}
