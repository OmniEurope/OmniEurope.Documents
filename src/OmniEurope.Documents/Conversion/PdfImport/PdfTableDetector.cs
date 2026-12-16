// SPDX-License-Identifier: EUPL-1.2
using System.Text.RegularExpressions;
using OmniEurope.Documents.Pdf;
using OmniEurope.Documents.Pdf.Layout;

namespace OmniEurope.Documents.Conversion.PdfImport;

/// <summary>
/// Rebuilds tables from text set in aligned columns: the line segments of a page grouped into rows by baseline,
/// a table being at least two consecutive rows of two segments or more that keep to the same columns (each segment
/// over its own column and clear of its neighbours), a row with fewer segments just below a row going on with the
/// cells it lies under (a cell wrapped on several lines). Kept conservative: every row of the table fills every
/// column, the rows follow each other closely, and columns that read as running text (every column with more than
/// three words a line on average, or most cells over more than two lines) are left as paragraphs. The table takes
/// the place of the first block of the reading order holding one of its lines; the lines of a block around the
/// table stay paragraphs. A block whose lines change size by more than 15 % is first cut there (a heading set close above its text), and a list
/// marker set apart from its text (a bullet, <c>1.</c>) is joined to it.
/// </summary>
internal static class PdfTableDetector
{
    private const double MaxWordsPerTextLine = 3;
    private static readonly Regex ListMarker = new(@"^([•◦▪‣·*\-–o]|\(?\d{1,3}[.)]|\(?[a-zA-Z][.)]|\(?[ivxIVX]{1,4}[.)])$", RegexOptions.CultureInvariant, Internal.RegexLimits.MatchTimeout);

    public static List<PdfPageItem> Detect(IReadOnlyList<PdfTextBlock> blocks)
    {
        var split = blocks.SelectMany(SplitBySize).ToList();
        var tables = FindTables(Rows(split.SelectMany(b => b.Lines)));
        return JoinMarkers(Assemble(split, tables));
    }

    /// <summary>Cuts a block between two lines whose sizes differ by more than 15 %.</summary>
    public static IEnumerable<PdfTextBlock> SplitBySize(PdfTextBlock block)
    {
        var start = 0;
        for (var i = 1; i <= block.Lines.Count; i++)
        {
            if (i == block.Lines.Count || SizeChanges(block.Lines[i - 1], block.Lines[i]))
            {
                yield return Part(block, block.Lines.Skip(start).Take(i - start).ToList());
                start = i;
            }
        }
    }

    private static bool SizeChanges(PdfTextLine above, PdfTextLine below) =>
        Math.Abs(above.FontSize - below.FontSize) > Math.Max(above.FontSize, below.FontSize) * 0.15;

    private static PdfTextBlock Part(PdfTextBlock block, List<PdfTextLine> lines) =>
        lines.Count == block.Lines.Count
            ? block
            : new PdfTextBlock(lines, PdfLayoutAnalyzer.Bounds(lines.Select(l => l.BoundingBox))) { ReadingOrder = block.ReadingOrder, IsDecoration = block.IsDecoration };

    // The lines grouped by baseline, top to bottom, each row left to right.
    private static List<List<PdfTextLine>> Rows(IEnumerable<PdfTextLine> lines)
    {
        var rows = new List<List<PdfTextLine>>();
        foreach (var line in lines.OrderByDescending(l => l.Baseline))
        {
            if (rows.Count > 0 && Math.Abs(rows[^1][0].Baseline - line.Baseline) <= rows[^1][0].FontSize * 0.5)
            {
                rows[^1].Add(line);
            }
            else
            {
                rows.Add([line]);
            }
        }

        rows.ForEach(r => r.Sort((a, b) => a.BoundingBox.Left.CompareTo(b.BoundingBox.Left)));
        return rows;
    }

    private static List<TableLines> FindTables(List<List<PdfTextLine>> rows)
    {
        var tables = new List<TableLines>();
        var index = 0;
        while (index < rows.Count)
        {
            var table = TryTable(rows, index, out var used);
            if (table is not null)
            {
                tables.Add(table);
            }

            index += table is null ? 1 : used;
        }

        return tables;
    }

    private static TableLines? TryTable(List<List<PdfTextLine>> rows, int start, out int used)
    {
        used = 0;
        if (rows[start].Count < 2)
        {
            return null;
        }

        var builder = new TableBuilder(rows[start]);
        var end = start + 1;
        while (end < rows.Count && Follows(rows[end - 1], rows[end]) && builder.Take(rows[end], Baseline(rows[end - 1]) - Baseline(rows[end])))
        {
            end++;
        }

        used = end - start;
        return builder.RowCount >= 2 && !ReadsAsProse(builder.Columns) ? builder.Build() : null;
    }

    private static double Baseline(List<PdfTextLine> row) => row[0].Baseline;

    // The next row starts at most three lines of text below the previous one.
    private static bool Follows(List<PdfTextLine> previous, List<PdfTextLine> next) =>
        previous.Min(l => l.BoundingBox.Bottom) - next.Max(l => l.BoundingBox.Top) <= previous.Max(l => l.FontSize) * 3;

    // Every column holds lines of more than three words on average (columns of running text set side by side), or
    // most cells run over more than two lines.
    private static bool ReadsAsProse(IReadOnlyList<IReadOnlyList<List<PdfTextLine>>> columns)
    {
        var cells = columns.SelectMany(c => c).ToList();
        var running = columns.All(c => c.Sum(cell => cell.Sum(l => l.Words.Count)) > c.Sum(cell => cell.Count) * MaxWordsPerTextLine);
        return running || cells.Count(c => c.Count > 2) * 2 > cells.Count;
    }

    // The blocks in reading order with the lines of each table replaced by the table, at the first block holding one.
    private static List<PdfPageItem> Assemble(List<PdfTextBlock> blocks, List<TableLines> tables)
    {
        var owners = new Dictionary<PdfTextLine, TableLines>(ReferenceEqualityComparer.Instance);
        tables.ForEach(t => t.Lines.ForEach(l => owners[l] = t));
        var emitted = new HashSet<TableLines>();
        var items = new List<PdfPageItem>();
        foreach (var block in blocks)
        {
            var pending = new List<PdfTextLine>();
            foreach (var line in block.Lines)
            {
                if (!owners.TryGetValue(line, out var table))
                {
                    pending.Add(line);
                    continue;
                }

                Flush(block, pending, items);
                if (emitted.Add(table))
                {
                    items.Add(table.Item);
                }
            }

            Flush(block, pending, items);
        }

        return items;
    }

    private static void Flush(PdfTextBlock block, List<PdfTextLine> pending, List<PdfPageItem> items)
    {
        if (pending.Count > 0)
        {
            items.Add(new PdfBlockItem(Part(block, [.. pending])));
            pending.Clear();
        }
    }

    // A list marker block followed by the text on its baseline to its right becomes one block.
    private static List<PdfPageItem> JoinMarkers(List<PdfPageItem> items)
    {
        for (var i = items.Count - 2; i >= 0; i--)
        {
            if (items[i] is PdfBlockItem { Block: var marker } && items[i + 1] is PdfBlockItem { Block: var text } && IsListMarker(marker) && Beside(marker, text))
            {
                items[i] = new PdfBlockItem(JoinMarker(marker, text));
                items.RemoveAt(i + 1);
            }
        }

        return items;
    }

    private static bool IsListMarker(PdfTextBlock block) =>
        block.Lines is [{ Words: [var word] }] && ListMarker.IsMatch(word.Text);

    private static bool Beside(PdfTextBlock marker, PdfTextBlock text) =>
        text.BoundingBox.Left >= marker.BoundingBox.Right - 1
        && Math.Abs(marker.Lines[0].Baseline - text.Lines[0].Baseline) <= Math.Max(marker.FontSize, text.FontSize) * 0.5;

    private static PdfTextBlock JoinMarker(PdfTextBlock marker, PdfTextBlock text)
    {
        var first = text.Lines[0];
        var joined = new PdfTextLine([.. marker.Lines[0].Words, .. first.Words], marker.BoundingBox.Union(first.BoundingBox));
        return new PdfTextBlock([joined, .. text.Lines.Skip(1)], marker.BoundingBox.Union(text.BoundingBox)) { ReadingOrder = marker.ReadingOrder, IsDecoration = text.IsDecoration };
    }

    // A table found on the page: the lines it takes and the table item.
    private sealed record TableLines(List<PdfTextLine> Lines, PdfTableItem Item);

    // Grows a table row by row: the columns' horizontal extents, widened as rows join, and the lines of each cell.
    private sealed class TableBuilder
    {
        private readonly List<(double Left, double Right)> _columns;
        private readonly List<List<List<PdfTextLine>>> _rows = [];

        public TableBuilder(List<PdfTextLine> first)
        {
            _columns = first.Select(l => (l.BoundingBox.Left, l.BoundingBox.Right)).ToList();
            AddRow(first);
        }

        public int RowCount => _rows.Count;

        public IReadOnlyList<IReadOnlyList<List<PdfTextLine>>> Columns =>
            Enumerable.Range(0, _columns.Count).Select(c => (IReadOnlyList<List<PdfTextLine>>)_rows.Select(r => r[c]).ToList()).ToList();

        // Takes a row filling every column as a new row, or a narrower row lying close under the last one as the next
        // lines of the cells above it; false when the row belongs to no table.
        public bool Take(List<PdfTextLine> row, double baselineGap)
        {
            var columns = row.Select(l => ColumnOf(l.BoundingBox)).ToList();
            if (columns.Contains(-1) || columns.Distinct().Count() != columns.Count)
            {
                return false;
            }

            if (row.Count == _columns.Count)
            {
                AddRow(row);
                return true;
            }

            if (baselineGap > row.Max(l => l.FontSize) * 1.5)
            {
                return false;
            }

            for (var i = 0; i < row.Count; i++)
            {
                _rows[^1][columns[i]].Add(row[i]);
            }

            return true;
        }

        public TableLines Build()
        {
            var lines = _rows.SelectMany(r => r).SelectMany(c => c).ToList();
            var rows = _rows.Select(r => (IReadOnlyList<PdfTextBlock>)r.Select(Block).ToList()).ToList();
            var item = new PdfTableItem(rows, _columns.Select(c => c.Left).ToList(), PdfLayoutAnalyzer.Bounds(lines.Select(l => l.BoundingBox)));
            return new TableLines(lines, item);
        }

        private static PdfTextBlock Block(List<PdfTextLine> lines) => new(lines, PdfLayoutAnalyzer.Bounds(lines.Select(l => l.BoundingBox)));

        private void AddRow(List<PdfTextLine> row)
        {
            _rows.Add(row.Select(l => new List<PdfTextLine> { l }).ToList());
            for (var i = 0; i < row.Count; i++)
            {
                var box = row[i].BoundingBox;
                _columns[i] = (Math.Min(_columns[i].Left, box.Left), Math.Max(_columns[i].Right, box.Right));
            }
        }

        // The column a segment lies over while clear of its neighbours, or -1.
        private int ColumnOf(PdfRectangle box) => Enumerable.Range(0, _columns.Count).FirstOrDefault(i => Fits(box, i), -1);

        private bool Fits(PdfRectangle box, int index)
        {
            var (left, right) = _columns[index];
            var overlaps = Math.Min(right, box.Right) > Math.Max(left, box.Left);
            var clearOfPrevious = index == 0 || box.Left > _columns[index - 1].Right;
            var clearOfNext = index == _columns.Count - 1 || box.Right < _columns[index + 1].Left;
            return overlaps && clearOfPrevious && clearOfNext;
        }
    }
}
