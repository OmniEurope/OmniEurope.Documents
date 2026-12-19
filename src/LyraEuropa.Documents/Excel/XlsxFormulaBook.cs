// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Excel.Formulas;
using LyraEuropa.Documents.Excel.Values;

namespace LyraEuropa.Documents.Excel;

/// <summary>
/// A workbook as the formula engine reads it: the adapter between the workbook model and the engine, which knows
/// only <see cref="IFormulaWorkbook"/>. It hands out one <see cref="IFormulaSheet"/> per worksheet, always the same
/// instance, so that the engine can key its tables on it.
/// </summary>
internal sealed class XlsxFormulaBook(IXlsxBook workbook) : IFormulaWorkbook
{
    private readonly Dictionary<XlsxWorksheet, XlsxFormulaSheet> _sheets = [];

    public bool Date1904 => workbook.Context.Date1904;

    /// <summary>The engine's view of a worksheet.</summary>
    public XlsxFormulaSheet Of(XlsxWorksheet sheet)
    {
        if (!_sheets.TryGetValue(sheet, out var view))
        {
            _sheets[sheet] = view = new XlsxFormulaSheet(sheet);
        }

        return view;
    }

    public IFormulaSheet? FindSheet(string name) =>
        workbook.Worksheets.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } sheet ? Of(sheet) : null;

    public IReadOnlyList<IFormulaCell> FormulaCells() =>
        [.. workbook.Worksheets.SelectMany(s => s.Cells.Where(c => c.Formula is not null).Select(c => new XlsxFormulaCell(c, Of(s))))];
}

/// <summary>A worksheet as the formula engine reads it.</summary>
internal sealed class XlsxFormulaSheet(XlsxWorksheet sheet) : IFormulaSheet
{
    public string Name => sheet.Name;

    /// <summary>True when the workbook counts serial numbers from 1904.</summary>
    public bool Date1904 => sheet.Context.Date1904;

    public int CellCount => sheet.Cells.Count();

    public (int Row, int Column)? LastUsed => sheet.UsedRange is { } used ? (used.LastRow, used.LastColumn) : null;

    public FormulaValue ValueAt(int row, int column) => ValueOf(sheet.FindCell(row, column));

    public IEnumerable<(int Row, int Column, FormulaValue Value)> ValuesWithin(int top, int left, int bottom, int right) =>
        sheet.Cells
            .Where(c => c.Row >= top && c.Row <= bottom && c.Column >= left && c.Column <= right)
            .Select(c => (c.Row, c.Column, ValueOf(c)));

    /// <summary>The value of a cell as the workbook holds it (a date is its serial number); a blank for no cell.</summary>
    public static FormulaValue ValueOf(XlsxCell? cell) => cell?.ValueType switch
    {
        null or XlsxValueType.Empty => FormulaValue.Blank,
        XlsxValueType.Text => FormulaValue.Of((string)cell.Value!),
        XlsxValueType.Boolean => FormulaValue.Of((bool)cell.Value!),
        XlsxValueType.Error => FormulaValue.Fail(((XlsxError)cell.Value!).Code),
        _ => FormulaValue.Of(cell.NumberValue!.Value),
    };
}

/// <summary>A cell holding a formula, which the engine computes and writes back.</summary>
internal sealed class XlsxFormulaCell(XlsxCell cell, XlsxFormulaSheet sheet) : IFormulaCell
{
    public IFormulaSheet Sheet => sheet;

    public int Row => cell.Row;

    public int Column => cell.Column;

    public string Formula => cell.Formula!;

    public string Name => $"{sheet.Name}!{cell.Reference}";

    // The result goes into the cell; a cell that showed a date keeps showing one.
    public void Store(FormulaValue result)
    {
        var date1904 = sheet.Date1904;
        var value = CellValue(result);
        if (cell.ValueType == XlsxValueType.DateTime && value is double serial && ExcelDate.IsInRange(serial, date1904) && !ExcelDate.IsFictitiousDay(serial, date1904))
        {
            value = ExcelDate.FromSerial(serial, date1904);
        }

        cell.Value = value;
    }

    // The value written back into a cell: number, text, boolean or error; a blank gives 0, as in Excel.
    private static object? CellValue(FormulaValue result)
    {
        var value = result.Scalar();
        return value.Kind switch
        {
            ValueKind.Number => value.Number,
            ValueKind.Text => value.Text,
            ValueKind.Boolean => value.Boolean,
            ValueKind.Error => new XlsxError(value.Text),
            _ => 0.0,
        };
    }
}
