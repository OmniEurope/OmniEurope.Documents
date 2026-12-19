// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Fonts;
using LyraEuropa.Documents.Internal;
using LyraEuropa.Documents.Pdf.Writing;
using LyraEuropa.Documents.Word;

namespace LyraEuropa.Documents.Conversion.WordLayout;

/// <summary>Shared state of one conversion: the source document, the PDF being built, list counters,
/// note numbering, image cache and the gaps met.</summary>
internal sealed class LayoutContext
{
    private readonly Dictionary<WordImage, PdfImage?> _images = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(PdfFont, double), Pdf.Writing.PdfFontMetrics> _metrics = [];
    private readonly Dictionary<(PdfFont, double), Pdf.Writing.PdfFontMetrics> _lineMetrics = [];
    private readonly HashSet<string> _checkedFonts = new(StringComparer.OrdinalIgnoreCase);

    public LayoutContext(WordDocument document, PdfDocumentBuilder builder)
    {
        Document = document;
        Builder = builder;
        Lists = new WordListCounter(document.Numbering);
        Notes = new NoteNumbering(document);
    }

    public WordDocument Document { get; }

    /// <summary>Checked once per block laid out, per page placed and per page painted.</summary>
    public CancellationToken CancellationToken { get; init; }

    public PdfDocumentBuilder Builder { get; }

    public WordStyleSheet Styles => Document.Styles;

    /// <summary>The field values of the page a header or footer is laid out for; null while the page count is unknown,
    /// when page fields take the width of their cached result.</summary>
    public FieldValues? Fields { get; set; }

    public WordListCounter Lists { get; private set; }

    /// <summary>Runs <paramref name="layout"/> with other list counters, then puts the current ones back.</summary>
    public T WithLists<T>(WordListCounter lists, Func<T> layout)
    {
        var current = Lists;
        Lists = lists;
        try
        {
            return layout();
        }
        finally
        {
            Lists = current;
        }
    }

    /// <summary>Note labels in reading order, with the footnote restarts of the settings and sections.</summary>
    public NoteNumbering Notes { get; }

    /// <summary>Each family met, with the font that draws it, in order of first use.</summary>
    public List<FontUse> FontUses { get; } = [];

    public GapSet Gaps { get; } = new();

    public double Measure(string text, TextStyle style) =>
        style.SymbolAdvances ? MeasureSymbol(text, style) : Builder.MeasureText(text, style.Font, style.Size, style.CharacterSpacing);

    // Symbol-font text is drawn with look-alikes but advances by the Symbol font's own widths; a character the
    // Symbol font lacks takes the width of the face that draws it.
    private double MeasureSymbol(string text, TextStyle style)
    {
        double width = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            width += rune.IsBmp && Symbols.SymbolAdvance((char)rune.Value) is { } advance
                ? (advance * style.Size / 1000) + style.CharacterSpacing
                : Builder.MeasureText(rune.ToString(), style.Font, style.Size, style.CharacterSpacing);
        }

        return width;
    }

    public Pdf.Writing.PdfFontMetrics Metrics(TextStyle style)
    {
        CheckFont(style.Font.Family);
        if (!_metrics.TryGetValue((style.MetricsFont, style.Size), out var metrics))
        {
            metrics = Builder.Metrics(style.MetricsFont, style.Size);
            _metrics[(style.MetricsFont, style.Size)] = metrics;
        }

        return metrics;
    }

    /// <summary>
    /// The metrics a line is laid out with: Word's single line is the font's Windows ascent and descent plus its
    /// external leading, above the text (<see cref="Metrics"/> keeps the font's own ascent, for painting).
    /// </summary>
    public Pdf.Writing.PdfFontMetrics LineMetrics(TextStyle style)
    {
        if (!_lineMetrics.TryGetValue((style.MetricsFont, style.Size), out var line))
        {
            var metrics = Metrics(style);
            var leading = Builder.ExternalLeading(style.MetricsFont, style.Size);
            line = metrics with { Ascent = metrics.Ascent + leading, LineHeight = metrics.LineHeight + leading };
            _lineMetrics[(style.MetricsFont, style.Size)] = line;
        }

        return line;
    }

    /// <summary>
    /// After a layout, prepares another one when footnotes restarting at each page were numbered without
    /// knowing the page they landed on; returns false when the layout made can be kept.
    /// </summary>
    /// <param name="footnotes">The ids of the footnotes placed on each page of the layout, page by page.</param>
    public bool Restart(IReadOnlyList<IEnumerable<int>> footnotes)
    {
        var placed = new Dictionary<int, int>();
        for (var page = 0; page < footnotes.Count; page++)
        {
            foreach (var id in footnotes[page])
            {
                placed.TryAdd(id, page);
            }
        }

        if (!Notes.Restart(placed))
        {
            return false;
        }

        Lists = new WordListCounter(Document.Numbering);
        return true;
    }

    /// <summary>The PDF image of a picture, or null when its format cannot be embedded.</summary>
    public PdfImage? Image(WordImage image)
    {
        if (_images.TryGetValue(image, out var cached))
        {
            return cached;
        }

        PdfImage? result = null;
        try
        {
            result = image.ContentType is "image/png" or "image/jpeg" or "image/gif" or "image/bmp" or "image/tiff"
                ? Builder.AddImage(image.Data)
                : null;
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or IOException)
        {
            Gaps.Add(DocumentGap.Of(WordPdfGapCodes.PdfUnreadablePictureFrame));
        }

        _images[image] = result;
        return result;
    }

    // A family that no bundled or registered font matches is drawn with a look-alike, which is reported; every
    // family met is listed, in order of first use, with the font that draws it.
    private void CheckFont(string family)
    {
        if (!_checkedFonts.Add(family))
        {
            return;
        }

        FontUses.Add(Builder.Fonts.Describe(family));
        if (Builder.Fonts.IsSubstituted(family))
        {
            Gaps.Add(DocumentGap.Of(WordPdfGapCodes.PdfFontReplaced, family, Builder.Fonts.SubstituteName(family)));
        }
        else if (Builder.Fonts.LightSubstitutionGap(family) is { } note)
        {
            Gaps.Add(note);
        }
    }
}
