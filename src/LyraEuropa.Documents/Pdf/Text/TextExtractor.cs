// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>The letters of a page or a form; <paramref name="Complete"/> is false when its forms draw more than is read.</summary>
internal sealed record PageLetters(IReadOnlyList<PdfLetter> Letters, bool Complete);

/// <summary>
/// One glyph drawn on a page: its Unicode text, the start of its baseline (<see cref="X"/>, <see cref="Y"/>), its
/// advance along the baseline, its box, font name and effective size, and its direction. Coordinates are
/// PDF user space (points, origin bottom-left, page rotation not applied). In a font written from top to bottom the
/// baseline is the vertical line the glyphs hang from, and the direction is that of the line (-90 on an upright page).
/// </summary>
public sealed record PdfLetter(string Value, double X, double Y, double Width, PdfRectangle BoundingBox, string FontName, double FontSize, double Rotation, int RenderingMode);

/// <summary>Runs the text operators of a page (and of the form XObjects it draws) and collects the letters.</summary>
internal sealed class TextExtractor
{
    private const int MaxFormDepth = 12;
    private readonly PdfObjectStore _store;
    // What the forms of one page may add, in operations and four times the letters: forms that draw forms, each at its
    // own place, multiply without end in a small file.
    private const long FormBudget = 2_000_000;
    private const int CostOfLetter = 4;

    private readonly List<PdfLetter> _letters = [];
    private long _budget = FormBudget;
    private readonly Dictionary<PdfDictionary, PdfFontDecoder> _fonts = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfStream> _activeForms = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfStream, List<ContentOperation>> _formOperations = new(ReferenceEqualityComparer.Instance);

    // The operators that change what text is drawn and where, with the operand count each needs.
    private static readonly Dictionary<string, (int Operands, Action<TextExtractor, RunContext, IReadOnlyList<PdfObject>> Run)> Operators = new(StringComparer.Ordinal)
    {
        ["q"] = (0, (_, c, _) => c.Saved.Push(c.State with { })),
        ["Q"] = (0, (_, c, _) => c.State = c.Saved.Count > 0 ? c.Saved.Pop() : c.State),
        ["cm"] = (0, (_, c, o) => c.State.Ctm = Matrix.FromOperands(o).Multiply(c.State.Ctm)),
        ["BT"] = (0, (_, c, _) => c.State.Tm = c.State.Tlm = Matrix.Identity),
        ["Tf"] = (2, (x, c, o) => (c.State.Font, c.State.FontSize) = (x.Font(c.Resources, o[0] as PdfName), Number(o[1]))),
        ["Tc"] = (1, (_, c, o) => c.State.CharSpacing = Number(o[0])),
        ["Tw"] = (1, (_, c, o) => c.State.WordSpacing = Number(o[0])),
        ["Tz"] = (1, (_, c, o) => c.State.HorizontalScale = Number(o[0]) / 100),
        ["TL"] = (1, (_, c, o) => c.State.Leading = Number(o[0])),
        ["Ts"] = (1, (_, c, o) => c.State.Rise = Number(o[0])),
        ["Tr"] = (1, (_, c, o) => c.State.RenderMode = (int)Number(o[0])),
        ["Td"] = (2, (_, c, o) => c.State.MoveLine(Number(o[0]), Number(o[1]))),
        ["TD"] = (2, (_, c, o) =>
        {
            c.State.Leading = -Number(o[1]);
            c.State.MoveLine(Number(o[0]), Number(o[1]));
        }),
        ["Tm"] = (6, (_, c, o) => c.State.Tm = c.State.Tlm = Matrix.FromOperands(o)),
        ["T*"] = (0, (_, c, _) => c.State.MoveLine(0, -c.State.Leading)),
        ["Tj"] = (1, (x, c, o) => x.Show(c.State, o[^1])),
        ["'"] = (1, (x, c, o) => ShowNextLine(x, c, o[^1])),
        ["\""] = (3, ShowSpaced),
        ["TJ"] = (1, (x, c, o) =>
        {
            if (o[^1] is PdfArray array)
            {
                x.ShowArray(c.State, array);
            }
        }),
        ["Do"] = (1, (x, c, o) =>
        {
            if (c.Depth < MaxFormDepth)
            {
                x.RunForm(c.Resources, o[0] as PdfName, c.State, c.Depth);
            }
        }),
    };

    private TextExtractor(PdfObjectStore store) => _store = store;

    public static PageLetters Extract(PdfPage page)
    {
        var extractor = new TextExtractor(page.Store);
        extractor.Run(page.ContentBytes(), page.Resources, Matrix.Identity, 0);
        return new PageLetters(extractor._letters, extractor._budget >= 0);
    }

    /// <summary>The letters a form XObject (an annotation appearance) draws, in its own space; one without resources
    /// uses <paramref name="inherited"/>.</summary>
    public static PageLetters Extract(PdfObjectStore store, PdfStream form, PdfDictionary? inherited = null)
    {
        var extractor = new TextExtractor(store);
        extractor.Run(store.DecodeBytes(form), store.Get<PdfDictionary>(form, "Resources") ?? inherited, Matrix.FromArray(store.Get<PdfArray>(form, "Matrix")), 0);
        return new PageLetters(extractor._letters, extractor._budget >= 0);
    }

    private void Run(byte[] content, PdfDictionary? resources, Matrix initial, int depth) => Run(ContentStreamReader.Read(content), resources, initial, depth);

    private void Run(IEnumerable<ContentOperation> content, PdfDictionary? resources, Matrix initial, int depth, TextState? inherited = null)
    {
        var state = inherited is null ? new TextState { Ctm = initial } : inherited with { Ctm = initial, Tm = Matrix.Identity, Tlm = Matrix.Identity };
        var context = new RunContext(state, resources, depth);
        foreach (var operation in content)
        {
            if (Operators.TryGetValue(operation.Operator, out var op) && operation.Operands.Count >= op.Operands)
            {
                op.Run(this, context, operation.Operands);
            }
        }
    }

    private static void ShowNextLine(TextExtractor extractor, RunContext context, PdfObject text)
    {
        context.State.MoveLine(0, -context.State.Leading);
        extractor.Show(context.State, text);
    }

    private static void ShowSpaced(TextExtractor extractor, RunContext context, IReadOnlyList<PdfObject> o)
    {
        context.State.WordSpacing = Number(o[0]);
        context.State.CharSpacing = Number(o[1]);
        ShowNextLine(extractor, context, o[2]);
    }

    private PdfStream? FormNamed(PdfDictionary? resources, PdfName? name) =>
        name is not null && _store.Get(_store.Get<PdfDictionary>(resources, "XObject"), name.Value) is PdfStream stream
        && _store.Get(stream, "Subtype") is PdfName { Value: "Form" }
            ? stream
            : null;

    private void RunForm(PdfDictionary? resources, PdfName? name, TextState inherited, int depth)
    {
        // A form that is already being run (a form drawing itself) is skipped.
        if (FormNamed(resources, name) is not { } form || !_activeForms.Add(form))
        {
            return;
        }

        try
        {
            if (_budget >= 0 && FormOperations(form) is { Count: > 0 } content)
            {
                _budget -= content.Count;
                var matrix = Matrix.FromArray(_store.Get<PdfArray>(form, "Matrix")).Multiply(inherited.Ctm);
                Run(content, _store.Get<PdfDictionary>(form, "Resources") ?? resources, matrix, depth + 1, inherited);
            }
        }
        finally
        {
            _activeForms.Remove(form);
        }
    }

    // What a form does to the text, read once however many times the page draws it; empty when it shows none.
    private List<ContentOperation> FormOperations(PdfStream form)
    {
        if (!_formOperations.TryGetValue(form, out var operations))
        {
            operations = ContentStreamReader.Read(Content(form) ?? []).Where(o => Operators.ContainsKey(o.Operator)).ToList();
            _formOperations[form] = operations = operations.Exists(o => o.Operator is "Tj" or "TJ" or "'" or "\"" or "Do") ? operations : [];
        }

        return operations;
    }

    // The content of a form, null when it cannot be decoded (damaged data, a filter the reader does not support):
    // such a form draws no letters.
    private byte[]? Content(PdfStream form)
    {
        try
        {
            return _store.DecodeBytes(form);
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException)
        {
            return null;
        }
    }

    private PdfFontDecoder? Font(PdfDictionary? resources, PdfName? name)
    {
        var fonts = _store.Get<PdfDictionary>(resources, "Font");
        if (name is null || _store.Get(fonts, name.Value) is not PdfDictionary dictionary)
        {
            return null;
        }

        if (!_fonts.TryGetValue(dictionary, out var decoder))
        {
            decoder = new PdfFontDecoder(_store, dictionary);
            _fonts[dictionary] = decoder;
        }

        return decoder;
    }

    private void ShowArray(TextState state, PdfArray array)
    {
        foreach (var item in array.Items)
        {
            if (item is PdfNumber adjustment)
            {
                state.Adjust(adjustment.Value);
            }
            else
            {
                Show(state, item);
            }
        }
    }

    private void Show(TextState state, PdfObject text)
    {
        if (text is not PdfString s || state.Font is not { } font)
        {
            return;
        }

        foreach (var glyph in font.Decode(s.Bytes))
        {
            var (trm, advance) = state.Place(glyph);
            AddLetter(glyph, font, state, trm, advance);
            state.Advance(advance);
        }
    }

    private void AddLetter(DecodedGlyph glyph, PdfFontDecoder font, TextState state, Matrix trm, double advance)
    {
        // The line of a vertical font runs down from the point its glyphs hang from.
        var vertical = glyph.Vertical is not null;
        var (x, y) = glyph.Vertical is { } hung ? trm.Transform(hung.OriginX, hung.OriginY) : trm.Transform(0, 0);
        var width = Math.Max(glyph.Advance, 0);
        var corners = new[] { trm.Transform(0, font.Descent), trm.Transform(width, font.Descent), trm.Transform(0, font.Ascent), trm.Transform(width, font.Ascent) };
        var box = new PdfRectangle(corners.Min(c => c.X), corners.Min(c => c.Y), corners.Max(c => c.X), corners.Max(c => c.Y));
        // The advance already holds the horizontal scale (ISO 32000-1 §9.4.4): it moves along the text matrix.
        var (endX, endY) = state.Tm.Multiply(state.Ctm).Transform(vertical ? 0 : advance, vertical ? advance : 0);
        var (originX, originY) = state.Tm.Multiply(state.Ctm).Transform(0, 0);
        var length = Math.Sqrt(((endX - originX) * (endX - originX)) + ((endY - originY) * (endY - originY)));
        var size = state.FontSize * Math.Sqrt((trm.C * trm.C) + (trm.D * trm.D)) / Math.Max(Math.Abs(state.FontSize), 1e-9);
        var rotation = Math.Round((vertical ? Math.Atan2(-trm.D, -trm.C) : Math.Atan2(trm.B, trm.A)) * 180 / Math.PI, 2);
        var name = font.BaseFont.Contains('+') ? font.BaseFont[(font.BaseFont.IndexOf('+') + 1)..] : font.BaseFont;
        _budget -= _activeForms.Count > 0 ? CostOfLetter : 0;
        _letters.Add(new PdfLetter(glyph.Text, x, y, length, box, name, Math.Round(size, 3), rotation, state.RenderMode));
    }

    private static double Number(PdfObject value) => value is PdfNumber n ? n.Value : 0;

    /// <summary>The state of one content stream run: the text state, its saved copies and where it runs.</summary>
    private sealed class RunContext(TextState state, PdfDictionary? resources, int depth)
    {
        public TextState State { get; set; } = state;

        public Stack<TextState> Saved { get; } = new();

        public PdfDictionary? Resources { get; } = resources;

        public int Depth { get; } = depth;
    }

    private sealed record TextState : PdfTextPosition;
}
