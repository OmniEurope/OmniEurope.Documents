// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Excel.Formulas;

/// <summary>
/// A worksheet as the formula engine reads it: its name and the values of its cells. The engine knows only
/// these contracts, so that it does not depend on the workbook model that owns it and calls it.
/// </summary>
internal interface IFormulaSheet
{
    /// <summary>The sheet name.</summary>
    string Name { get; }

    /// <summary>The value of the cell at a 1-based row and column; a blank when the cell does not exist.</summary>
    FormulaValue ValueAt(int row, int column);

    /// <summary>The number of cells the sheet holds.</summary>
    int CellCount { get; }

    /// <summary>The last row and last column of the cells holding a value or a formula, or null for an empty sheet.</summary>
    (int Row, int Column)? LastUsed { get; }

    /// <summary>The cells the sheet holds inside a rectangle (1-based, inclusive), with their values.</summary>
    IEnumerable<(int Row, int Column, FormulaValue Value)> ValuesWithin(int top, int left, int bottom, int right);
}

/// <summary>A cell holding a formula, which the engine computes and writes back.</summary>
internal interface IFormulaCell
{
    /// <summary>The sheet of the cell; the same instance as <see cref="IFormulaWorkbook.FindSheet"/> gives for its name.</summary>
    IFormulaSheet Sheet { get; }

    /// <summary>The 1-based row.</summary>
    int Row { get; }

    /// <summary>The 1-based column.</summary>
    int Column { get; }

    /// <summary>The formula, without its leading <c>=</c>.</summary>
    string Formula { get; }

    /// <summary>The cell as a report names it: <c>Sheet!A1</c>.</summary>
    string Name { get; }

    /// <summary>Stores the result as the value of the cell.</summary>
    void Store(FormulaValue result);
}

/// <summary>A workbook as the formula engine reads it.</summary>
internal interface IFormulaWorkbook
{
    /// <summary>True when serial numbers count from 1904.</summary>
    bool Date1904 { get; }

    /// <summary>The sheet of that name (case-insensitive), or null.</summary>
    IFormulaSheet? FindSheet(string name);

    /// <summary>The cells holding a formula, sheet by sheet, in their order.</summary>
    IReadOnlyList<IFormulaCell> FormulaCells();
}
