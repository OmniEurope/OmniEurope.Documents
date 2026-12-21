// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>What is read in a content stream beyond the drawings it uses.</summary>
[Flags]
internal enum RedactionReading
{
    /// <summary>Nothing more.</summary>
    None = 0,

    /// <summary>The text it shows on the page.</summary>
    Page = 1,

    /// <summary>The text it shows where page text is not read: annotations, patterns, soft masks, Type 3 glyphs.</summary>
    Hidden = 2,

    /// <summary>The strings it holds without showing them: marked content properties, operands of other operators.</summary>
    Operands = 4,
}

/// <summary>
/// Follows the content of the pages to be written, the forms, patterns, glyphs, soft masks and annotations it uses,
/// and tells which objects are drawn (<see cref="Drawn"/>) among those the resources name (<see cref="Named"/>).
/// An object that is named and drawn nowhere can leave the file without a change to any page.
/// </summary>
internal sealed class RedactionUsage(PdfObjectStore store, IReadOnlyDictionary<PdfObject, PdfStream> copies, Func<PdfDictionary, PdfFontDecoder> decoder)
{
    private static readonly string[] Categories = ["XObject", "Pattern", "Font", "ExtGState"];
    private readonly Queue<Work> _pending = new();
    private readonly HashSet<(PdfStream, PdfDictionary?, PdfDictionary?, RedactionReading)> _visited = [];
    private readonly HashSet<PdfDictionary> _listed = new(ReferenceEqualityComparer.Instance);

    private sealed record Work(PdfStream? Stream, byte[]? Content, PdfDictionary? Resources, PdfDictionary? Font, RedactionReading Reading);

    /// <summary>The objects the pages draw or use.</summary>
    public HashSet<PdfObject> Drawn { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>The drawings, patterns, fonts and graphics states the resources name, and the glyphs of the Type 3 fonts used.</summary>
    public HashSet<PdfObject> Named { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>The marked content properties the resources name.</summary>
    public HashSet<PdfDictionary> Properties { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>The glyph procedures among <see cref="Drawn"/>.</summary>
    public HashSet<PdfObject> Glyphs { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>The alternates of the images drawn: the dictionary of each and its image. A viewer may draw them, the page never names them.</summary>
    public List<(PdfDictionary Alternate, PdfObject Image)> Alternates { get; } = [];

    /// <summary>The text pages show, one text for each content stream.</summary>
    public List<string> PageText { get; } = [];

    /// <summary>The text shown or held where the text of a page is not read.</summary>
    public List<string> HiddenText { get; } = [];

    /// <summary>Whether a content whose text was to be read could not be decoded.</summary>
    public bool Unreadable { get; private set; }

    /// <summary>The procedure that draws a code of a Type 3 font.</summary>
    public static PdfStream? GlyphProcedure(PdfObjectStore store, PdfFontDecoder font, uint code) =>
        font.IsType3 && font.GlyphName(code) is { } name ? store.Get(store.Get<PdfDictionary>(font.Dictionary, "CharProcs"), name) as PdfStream : null;

    /// <summary>Follows the content of a page; when part of it could not be read, all that its resources name counts as drawn.</summary>
    public void Page(byte[] content, bool complete, PdfDictionary? resources, RedactionReading reading)
    {
        Unreadable |= !complete && reading != RedactionReading.None;
        if (!complete || (reading == RedactionReading.None && NamesOnlyFonts(resources)))
        {
            // Nothing to tell apart in the second case: the content need not be read.
            DrawAll(resources);
        }

        if (!complete || reading != RedactionReading.None || !NamesOnlyFonts(resources))
        {
            _pending.Enqueue(new Work(null, content, resources, null, reading));
        }

        Drain();
    }

    /// <summary>Follows the appearances, icons and attached file of an annotation.</summary>
    public void Annotation(PdfDictionary annotation, PdfDictionary? pageResources)
    {
        foreach (var form in Appearances(annotation))
        {
            Draw(form, pageResources, null, RedactionReading.Hidden);
        }

        Drawn.UnionWith(AttachedFile(annotation));
        Drain();
    }

    /// <summary>Follows one drawing.</summary>
    public void Drawing(PdfStream drawing, PdfDictionary? resources)
    {
        Draw(drawing, resources, null, RedactionReading.None);
        Drain();
    }

    /// <summary>The appearance and icon forms of an annotation.</summary>
    public IEnumerable<PdfStream> Appearances(PdfDictionary annotation)
    {
        var icons = Get(annotation, "MK") as PdfDictionary;
        var values = (Get(annotation, "AP") as PdfDictionary)?.Entries.Select(e => Resolve(e.Value)).ToList() ?? [];
        values.AddRange(new[] { "I", "RI", "IX" }.Select(key => Get(icons, key)));
        return values.SelectMany(v => v switch
        {
            PdfStream form => [form],
            PdfDictionary states => states.Entries.Select(e => Resolve(e.Value)).OfType<PdfStream>(),
            _ => Array.Empty<PdfStream>(),
        });
    }

    /// <summary>The file specification of an annotation and the files embedded by it.</summary>
    public IEnumerable<PdfObject> AttachedFile(PdfDictionary annotation) => Get(annotation, "FS") is PdfDictionary file ? FileObjects(file) : [];

    /// <summary>A file specification and the files it embeds.</summary>
    public IEnumerable<PdfObject> FileObjects(PdfDictionary file) =>
        [file, .. ((Get(file, "EF") as PdfDictionary)?.Entries ?? []).Select(e => Resolve(e.Value)).OfType<PdfStream>()];

    private PdfObject? Resolve(PdfObject? value) => value is not null && copies.TryGetValue(value, out var copy) ? copy : store.Resolve(value);

    private PdfObject? Get(PdfDictionary? dictionary, string key) => dictionary is null ? null : Resolve(dictionary[key]);

    private PdfObject? Resource(PdfDictionary? resources, string category, PdfObject? name) =>
        name is PdfName n ? Get(Get(resources, category) as PdfDictionary, n.Value) : null;

    private void Drain()
    {
        while (_pending.TryDequeue(out var work))
        {
            List(work.Resources);
            if ((work.Content ?? Decoded(work.Stream!)) is { } content)
            {
                new Reader(this, work).Read(content);
            }
            else
            {
                Unreadable |= work.Reading != RedactionReading.None;
                DrawAll(work.Resources);
            }
        }
    }

    // Fonts that are not Type 3 draw nothing but their letters.
    private bool NamesOnlyFonts(PdfDictionary? resources) =>
        !Entries(resources, "XObject").Concat(Entries(resources, "Pattern")).Concat(Entries(resources, "ExtGState")).Concat(Entries(resources, "Properties")).Any()
        && !Entries(resources, "Font").OfType<PdfDictionary>().Any(IsType3);

    private byte[]? Decoded(PdfStream stream)
    {
        try
        {
            return store.DecodeBytes(stream);
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException)
        {
            return null;
        }
    }

    private void List(PdfDictionary? resources)
    {
        if (resources is null || !_listed.Add(resources))
        {
            return;
        }

        foreach (var category in Categories)
        {
            Named.UnionWith(Entries(resources, category));
        }

        Properties.UnionWith(Entries(resources, "Properties").Where(p => p is not PdfStream).OfType<PdfDictionary>());
    }

    private IEnumerable<PdfObject> Entries(PdfDictionary? resources, string category) =>
        ((Get(resources, category) as PdfDictionary)?.Entries ?? []).Select(e => Resolve(e.Value)).OfType<PdfObject>();

    // Content that cannot be read may use anything its resources name.
    private void DrawAll(PdfDictionary? resources)
    {
        List(resources);
        foreach (var drawing in Entries(resources, "XObject").Concat(Entries(resources, "Pattern")).ToList())
        {
            DrawOrPaint(drawing, resources);
        }

        foreach (var state in Entries(resources, "ExtGState").OfType<PdfDictionary>().ToList())
        {
            UseState(state, resources);
        }

        foreach (var font in Entries(resources, "Font").OfType<PdfDictionary>().ToList())
        {
            UseFont(font);
            foreach (var procedure in Procedures(font))
            {
                DrawGlyph(font, procedure, resources);
            }
        }
    }

    private void DrawOrPaint(PdfObject drawing, PdfDictionary? resources)
    {
        if (drawing is PdfStream stream)
        {
            Draw(stream, resources, null, RedactionReading.Hidden);
        }
        else if (drawing is PdfDictionary shading)
        {
            Drawn.Add(shading);
            UseState(Get(shading, "ExtGState") as PdfDictionary, resources);
        }
    }

    // A form, a tiling pattern or an image. One without resources of its own uses those of what draws it, and a form
    // starts with the font in force where it is drawn, which matters here for a Type 3 font.
    private void Draw(PdfStream stream, PdfDictionary? resources, PdfDictionary? font, RedactionReading reading)
    {
        Drawn.Add(stream);
        if (Get(stream, "Subtype") is PdfName { Value: "Image" })
        {
            DrawImage(stream);
            return;
        }

        var own = Get(stream, "Resources") as PdfDictionary;
        var inherited = IsType3(font) ? font : null;
        if (_visited.Add((stream, own is null ? resources : null, inherited, reading)))
        {
            _pending.Enqueue(new Work(stream, null, own ?? resources, inherited, reading));
        }
    }

    private void DrawImage(PdfStream image)
    {
        if (!_visited.Add((image, null, null, RedactionReading.None)))
        {
            return;
        }

        Drawn.UnionWith(new[] { Get(image, "SMask"), Get(image, "Mask") }.OfType<PdfStream>());
        foreach (var alternate in ((Get(image, "Alternates") as PdfArray)?.Items ?? []).Select(Resolve).OfType<PdfDictionary>())
        {
            if (Get(alternate, "Image") is { } other)
            {
                Alternates.Add((alternate, other));
            }
        }
    }

    private PdfDictionary? UseState(PdfDictionary? state, PdfDictionary? resources)
    {
        if (state is null)
        {
            return null;
        }

        Drawn.Add(state);
        if (Get(Get(state, "SMask") as PdfDictionary, "G") is PdfStream group)
        {
            Draw(group, resources, null, RedactionReading.Hidden);
        }

        return Get(state, "Font") is PdfArray { Count: > 0 } font && Resolve(font[0]) is PdfDictionary dictionary ? UseFont(dictionary) : null;
    }

    private PdfDictionary UseFont(PdfDictionary font)
    {
        if (Drawn.Add(font))
        {
            Named.UnionWith(Procedures(font));
        }

        return font;
    }

    private bool IsType3(PdfDictionary? font) => Get(font, "Subtype") is PdfName { Value: "Type3" };

    private IEnumerable<PdfStream> Procedures(PdfDictionary font) =>
        IsType3(font) ? ((Get(font, "CharProcs") as PdfDictionary)?.Entries ?? []).Select(e => Resolve(e.Value)).OfType<PdfStream>() : [];

    private void DrawGlyph(PdfDictionary font, PdfStream procedure, PdfDictionary? resources)
    {
        Glyphs.Add(procedure);
        Drawn.Add(procedure);
        var own = Get(font, "Resources") as PdfDictionary ?? resources;
        if (_visited.Add((procedure, own, null, RedactionReading.Hidden)))
        {
            _pending.Enqueue(new Work(procedure, null, own, null, RedactionReading.Hidden));
        }
    }

    /// <summary>Reads one content stream: the font in force, what is drawn and, when asked, the text.</summary>
    private sealed class Reader(RedactionUsage usage, Work work)
    {
        private readonly Stack<PdfDictionary?> _saved = new();
        private readonly StringBuilder _shown = new();
        private readonly StringBuilder _held = new();
        private PdfDictionary? _font = work.Font;

        public void Read(byte[] content)
        {
            foreach (var operation in ContentStreamReader.Read(content))
            {
                Step(operation.Operator, operation.Operands);
            }

            if (_shown.Length > 0)
            {
                (work.Reading.HasFlag(RedactionReading.Page) ? usage.PageText : usage.HiddenText).Add(_shown.ToString());
            }

            if (_held.Length > 0)
            {
                usage.HiddenText.Add(_held.ToString());
            }
        }

        private void Step(string op, IReadOnlyList<PdfObject> operands)
        {
            var last = operands.Count > 0 ? operands[^1] : null;
            if (op is "Tj" or "TJ" or "'" or "\"")
            {
                Show(last);
                Hold(operands.SkipLast(1));
            }
            else if (!FollowFont(op, operands, last))
            {
                Use(op, last);
                Hold(op == "BI" ? [] : operands);
            }
        }

        private bool FollowFont(string op, IReadOnlyList<PdfObject> operands, PdfObject? last)
        {
            switch (op)
            {
                case "q":
                    _saved.Push(_font);
                    return true;
                case "Q":
                    _font = _saved.Count > 0 ? _saved.Pop() : _font;
                    return true;
                case "Tf" when operands.Count >= 2:
                    _font = usage.Resource(work.Resources, "Font", operands[0]) is PdfDictionary font ? usage.UseFont(font) : null;
                    return true;
                case "gs":
                    _font = usage.UseState(usage.Resource(work.Resources, "ExtGState", last) as PdfDictionary, work.Resources) ?? _font;
                    return true;
                default:
                    return false;
            }
        }

        private void Use(string op, PdfObject? last)
        {
            if (op == "Do" && usage.Resource(work.Resources, "XObject", last) is PdfStream drawing)
            {
                usage.Draw(drawing, work.Resources, _font, work.Reading);
            }
            else if (op is "scn" or "SCN" && usage.Resource(work.Resources, "Pattern", last) is { } pattern)
            {
                usage.DrawOrPaint(pattern, work.Resources);
            }
            else if (op is "BDC" or "DP" && usage.Resource(work.Resources, "Properties", last) is { } properties)
            {
                usage.Drawn.Add(properties);
            }
        }

        private void Show(PdfObject? operand)
        {
            var reads = (work.Reading & (RedactionReading.Page | RedactionReading.Hidden)) != 0;
            if (_font is not { } font || !(reads || usage.IsType3(font)))
            {
                return;
            }

            var decoder = usage.Decoder(font);
            foreach (var glyph in (operand is PdfArray array ? array.Items : new[] { operand }.OfType<PdfObject>()).OfType<PdfString>().SelectMany(s => decoder.Decode(s.Bytes)))
            {
                if (reads)
                {
                    _shown.Append(glyph.Text);
                }

                if (GlyphProcedure(usage.Store, decoder, glyph.Code) is { } procedure)
                {
                    usage.DrawGlyph(font, procedure, work.Resources);
                }
            }

            _shown.Append(reads ? "\n" : string.Empty);
        }

        // The strings of the operands, those of inline dictionaries included.
        private void Hold(IEnumerable<PdfObject> operands)
        {
            if (!work.Reading.HasFlag(RedactionReading.Operands))
            {
                return;
            }

            foreach (var operand in operands)
            {
                if (operand is PdfString text)
                {
                    _held.Append(text.ToText()).Append('\n');
                }
                else if (operand is PdfArray or PdfDictionary)
                {
                    Hold(operand is PdfArray array ? array.Items : ((PdfDictionary)operand).Entries.Select(e => e.Value));
                }
            }
        }
    }

    private PdfObjectStore Store => store;

    private PdfFontDecoder Decoder(PdfDictionary font) => decoder(font);
}
