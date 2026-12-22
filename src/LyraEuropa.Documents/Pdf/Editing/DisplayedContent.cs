// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using System.Text;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// Writes a content stream again with the operators that draw, each with the operands it takes, and collects the
/// resources they use under neutral names. Marked content, comments, operands left over and operators nobody knows are
/// not written; nor is what a layer hidden by default holds, or a text that is painted with nothing, the text after it
/// keeping its place. A form starts with the text state in force where it is drawn (<paramref name="start"/>).
/// </summary>
internal sealed class DisplayedContent(DisplayedObjects objects, PdfDictionary? resources, DisplayedText? start = null)
{
    // The operators whose operands are numbers, with their count.
    private static readonly Dictionary<string, int> Numeric = new(StringComparer.Ordinal)
    {
        ["w"] = 1, ["J"] = 1, ["j"] = 1, ["M"] = 1, ["i"] = 1, ["cm"] = 6, ["m"] = 2, ["l"] = 2, ["c"] = 6, ["v"] = 4, ["y"] = 4, ["h"] = 0, ["re"] = 4,
        ["S"] = 0, ["s"] = 0, ["f"] = 0, ["F"] = 0, ["f*"] = 0, ["B"] = 0, ["B*"] = 0, ["b"] = 0, ["b*"] = 0, ["n"] = 0, ["W"] = 0, ["W*"] = 0,
        ["Tc"] = 1, ["Tw"] = 1, ["Tz"] = 1, ["TL"] = 1, ["Tr"] = 1, ["Ts"] = 1, ["Td"] = 2, ["TD"] = 2, ["Tm"] = 6, ["T*"] = 0, ["BT"] = 0, ["ET"] = 0,
        ["d0"] = 2, ["d1"] = 6, ["g"] = 1, ["G"] = 1, ["rg"] = 3, ["RG"] = 3, ["k"] = 4, ["K"] = 4,
    };

    private static readonly HashSet<string> Paints = new(StringComparer.Ordinal) { "S", "s", "f", "F", "f*", "B", "B*", "b", "b*" };
    private static readonly HashSet<string> Marks = new(StringComparer.Ordinal) { "BMC", "BDC", "EMC", "MP", "DP" };

    private readonly MemoryStream _output = new();
    private readonly Dictionary<(string Category, string Name, DisplayedText? Start), string?> _names = [];
    private readonly Stack<bool> _marks = new();
    private readonly Stack<DisplayedText> _saved = new();
    private DisplayedText _state = start is null ? new DisplayedText() : start with { };
    private int _hidden;
    private bool _isInText;

    /// <summary>The text the content shows, a space after each string drawn.</summary>
    public StringBuilder Text { get; } = new();

    /// <summary>The resources the content uses, under the names it now gives them.</summary>
    public PdfDictionary Resources { get; } = new();

    private bool IsHidden => _hidden > 0;

    /// <summary>The content again; it closes every <c>q</c> it opens and no other.</summary>
    public byte[] Write(byte[] content)
    {
        KeepDefaultSpaces();
        foreach (var operation in ContentStreamReader.Read(content))
        {
            Step(operation);
        }

        if (_isInText)
        {
            Emit("ET");
        }

        for (; _saved.Count > 0; _saved.Pop())
        {
            Emit("Q");
        }

        objects.CheckShown(Text.ToString());

        return _output.ToArray();
    }

    /// <summary>Draws a form after the content, placed by <paramref name="matrix"/>.</summary>
    public byte[] Drawing(PdfStream form, Matrix matrix)
    {
        _output.SetLength(0);
        Emit("q");
        Emit("cm", [.. new[] { matrix.A, matrix.B, matrix.C, matrix.D, matrix.E, matrix.F }.Select(PdfNumber.Read)]);
        Emit("Do", Add("XObject", objects.Form(form, resources)));
        Emit("Q");
        return _output.ToArray();
    }

    private void Step(ContentOperation operation)
    {
        var (op, operands) = (operation.Operator, operation.Operands);
        if (op is "q" or "Q")
        {
            Save(op);
        }
        else if (Marks.Contains(op))
        {
            Mark(op, operands);
        }
        else if (Numeric.TryGetValue(op, out var count))
        {
            Plain(op, operands, count);
        }
        else if (operands.Count > 0)
        {
            Named(operation);
        }
    }

    private void Save(string op)
    {
        if (op == "q")
        {
            _saved.Push(_state with { });
            Emit(op);
        }
        else if (_saved.TryPop(out var state))
        {
            _state = state;
            Emit(op);
        }
    }

    private void Mark(string op, IReadOnlyList<PdfObject> operands)
    {
        if (op == "EMC")
        {
            _hidden -= _marks.TryPop(out var hid) && hid ? 1 : 0;
            return;
        }

        var properties = op is "BDC" or "DP" && operands.Count > 1 ? operands[^1] is PdfName name ? Resource("Properties", name) : operands[^1] : null;
        var isLayer = operands.Count > 0 && operands[0] is PdfName { Value: "OC" };
        if (properties is PdfDictionary { } said && !isLayer)
        {
            objects.Losses.Mark(said);
        }

        if (op is "BMC" or "BDC")
        {
            var hides = isLayer && objects.Layers.Hides(properties);
            _marks.Push(hides);
            _hidden += hides ? 1 : 0;
        }
    }

    private void Plain(string op, IReadOnlyList<PdfObject> operands, int count)
    {
        // What an operator does not take is not drawn: a viewer reads the last ones.
        var numbers = operands.OfType<PdfNumber>().TakeLast(count).ToArray<PdfObject>();
        if (numbers.Length < count)
        {
            return;
        }

        Follow(op, numbers);
        Emit(IsHidden && Paints.Contains(op) ? "n" : op, numbers);
    }

    private void Follow(string op, PdfObject[] numbers)
    {
        var value = numbers.Length == 1 ? PdfNumber.ValueOf(numbers[0]) : 0;
        switch (op)
        {
            case "Tc":
                _state.CharSpacing = value;
                break;
            case "Tw":
                _state.WordSpacing = value;
                break;
            case "Tz":
                _state.HorizontalScale = value / 100;
                break;
            case "Tr":
                _state.RenderMode = (int)value;
                break;
            case "BT" or "ET":
                _isInText = op == "BT";
                break;
        }
    }

    // The operators that show a text with the current font.
    private static readonly HashSet<string> Shows = new(StringComparer.Ordinal) { "Tj", "TJ", "'", "\"" };

    // The operators that name something, or show something.
    private void Named(ContentOperation operation)
    {
        var (op, operands) = (operation.Operator, operation.Operands);
        if (Shows.Contains(op))
        {
            Show(op, operands);
        }
        else if (op == "BI")
        {
            Inline(operation);
        }
        else if (op is "Do" or "gs" or "sh" && operands[^1] is PdfName name)
        {
            Resourced(op, name);
        }
        else if (op is "Tf" or "d" && operands.Count > 1 && operands[^1] is PdfNumber value)
        {
            Set(operands[^2], value);
        }
        else
        {
            Color(op, operands);
        }
    }

    private void Resourced(string op, PdfName name)
    {
        if (op == "Do")
        {
            Draw(name);
        }
        else if (op == "sh")
        {
            Emit(op, IsHidden ? null : Name("Shading", name, () => objects.Shading(Resource("Shading", name), resources)));
        }
        else if (Resource("ExtGState", name) is PdfDictionary state)
        {
            if (objects.Get<PdfArray>(state, "Font") is { Count: 2 } font)
            {
                (_state.Font, _state.FontSize) = (objects.Resolve(font[0]) as PdfDictionary, PdfNumber.ValueOf(objects.Resolve(font[1])));
            }

            _state.FillAlpha = objects.Get<PdfNumber>(state, "ca")?.Value ?? _state.FillAlpha;
            _state.StrokeAlpha = objects.Get<PdfNumber>(state, "CA")?.Value ?? _state.StrokeAlpha;
            Emit(op, Name("ExtGState", name, () => objects.State(state, resources)));
        }
    }

    // The font and its size, or the dashes of a line and where they start.
    private void Set(PdfObject what, PdfNumber value)
    {
        if (what is PdfName font)
        {
            Select(font, value);
        }
        else if (what is PdfArray dashes)
        {
            Emit("d", new PdfArray(dashes.Items.OfType<PdfNumber>()), value);
        }
    }

    private void Color(string op, IReadOnlyList<PdfObject> operands)
    {
        if (op == "ri")
        {
            Emit(op, DisplayedObjects.Known(operands[^1], DisplayedNames.Intents));
        }
        else if (op is "cs" or "CS" && operands[^1] is PdfName space)
        {
            Emit(op, Space(space));
        }
        else if (op is "sc" or "SC" or "scn" or "SCN")
        {
            PdfObject[] numbers = [.. operands.OfType<PdfNumber>()];
            if (operands[^1] is not PdfName name)
            {
                Emit(op, numbers);
            }
            else if (Name("Pattern", name, () => objects.Pattern(Resource("Pattern", name), resources)) is { } pattern)
            {
                Emit(op, [.. numbers, pattern]);
            }
        }
    }

    private void Select(PdfName name, PdfNumber size)
    {
        _state.Font = Resource("Font", name) as PdfDictionary;
        _state.FontSize = size.Value;
        if (_state.Font is { } font)
        {
            Emit("Tf", Name("Font", name, () => objects.Fonts.Use(font)), size);
        }
        else
        {
            // Some viewers draw the text with a font of their own.
            Emit("Tf", PdfName.Of("F0"), size);
        }
    }

    private void Show(string op, IReadOnlyList<PdfObject> operands)
    {
        var last = operands[^1];
        var shown = last is PdfArray array ? array.Items : [last];
        var kept = shown.Where(i => i is PdfString or PdfNumber).ToList();
        if (op == "\"" && operands.Count >= 3)
        {
            (_state.WordSpacing, _state.CharSpacing) = (PdfNumber.ValueOf(operands[^3]), PdfNumber.ValueOf(operands[^2]));
        }

        if (IsHidden)
        {
            Move(op, kept);
        }
        else if (IsInvisible())
        {
            objects.Losses.Add(RedactGapCodes.RedactHiddenTextRemoved, objects.Page);
            Move(op, kept);
        }
        else
        {
            Note(kept);
            EmitText(op, operands, kept);
        }
    }

    // The letters of a Type 3 font are drawings: the rendering mode does not hide them.
    private bool IsInvisible() => (_state.IsUnpainted || _state.IsFlat) && (_state.Font is null || objects.Resolve(_state.Font["Subtype"]) is not PdfName { Value: "Type3" });

    // What a text that is seen says, and the letters its font needs.
    private void Note(List<PdfObject> kept)
    {
        if (_state.Font is null && kept.Exists(i => i is PdfString { Bytes.Length: > 0 }))
        {
            // Some viewers draw it all the same.
            objects.Context.Gaps.Add(RedactGapCodes.RedactTextUnreadable, objects.Page);
        }

        objects.Fonts.Shows(_state.Font, kept.OfType<PdfString>(), Text, resources);
        Text.Append(' ');
    }

    private void EmitText(string op, IReadOnlyList<PdfObject> operands, List<PdfObject> kept)
    {
        var last = operands[^1];
        if (op == "TJ")
        {
            Emit(op, new PdfArray(kept));
        }
        else if (last is PdfString && op != "\"")
        {
            Emit(op, last);
        }
        else if (last is PdfString && operands.Count >= 3)
        {
            Emit(op, operands[^3] as PdfNumber, operands[^2] as PdfNumber, last);
        }
    }

    // A hidden text is not written: only the move it makes along its line.
    private void Move(string op, List<PdfObject> shown)
    {
        if (op is "'" or "\"")
        {
            if (op == "\"")
            {
                Emit("Tw", PdfNumber.Of(_state.WordSpacing));
                Emit("Tc", PdfNumber.Of(_state.CharSpacing));
            }

            Emit("T*");
        }

        double moved = 0;
        foreach (var item in shown)
        {
            moved += item is PdfString text ? Advance(text) : -PdfNumber.ValueOf(item) / 1000 * _state.FontSize * _state.HorizontalScale;
        }

        var scale = _state.FontSize * _state.HorizontalScale;
        if (moved != 0 && Math.Abs(scale) > 1e-9)
        {
            Emit("TJ", new PdfArray(PdfNumber.Read(-moved * 1000 / scale)));
        }
        else if (moved != 0)
        {
            objects.Losses.Add(RedactGapCodes.RedactGlyphsMayMove, objects.Page);
        }
    }

    private double Advance(PdfString text) => _state.Font is not { } font ? 0 : objects.Context.Font(font).Decode(text.Bytes)
        .Sum(g => g.Place(_state.FontSize, _state.CharSpacing, _state.WordSpacing, _state.HorizontalScale, 0, Matrix.Identity, Matrix.Identity).Advance);

    private void Draw(PdfName name)
    {
        if (IsHidden || Resource("XObject", name) is not PdfStream drawing || objects.Layers.Hides(objects.Get(drawing, "OC")))
        {
            return;
        }

        var kind = (objects.Get(drawing, "Subtype") as PdfName)?.Value;
        if (kind == "Form")
        {
            var text = objects.Starting(drawing, _state);
            Emit("Do", Name("XObject", name, () => objects.Form(drawing, resources, text), text));
        }
        else if (kind == "Image")
        {
            Emit("Do", Name("XObject", name, () => objects.Image(drawing)));
        }
    }

    // An inline image, with the entries drawing takes.
    private void Inline(ContentOperation operation)
    {
        var source = (PdfDictionary)operation.Operands[0];
        if (IsHidden)
        {
            return;
        }

        PdfObject? Entry(string key, string full) => objects.Resolve(source[key] ?? source[full]);
        var space = Entry("CS", "ColorSpace");
        var data = objects.Data.Inline(source, space is PdfName ? Resource("ColorSpace", (PdfName)space) ?? space : space, operation.InlineData ?? []);
        var image = new PdfDictionary();
        image.Set("W", Entry("W", "Width") as PdfNumber).Set("H", Entry("H", "Height") as PdfNumber).Set("CS", space is PdfName named ? Space(named) : objects.Colors.Palette(space));
        image.Set("BPC", Entry("BPC", "BitsPerComponent") as PdfNumber).Set("IM", Entry("IM", "ImageMask") as PdfBoolean).Set("I", Entry("I", "Interpolate") as PdfBoolean).Set("D", objects.Numbers(new PdfDictionary().Set("D", Entry("D", "Decode")), "D"));
        image.Set("F", data["Filter"]).Set("DP", data["DecodeParms"]);
        ContentStreamWriter.Write(_output, new ContentOperation("BI", [image], data.Data), []);
    }

    private PdfName? Space(PdfName space) => DisplayedNames.DeviceSpaces.Contains(space.Value) ? space
        : Name("ColorSpace", space, () => objects.Colors.Space(Resource("ColorSpace", space), resources));

    // The spaces that stand for the device ones are never named by the content.
    private void KeepDefaultSpaces()
    {
        foreach (var name in new[] { "DefaultGray", "DefaultRGB", "DefaultCMYK" })
        {
            if (Resource("ColorSpace", PdfName.Of(name)) is { } space)
            {
                Resources.Set("ColorSpace", (Resources["ColorSpace"] as PdfDictionary ?? new PdfDictionary()).Set(name, objects.Colors.Space(space, null)));
            }
        }
    }

    private PdfObject? Resource(string category, PdfName name) => objects.Get(objects.Get<PdfDictionary>(resources, category), name.Value);

    // The new name of a resource, null when there is nothing to draw with under the old one.
    private PdfName? Name(string category, PdfName name, Func<PdfObject?> make, DisplayedText? text = null)
    {
        if (!_names.TryGetValue((category, name.Value, text), out var fresh))
        {
            _names[(category, name.Value, text)] = fresh = Resource(category, name) is not null && make() is { } value ? Add(category, value).Value : null;
        }

        return fresh is null ? null : PdfName.Of(fresh);
    }

    private PdfName Add(string category, PdfObject value)
    {
        var entries = Resources[category] as PdfDictionary ?? new PdfDictionary();
        var name = category[..1] + (entries.Entries.Count + 1).ToString(CultureInfo.InvariantCulture);
        Resources.Set(category, entries.Set(name, value));
        return PdfName.Of(name);
    }

    private void Emit(string op, params ReadOnlySpan<PdfObject?> operands)
    {
        foreach (var operand in operands)
        {
            if (operand is null)
            {
                return;
            }
        }

        foreach (var operand in operands)
        {
            PdfSerializer.Write(operand!, _output);
            _output.WriteByte((byte)' ');
        }

        PdfSerializer.Ascii(_output, op);
        _output.WriteByte((byte)'\n');
    }
}
