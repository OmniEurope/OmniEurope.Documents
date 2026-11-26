// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using OmniEurope.Documents.Csv;

namespace OmniEurope.Documents.Excel;

/// <summary>Conversions between worksheets and CSV.</summary>
public static class XlsxCsvConverter
{
    // Without options, text a spreadsheet would run as a formula is neutralised (CSV injection).
    private static readonly CsvWriterOptions Neutralizing = new() { NeutralizeFormulas = true };

    /// <summary>
    /// Writes the used range of <paramref name="sheet"/> as CSV, each cell as Excel displays it (number
    /// formats applied with <paramref name="culture"/>, invariant by default). Formulas give their last result.
    /// Without <paramref name="options"/>, a text a spreadsheet would run as a formula (<c>=</c>, <c>+</c>,
    /// <c>-</c>, <c>@</c>) is prefixed with an apostrophe (<see cref="CsvFormula"/>); numbers never are. Options
    /// given decide through <see cref="CsvWriterOptions.NeutralizeFormulas"/>.
    /// A used range of more than <paramref name="maxCells"/> cells, empty ones included (a sheet holding only
    /// <c>A1</c> and <c>XFD1048576</c> spans 17 billion), throws <see cref="DocumentFormatException"/> before
    /// anything is written.
    /// </summary>
    public static void WriteCsv(XlsxWorksheet sheet, TextWriter output, CsvWriterOptions? options = null, CultureInfo? culture = null, long maxCells = 100_000_000)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(output);
        culture ??= CultureInfo.InvariantCulture;
        if (sheet.UsedRange is not { } range)
        {
            return;
        }

        var cells = (long)(range.LastRow - range.FirstRow + 1) * (range.LastColumn - range.FirstColumn + 1);
        if (cells > maxCells)
        {
            throw new DocumentFormatException(string.Create(CultureInfo.InvariantCulture, $"The used range {range} holds {cells:N0} cells, more than the {maxCells:N0} allowed by {nameof(maxCells)}."));
        }

        options ??= Neutralizing;
        using var csv = new CsvWriter(output, options, leaveOpen: true);
        for (var row = range.FirstRow; row <= range.LastRow; row++)
        {
            for (var column = range.FirstColumn; column <= range.LastColumn; column++)
            {
                var cell = sheet.FindCell(row, column);
                var text = cell?.FormatValue(culture) ?? string.Empty;

                // A number keeps its sign in any culture (-12,5 is not a formula) as long as its format displays a
                // number; text is checked in full.
                var numberCulture = cell is { ValueType: not XlsxValueType.Text } ? culture : null;
                csv.WriteField(text, options.NeutralizeFormulas && CsvFormula.IsDangerous(text, numberCulture));
            }

            csv.NextRecord();
        }
    }

    /// <summary>Returns the used range of <paramref name="sheet"/> as CSV text, bounded by <paramref name="maxCells"/>
    /// as in <see cref="WriteCsv"/>.</summary>
    public static string ToCsv(XlsxWorksheet sheet, CsvWriterOptions? options = null, CultureInfo? culture = null, long maxCells = 100_000_000)
    {
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        WriteCsv(sheet, text, options, culture, maxCells);
        return text.ToString();
    }

    /// <summary>
    /// Builds a one-sheet workbook from CSV records. Values stay text unless <paramref name="numberCulture"/> is
    /// given, in which case fields that parse as finite numbers in that culture become numbers (<c>NaN</c>,
    /// <c>Infinity</c> or <c>1e999</c> stay text). The header row (when the reader has one) is written in bold,
    /// frozen and given an auto-filter.
    /// </summary>
    public static XlsxWorkbook FromCsv(CsvReader reader, string sheetName = "Sheet1", CultureInfo? numberCulture = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var workbook = new XlsxWorkbook();
        var sheet = workbook.AddWorksheet(sheetName);
        var row = 0;
        if (reader.Headers.Count > 0)
        {
            row++;
            for (var i = 0; i < reader.Headers.Count; i++)
            {
                var cell = sheet.Cell(row, i + 1);
                cell.Value = reader.Headers[i];
                cell.Style = cell.Style with { Bold = true };
            }

            sheet.FreezePanes(1);
            sheet.AutoFilter = new XlsxRange(1, 1, 1, reader.Headers.Count);
        }

        while (reader.Read())
        {
            row++;
            for (var i = 0; i < reader.FieldCount; i++)
            {
                var text = reader.GetString(i);
                sheet.Cell(row, i + 1).Value = numberCulture is not null
                    && double.TryParse(text, NumberStyles.Number | NumberStyles.AllowExponent, numberCulture, out var number) && double.IsFinite(number)
                    ? number
                    : text;
            }
        }

        if (sheet.AutoFilter is { } filter && row > 1)
        {
            sheet.AutoFilter = filter with { LastRow = row };
        }

        sheet.AutoFitColumns();
        return workbook;
    }
}
