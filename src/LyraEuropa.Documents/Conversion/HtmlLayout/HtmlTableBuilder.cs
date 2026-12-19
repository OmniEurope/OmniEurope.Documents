// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using LyraEuropa.Documents.Html;
using LyraEuropa.Documents.Word;

namespace LyraEuropa.Documents.Conversion.HtmlLayout;

/// <summary>
/// Builds a Word table from an HTML table: rows of the head, bodies and foot (in that order), header cells
/// in bold, column spans and row spans (as vertical merges). Columns share the text width equally; head rows
/// repeat on each page.
/// </summary>
internal static class HtmlTableBuilder
{
    /// <summary>The Word table of <paramref name="table"/>, or null when it has no row; each cell's content is
    /// written by <paramref name="writeCell"/> (the blocks of the cell, the HTML cell, the run overlay).</summary>
    public static WordTable? Build(HtmlElement table, WordDocument document, Action<List<WordBlock>, HtmlElement, WordRunProperties?> writeCell)
    {
        var rows = Rows(table).ToList();
        if (rows.Count == 0)
        {
            return null;
        }

        var grid = new List<List<WordTableCell?>>();
        var result = new WordTable { Properties = new WordTableProperties { StyleId = document.Styles.Get("TableGrid") is null ? null : "TableGrid", Width = WordWidth.Percent(100) } };
        for (var r = 0; r < rows.Count; r++)
        {
            Row(rows[r].Element, r, rows.Count, grid, writeCell);
        }

        var columns = Math.Max(1, grid.Max(g => g.Count));
        var width = document.Sections[^1].Page.ContentWidth;
        result.Columns.AddRange(Enumerable.Repeat(width / columns, columns));
        for (var r = 0; r < rows.Count; r++)
        {
            var row = new WordTableRow { Properties = new WordTableRowProperties { IsHeader = rows[r].Header ? true : null } };
            row.Cells.AddRange(grid[r].OfType<WordTableCell>());
            if (row.Cells.Count > 0)
            {
                result.Rows.Add(row);
            }
        }

        return result;
    }

    private static IEnumerable<(HtmlElement Element, bool Header)> Rows(HtmlElement table)
    {
        var groups = table.Children.ToList();
        foreach (var head in groups.Where(g => g.TagName.Equals("thead", StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var tr in head.Children.Where(IsRow))
            {
                yield return (tr, true);
            }
        }

        foreach (var group in groups.Where(g => !g.TagName.Equals("thead", StringComparison.OrdinalIgnoreCase) && !g.TagName.Equals("tfoot", StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var tr in IsRow(group) ? [group] : group.Children.Where(IsRow))
            {
                yield return (tr, false);
            }
        }

        foreach (var tr in groups.Where(g => g.TagName.Equals("tfoot", StringComparison.OrdinalIgnoreCase)).SelectMany(f => f.Children.Where(IsRow)))
        {
            yield return (tr, false);
        }
    }

    private static bool IsRow(HtmlElement element) => element.TagName.Equals("tr", StringComparison.OrdinalIgnoreCase);

    // Places the row's cells in the grid, skipping slots taken by row spans from above.
    private static void Row(HtmlElement tr, int r, int rowCount, List<List<WordTableCell?>> grid, Action<List<WordBlock>, HtmlElement, WordRunProperties?> writeCell)
    {
        while (grid.Count <= r)
        {
            grid.Add([]);
        }

        var column = 0;
        foreach (var td in tr.Children.Where(c => c.TagName.Equals("td", StringComparison.OrdinalIgnoreCase) || c.TagName.Equals("th", StringComparison.OrdinalIgnoreCase)))
        {
            // A slot taken by a cell is left by the whole width of that cell, not column by column: looking back
            // for the cell that covers each slot of a wide span costs the square of its width.
            while (column < grid[r].Count)
            {
                if (grid[r][column] is { } taken)
                {
                    column += taken.Properties.GridSpan ?? 1;
                }
                else if (Covered(grid, r, column))
                {
                    column++;
                }
                else
                {
                    break;
                }
            }

            var span = Math.Clamp(Number(td, "colspan"), 1, 1000);
            var down = Math.Clamp(Number(td, "rowspan"), 1, 1000);
            var cell = new WordTableCell { Properties = new WordTableCellProperties { GridSpan = span > 1 ? span : null, VerticalMerge = down > 1 ? WordVerticalMerge.Restart : null } };
            var header = td.TagName.Equals("th", StringComparison.OrdinalIgnoreCase);
            writeCell(cell.Blocks, td, header ? new WordRunProperties { Bold = true } : null);
            Put(grid, r, column, cell, span);
            // A span never runs past the last row of the table: the rows it declares beyond it do not exist.
            for (var below = 1; below < Math.Min(down, rowCount - r); below++)
            {
                while (grid.Count <= r + below)
                {
                    grid.Add([]);
                }

                Put(grid, r + below, column, new WordTableCell { Properties = new WordTableCellProperties { GridSpan = span > 1 ? span : null, VerticalMerge = WordVerticalMerge.Continue } }, span);
            }

            column += span;
        }
    }

    private static bool Covered(List<List<WordTableCell?>> grid, int r, int column) => column < grid[r].Count && grid[r][column] is null && Spanned(grid[r], column);

    private static bool Spanned(List<WordTableCell?> row, int column)
    {
        for (var c = column - 1; c >= 0; c--)
        {
            if (row[c] is { } cell)
            {
                return c + (cell.Properties.GridSpan ?? 1) > column;
            }
        }

        return false;
    }

    // A cell takes its first slot; the slots it spans stay empty.
    private static void Put(List<List<WordTableCell?>> grid, int r, int column, WordTableCell cell, int span)
    {
        var row = grid[r];
        while (row.Count < column + span)
        {
            row.Add(null);
        }

        row[column] = cell;
    }

    private static int Number(HtmlElement element, string attribute) => int.TryParse(element.GetAttribute(attribute), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 1;
}
