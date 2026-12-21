// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using LyraEuropa.Documents.Internal;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;
using static LyraEuropa.Documents.Pdf.Editing.RedactionState;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// Rewrites a content stream without what lies under the redaction areas: each glyph whose box meets an area is
/// taken out of its string (the glyphs after it keep their place through a <c>TJ</c> adjustment), an image that an
/// area covers is dropped, one it meets is redrawn with the pixels under the area set to the fill colour, inline
/// images an area meets are dropped, forms and soft masks an area meets are rewritten the same way, and marked content around
/// what lies under an area loses its <c>ActualText</c>, <c>Alt</c> and <c>E</c> entries. Everything else is written back as read.
/// </summary>
internal sealed class RedactionRewriter
{
    private const int MaxFormDepth = 12;
    private static readonly string[] ReplacementKeys = ["ActualText", "Alt", "E"];

    private readonly RedactionContext _context;
    private readonly PdfDictionary? _resources;
    private readonly int _depth;
    private readonly List<ContentOperation> _output = [];
    private readonly Stack<int> _marked = new();
    private readonly HashSet<int> _dirtyMarks = [];
    private readonly RedactionResources _changes;
    private RedactionState _state;
    private readonly Stack<RedactionState> _saved = new();
    private readonly RedactionPatterns _patterns;
    private readonly Func<PdfName?, PdfFontDecoder?> _font;
    private readonly Action<PdfName?, RedactionState> _extGState;
    private bool _changed;

    // True in a form whose BBox no area meets: what it draws under one is clipped away, but text is found and read there
    // all the same, so it is removed too. Nothing else is reported or refused for content no page shows.
    private bool _clipped;

    // What stands for the drawing or graphics state the current operation named.
    private string _became = string.Empty;

    private RedactionRewriter(RedactionContext context, PdfDictionary? resources, Matrix ctm, int depth, RedactionState? inherited)
    {
        _context = context;
        _resources = resources;
        _depth = depth;
        _patterns = new RedactionPatterns(context);
        _changes = new RedactionResources(context.Store, resources);
        (_font, _extGState) = (Font, ApplyExtGState);

        // The pattern colours are named in the resources of the stream that set them: a form's own are not those.
        _state = inherited is null ? new RedactionState { Ctm = ctm } : inherited with { Ctm = ctm, Tm = Matrix.Identity, Tlm = Matrix.Identity, FillPattern = null, StrokePattern = null };
    }

    // The rewritten content and resources; null when nothing under the areas was found. For a form, "inherited" is the
    // graphics state in force at its Do, whose text state (font, size, spacing, scale, leading, rise) the form's
    // content starts with (ISO 32000-1 8.10.1).
    public static (byte[] Content, PdfDictionary? Resources)? Rewrite(RedactionContext context, byte[] content, PdfDictionary? resources, Matrix ctm, int depth, RedactionState? inherited = null, bool clipped = false)
    {
        var rewriter = new RedactionRewriter(context, resources, ctm, depth, inherited) { _clipped = clipped };
        foreach (var operation in ContentStreamReader.Read(content))
        {
            rewriter.Step(operation);
        }

        return rewriter._changed ? (rewriter.Serialize(), rewriter._changes.Patched(rewriter._output)) : null;
    }

    private void Step(ContentOperation operation)
    {
        var before = _output.Count;
        _became = string.Empty;
        if (!Replaced(operation))
        {
            _output.Add(operation);
        }
        else if (_depth == 0)
        {
            _context.Edits.Add((operation.Start, operation.End, _became.Length > 0 ? _became : Text(_output.Skip(before))));
        }
    }

    private static string Text(IEnumerable<ContentOperation> operations)
    {
        using var output = new MemoryStream();
        foreach (var operation in operations)
        {
            WriteOperation(output, operation.Operator, operation.Operands);
        }

        return System.Text.Encoding.Latin1.GetString(output.ToArray());
    }

    // True when the operation was replaced or dropped; otherwise its effect on the state is followed.
    private bool Replaced(ContentOperation operation)
    {
        var o = operation.Operands;
        if (operation.Operator is "Tj" or "'" or "\"" or "TJ")
        {
            return o.Count > 0 && Show(operation);
        }

        if (operation.Operator == "Do")
        {
            return o.Count > 0 && o[0] is PdfName name && Draw(name);
        }

        if (operation.Operator == "gs")
        {
            return SetState(operation);
        }

        if (operation.Operator == "BI")
        {
            return DropInline();
        }

        Track(operation);
        return false;
    }

    private void Track(ContentOperation operation)
    {
        switch (operation.Operator)
        {
            case "q":
                _saved.Push(_state with { });
                break;
            case "Q":
                _state = _saved.Count > 0 ? _saved.Pop() : _state;
                break;
            case "BDC" or "BMC":
                _marked.Push(_output.Count);
                break;
            case "EMC":
                _marked.TryPop(out _);
                break;
            default:
                TrackPath(operation);
                break;
        }
    }

    // Path construction and painting, which tell where a pattern colour is used; the rest moves the state.
    private void TrackPath(ContentOperation operation)
    {
        if (RedactionPatterns.Constructs(operation.Operator))
        {
            _patterns.Construct(operation, _state.Ctm);
        }
        else if (RedactionPatterns.Ends(operation.Operator))
        {
            RemoveShowingPatterns(_patterns.Painted(operation.Operator, _state));
            if (_patterns.PaintedUnderArea)
            {
                PaintOver();
            }
        }
        else if (operation.Operator == "sh")
        {
            // A shading fills the clipping path, which is not followed: it counts as under the areas.
            PaintOver();
        }
        else
        {
            _state.Apply(operation, _font, _extGState);
        }
    }

    // A vector drawing under an area stays, painted over, but no longer the text that says what it shows.
    private void PaintOver()
    {
        if (_clipped)
        {
            return;
        }

        _context.VectorsUnderAreas++;
        if (_depth > 0)
        {
            _context.Gaps.Add(DocumentGap.Of(RedactGapCodes.RedactVectorsPaintedOver));
        }

        CleanMarks();
    }

    // The marked content open here loses its replacement texts when the content is written.
    private void CleanMarks()
    {
        foreach (var mark in _marked.Where(_dirtyMarks.Add))
        {
            _changed |= !ReferenceEquals(Cleaned(_output[mark]), _output[mark].Operands);
        }
    }

    // A tiling pattern that shows text or images and is painted under an area leaves the page resources, for it is
    // redrawn by the viewer in every cell and cannot be rewritten with the page: the area is painted over its place.
    private void RemoveShowingPatterns(IEnumerable<string> names)
    {
        if (_clipped)
        {
            return;
        }

        foreach (var name in names.Where(n => !_changes.IsRemovedPattern(n) && _patterns.ShowsContent(_resources, n)))
        {
            _changes.RemovePattern(name);
            _context.Traces.RemovedWhole((PdfStream)_context.Store.Get(_context.Store.Get<PdfDictionary>(_resources, "Pattern"), name)!, _resources);
            _context.Gaps.Add(DocumentGap.Of(RedactGapCodes.RedactTilingPatternsRemoved));
            _changed = true;
        }
    }

    private bool DropInline()
    {
        if (!_context.Touches(RedactionContext.Bounds(_state.Ctm)))
        {
            return false;
        }

        _context.RemovedImages++;
        _changed = true;
        CleanMarks();
        return true;
    }

    internal void ApplyExtGState(PdfName? name, RedactionState state) => _patterns.ApplyExtGState(_resources, name, state);

    internal PdfFontDecoder? Font(PdfName? name) =>
        name is not null && _context.Store.Get(_context.Store.Get<PdfDictionary>(_resources, "Font"), name.Value) is PdfDictionary dictionary ? _context.Font(dictionary) : null;

    // A graphics state whose soft mask draws something under an area takes a mask rewritten like a form. A mask that
    // cannot be rewritten becomes an empty one, never none: what it hid stays hidden.
    private bool SetState(ContentOperation operation)
    {
        _state.Apply(operation, _font, _extGState);
        var store = _context.Store;
        if (operation.Operands.Count == 0 || operation.Operands[0] is not PdfName name
            || store.Get<PdfDictionary>(store.Get<PdfDictionary>(_resources, "ExtGState"), name.Value) is not { } state
            || store.Get<PdfDictionary>(state, "SMask") is not { } mask || store.Get(mask, "G") is not PdfStream group
            || Rewritten(group, null) is not (true, var copy))
        {
            return false;
        }

        copy ??= _context.Traces.Add(Without(group, [], "Resources"));
        var fresh = _changes.AddState(name.Value, RedactionResources.Copied(state).Set("SMask", RedactionResources.Copied(mask).Set("G", copy)));
        _output.Add(new ContentOperation("gs", [PdfName.Of(fresh)]));
        _became = "gs " + _context.Traces.Identity(copy);
        _changed = true;
        return true;
    }

    // A text-showing operation: written back as it is when no glyph meets an area, else as a TJ without those glyphs.
    private bool Show(ContentOperation operation)
    {
        var o = operation.Operands;
        var spaced = operation.Operator == "\"" && o.Count >= 3;
        var nextLine = operation.Operator is "'" or "\"";
        if (spaced)
        {
            _state.WordSpacing = Number(o[0]);
            _state.CharSpacing = Number(o[1]);
        }

        if (nextLine)
        {
            _state.MoveLine(0, -_state.Leading);
        }

        var kept = new List<PdfObject>();
        if (!ShowItems(o[^1] is PdfArray array ? array.Items : [o[^1]], kept))
        {
            return false;
        }

        _changed = true;
        CleanMarks();
        if (spaced)
        {
            _output.Add(new ContentOperation("Tw", [o[0]]));
            _output.Add(new ContentOperation("Tc", [o[1]]));
        }

        if (nextLine)
        {
            _output.Add(new ContentOperation("T*", []));
        }

        _output.Add(new ContentOperation("TJ", [new PdfArray(kept)]));
        return true;
    }

    private bool ShowItems(IEnumerable<PdfObject> items, List<PdfObject> kept)
    {
        var removed = false;
        foreach (var item in items)
        {
            if (item is PdfNumber adjustment)
            {
                _state.Advance(-adjustment.Value / 1000 * _state.FontSize * _state.HorizontalScale);
                kept.Add(item);
            }
            else if (item is PdfString text)
            {
                removed |= ShowString(text, kept);
            }
        }

        return removed;
    }
    private bool ShowString(PdfString text, List<PdfObject> kept)
    {
        if (_state.Font is not { } font)
        {
            // Without the font the glyph boxes cannot be computed, so what lies under an area cannot be told from
            // what does not: keeping the text would give a document that looks redacted and is not.
            if (text.Bytes.Length == 0 || _clipped)
            {
                kept.Add(text);
                return false;
            }

            throw new PdfRedactionException("Text is shown with a font that cannot be resolved (no Tf before it, or a Tf naming a font missing from the resources), so it cannot be checked against the redaction areas; the redaction is refused.");
        }

        var removed = false;
        var segment = new List<byte>();
        double skipped = 0;
        foreach (var glyph in font.Decode(text.Bytes))
        {
            var trm = new Matrix(_state.FontSize * _state.HorizontalScale, 0, 0, _state.FontSize, 0, _state.Rise).Multiply(_state.Tm).Multiply(_state.Ctm);
            var advance = ((glyph.Advance * _state.FontSize) + _state.CharSpacing + (glyph.IsWordSpace ? _state.WordSpacing : 0)) * _state.HorizontalScale;
            if (_context.Touches(GlyphBox(font, glyph, trm)))
            {
                removed = true;
                skipped += advance;
                RemoveGlyph(font, glyph, trm, advance);
            }
            else
            {
                Flush(kept, segment, ref skipped);
                for (var i = glyph.Length - 1; i >= 0; i--)
                {
                    segment.Add((byte)(glyph.Code >> (8 * i)));
                }
            }

            _state.Advance(advance);
        }

        Flush(kept, segment, ref skipped);
        if (removed)
        {
            RemoveShowingPatterns(_state.TextPatterns());
        }

        return removed;
    }

    private void RemoveGlyph(PdfFontDecoder font, DecodedGlyph glyph, Matrix trm, double advance)
    {
        _context.RemovedGlyphs++;
        _context.RemovedText.Append(glyph.Text);
        var scale = _state.FontSize * _state.HorizontalScale;
        var end = trm.Transform(Math.Abs(scale) > 1e-9 ? advance / scale : 0, 0);
        _context.Removed.AddGlyph(glyph.Text, trm.Transform(0, 0), end, Math.Sqrt((trm.C * trm.C) + (trm.D * trm.D)));
        _context.RemovedGlyphOf(font, glyph.Code);
    }

    // Where a glyph can draw. A Type 3 glyph is a drawing of any size: its box is the font's FontBBox through its
    // FontMatrix, and when that is unknown (absent, malformed or all zeros) the glyph is taken to reach a font size
    // away from its origin in every direction, so that an area near it removes it rather than leaving ink behind.
    private static PdfRectangle GlyphBox(PdfFontDecoder font, DecodedGlyph glyph, Matrix trm)
    {
        if (!font.IsType3)
        {
            return RedactionContext.Bounds(trm, Math.Max(glyph.Advance, 0), font.Ascent - font.Descent, 0, font.Descent);
        }

        return font.GlyphBounds is { } b
            ? RedactionContext.Bounds(trm, b.X1 - b.X0, b.Y1 - b.Y0, b.X0, b.Y0)
            : RedactionContext.Bounds(trm, Math.Max(glyph.Advance, 0) + 2, 2, -1, -1);
    }

    // The kept codes so far, then the room the removed glyphs took, as a TJ adjustment in thousandths of the font size.
    private void Flush(List<PdfObject> kept, List<byte> segment, ref double skipped)
    {
        if (segment.Count > 0)
        {
            kept.Add(new PdfString([.. segment], hex: true));
            segment.Clear();
        }

        if (skipped != 0)
        {
            var scale = _state.FontSize * _state.HorizontalScale;
            if (Math.Abs(scale) > 1e-9)
            {
                kept.Add(PdfNumber.Of(Math.Round(-skipped * 1000 / scale, 4)));
            }
            else
            {
                _context.Gaps.Add(DocumentGap.Of(RedactGapCodes.RedactGlyphsMayMove));
            }

            skipped = 0;
        }
    }

    // An image or form XObject: true when the operation was replaced or dropped.
    private bool Draw(PdfName name)
    {
        var store = _context.Store;
        if (store.Get(store.Get<PdfDictionary>(_resources, "XObject"), name.Value) is not PdfStream stream)
        {
            return false;
        }

        var vectors = _context.VectorsUnderAreas;
        var subtype = store.Get(stream, "Subtype") is PdfName { } kind ? kind.Value : string.Empty;
        var replaced = subtype switch
        {
            "Image" => DrawImage(name, stream),
            "Form" => DrawForm(name, stream),
            _ => false,
        };
        if (replaced)
        {
            _changes.ReplacedDrawing(name.Value);
        }

        if (replaced || _context.VectorsUnderAreas > vectors)
        {
            CleanMarks();
        }

        return replaced;
    }

    private bool DrawImage(PdfName name, PdfStream image)
    {
        var bounds = RedactionContext.Bounds(_state.Ctm);
        if (!_context.Touches(bounds))
        {
            return false;
        }

        _changed = true;

        // A stencil mask is painted with the fill colour in force, which may be a pattern.
        if (_context.Store.Get(image, "ImageMask") is PdfBoolean { Value: true } && _state.FillPattern is { } fill)
        {
            RemoveShowingPatterns([fill]);
        }

        RemoveMasks(image);
        if (_context.Covers(bounds) || Blanked(image, bounds) is not { } copy)
        {
            _context.RemovedImages++;
            _context.Traces.RemovedWhole(image, _resources);
            return true;
        }

        _context.BlankedImages++;
        Replace(name, copy);
        return true;
    }

    // The masks and alternates of an image under an area show it too.
    private void RemoveMasks(PdfStream image)
    {
        var store = _context.Store;
        var alternates = (store.Get<PdfArray>(image, "Alternates")?.Items ?? []).Select(a => store.Get(store.Resolve(a) as PdfDictionary, "Image"));
        foreach (var part in alternates.Append(store.Get(image, "SMask")).Append(store.Get(image, "Mask")).OfType<PdfStream>())
        {
            _context.Traces.RemovedPart(part);
        }
    }

    // The image redrawn, once for every place where the same areas meet it the same way.
    private PdfObject? Blanked(PdfStream image, PdfRectangle bounds)
    {
        var traces = _context.Traces;
        var conditions = string.Join('|', _context.Areas.Where(a => RedactionContext.Touches(a, bounds)).Select(a => a.ToString()).Prepend(_state.Ctm.ToString()).Prepend(traces.Describe(_resources)));
        if (!traces.TryGetCopy(image, conditions, out var copy))
        {
            copy = RedactionImages.Blank(_context, image, _resources, _state.Ctm) is { } blanked ? traces.Copy(image, blanked, traces.Identity(blanked["SMask"])) : null;
            traces.Remember(image, conditions, copy);
        }

        return copy;
    }

    private bool DrawForm(PdfName name, PdfStream form)
    {
        if (_context.Touches(Box(form, FormMatrix(form))))
        {
            // What the form paints with the pattern colour in force at the Do cannot be followed into its own resources.
            RemoveShowingPatterns(new[] { _state.FillPattern, _state.StrokePattern }.OfType<string>());
        }

        var (changed, copy) = Rewritten(form, _state);
        _changed |= changed;
        if (copy is not null)
        {
            Replace(name, copy);
        }

        return changed;
    }

    private Matrix FormMatrix(PdfStream form) => Matrix.FromArray(_context.Store.Get<PdfArray>(form, "Matrix")).Multiply(_state.Ctm);

    private PdfRectangle Box(PdfStream form, Matrix matrix) => _context.Store.Get<PdfArray>(form, "BBox") is { Count: 4 } bbox
        ? RedactionContext.Bounds(matrix, Number(bbox[2]) - Number(bbox[0]), Number(bbox[3]) - Number(bbox[1]), Number(bbox[0]), Number(bbox[1]))
        : RedactionContext.Bounds(Matrix.Identity, 1e9, 1e9, -5e8, -5e8);

    // A form (or the group of a soft mask) drawn here, without what lies under the areas: whether anything did, and
    // the copy that takes its place, null when the form cannot be rewritten and goes whole. "inherited" is the state it
    // starts with, null for a soft mask.
    private (bool Changed, PdfObject? Copy) Rewritten(PdfStream form, RedactionState? inherited)
    {
        var matrix = FormMatrix(form);
        var clipped = _clipped || !_context.Touches(Box(form, matrix));
        if (_depth >= MaxFormDepth || !_context.ActiveForms.Add(form))
        {
            return clipped ? (false, null) : Dropped(form, RedactGapCodes.RedactFormsNestedTooDeep);
        }

        try
        {
            // Resources (ISO 32000-1 8.10.1, ISO 32000-2 8.10.2): a form with its own /Resources is self-contained, so
            // a name its dictionaries lack is not looked up in the page's (the text is then refused, never guessed at);
            // only a form without /Resources (PDF 1.1 and earlier) takes those of the page that draws it. The text
            // state, font included, is part of the graphics state the form inherits at the Do.
            var own = _context.Store.Get<PdfDictionary>(form, "Resources");
            if (Rewrite(_context, _context.Store.DecodeBytes(form), own ?? _resources, matrix, _depth + 1, inherited, clipped) is not { } rewritten)
            {
                return (false, null);
            }

            var resources = own is null ? RedactionResources.DrawnOnly(_context.Store, rewritten.Resources, rewritten.Content) : rewritten.Resources;
            var copy = Without(form, rewritten.Content, "Resources").Set("Resources", resources);
            return (true, _context.Traces.Copy(form, (PdfStream)copy, _context.Traces.Describe(resources)));
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException)
        {
            return clipped ? (false, null) : Dropped(form, RedactGapCodes.RedactUndecodableForms);
        }
        finally
        {
            _context.ActiveForms.Remove(form);
        }
    }

    private (bool Changed, PdfObject? Copy) Dropped(PdfStream form, GapCode reason)
    {
        _context.Gaps.Add(DocumentGap.Of(reason));
        _context.Traces.RemovedWhole(form, _resources);
        return (true, null);
    }

    // The form with another content. What describes or accompanies the original content does not follow: the data
    // applications keep in it, its metadata, associated files, and the external page or proxy that may stand for it.
    private static PdfStream Without(PdfStream form, byte[] content, string replaced)
    {
        var copy = RedactionContext.Compressed(content);
        foreach (var (key, value) in form.Entries.Where(e => e.Key != replaced && e.Key is not ("Length" or "Filter" or "DecodeParms" or "PieceInfo" or "Metadata" or "AF" or "Ref" or "OPI")))
        {
            copy.Set(key, value);
        }

        return copy;
    }

    private void Replace(PdfName name, PdfObject placeholder)
    {
        _output.Add(new ContentOperation("Do", [PdfName.Of(_changes.AddDrawing(name.Value, placeholder))]));
        _became = "Do " + _context.Traces.Identity(placeholder);
    }

    private byte[] Serialize()
    {
        using var output = new MemoryStream();
        for (var i = 0; i < _output.Count; i++)
        {
            var operation = _output[i];
            var operands = _dirtyMarks.Contains(i) ? Cleaned(operation) : operation.Operands;
            if (_depth == 0 && !ReferenceEquals(operands, operation.Operands))
            {
                _context.Edits.Add((operation.Start, operation.End, "cleaned"));
            }

            if (operation.Operator == "BI")
            {
                WriteInline(output, operation);
                continue;
            }

            WriteOperation(output, operation.Operator, operands);
        }

        return output.ToArray();
    }

    private static void WriteOperation(Stream output, string op, IReadOnlyList<PdfObject> operands)
    {
        foreach (var operand in operands)
        {
            PdfSerializer.Write(operand, output);
            output.WriteByte((byte)' ');
        }

        PdfSerializer.Ascii(output, op + "\n");
    }

    // The operands of a marked content operator without its replacement texts; the very same list when it has none.
    private IReadOnlyList<PdfObject> Cleaned(ContentOperation mark)
    {
        var operands = mark.Operands;
        if (mark.Operator != "BDC" || operands.Count < 2)
        {
            return operands;
        }

        var named = operands[1] is PdfName name ? _context.Store.Get(_context.Store.Get<PdfDictionary>(_resources, "Properties"), name.Value) : operands[1];
        if (operands[0] is PdfName { Value: "AF" } && named is not null and not PdfDictionary { Entries.Count: 0 })
        {
            // The files associated with the content hold it in another form.
            _context.Traces.RemovedPart(named);
            return [operands[0], new PdfDictionary()];
        }

        if (named is not PdfDictionary properties || !HasReplacementText(properties))
        {
            return operands;
        }

        _context.ReplacementProperties.Add(properties);
        return [operands[0], WithoutReplacementText(properties)];
    }

    internal static bool HasReplacementText(PdfDictionary properties) => ReplacementKeys.Any(properties.ContainsKey);

    internal static PdfDictionary WithoutReplacementText(PdfDictionary properties) =>
        properties.Entries.Where(e => !ReplacementKeys.Contains(e.Key)).Aggregate(new PdfDictionary(), (d, e) => d.Set(e.Key, e.Value));

    private static void WriteInline(Stream output, ContentOperation operation)
    {
        PdfSerializer.Ascii(output, "BI\n");
        foreach (var (key, value) in ((PdfDictionary)operation.Operands[0]).Entries)
        {
            PdfSerializer.WriteName(key, output);
            output.WriteByte((byte)' ');
            PdfSerializer.Write(value, output);
            output.WriteByte((byte)'\n');
        }

        PdfSerializer.Ascii(output, "ID ");
        output.Write(operation.InlineData);
        PdfSerializer.Ascii(output, "\nEI\n");
    }

}
