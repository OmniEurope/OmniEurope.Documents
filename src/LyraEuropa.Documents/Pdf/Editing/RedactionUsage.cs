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

    /// <summary>The fonts, or the states of the text, a form is read under: a small file can draw one under thousands.</summary>
    public const int MaxStarts = 64;

    // The forms that show a text and those each form draws; then the same before a font is set: these use the font in
    // force where they are drawn.
    private readonly (HashSet<PdfStream> Forms, Dictionary<PdfStream, HashSet<PdfStream>> Drawn) _showing = (new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance));
    private readonly (HashSet<PdfStream> Forms, Dictionary<PdfStream, HashSet<PdfStream>> Drawn) _borrowing = (new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance));
    private readonly Dictionary<PdfStream, HashSet<PdfDictionary>> _starts = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<(PdfStream, PdfDictionary?, RedactionReading)> _selfContained = [];

    private sealed record Work(PdfStream? Stream, byte[]? Content, PdfDictionary? Resources, PdfDictionary? Font, RedactionReading Reading)
    {
        public (PdfStream, PdfDictionary?, RedactionReading) Place => (Stream!, Resources, Reading);
    }

    private readonly Dictionary<PdfObject, int> _pageOf = new(ReferenceEqualityComparer.Instance);

    /// <summary>The number of the page being followed.</summary>
    public int CurrentPage { get; set; }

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

    /// <summary>The text pages show, one text for each content stream, with the page it was first met on.</summary>
    public List<(int Page, string Text)> PageText { get; } = [];

    /// <summary>The text shown where the text of a page is not read.</summary>
    public List<(int Page, string Text)> HiddenText { get; } = [];

    /// <summary>The pages that use content part of which cannot be decoded.</summary>
    public SortedSet<int> Unreadable { get; } = [];

    /// <summary>The pages where text that was to be read is shown with a font that does not tell its characters.</summary>
    public SortedSet<int> Unread { get; } = [];

    /// <summary>The pages where a text is shown without a font, or with one the resources do not give: nobody can say what it
    /// is, and some viewers draw it with a font of their own.</summary>
    public SortedSet<int> WithoutFont { get; } = [];

    /// <summary>Whether a form shows text with the font in force where it is drawn, itself or through the forms it draws.</summary>
    public bool Borrows(PdfStream form) => Leads(form, _borrowing);

    /// <summary>Whether a form shows text, itself or through the forms it draws.</summary>
    public bool Shows(PdfStream form) => Leads(form, _showing);

    private static bool Leads(PdfStream form, (HashSet<PdfStream> Forms, Dictionary<PdfStream, HashSet<PdfStream>> Drawn) to)
    {
        var (seen, pending) = (new HashSet<PdfStream>(ReferenceEqualityComparer.Instance) { form }, new Stack<PdfStream>([form]));
        while (pending.TryPop(out var next))
        {
            if (to.Forms.Contains(next))
            {
                return true;
            }

            foreach (var drawn in (to.Drawn.GetValueOrDefault(next) ?? []).Where(seen.Add))
            {
                pending.Push(drawn);
            }
        }

        return false;
    }

    /// <summary>The first page that draws an object, 0 when none does.</summary>
    public int PageOf(PdfObject value) => _pageOf.GetValueOrDefault(value);

    private bool Draws(PdfObject value)
    {
        _pageOf.TryAdd(value, CurrentPage);
        return Drawn.Add(value);
    }

    private void DrawsAll(IEnumerable<PdfObject> values)
    {
        foreach (var value in values)
        {
            Draws(value);
        }
    }

    /// <summary>The procedure that draws a code of a Type 3 font.</summary>
    public static PdfStream? GlyphProcedure(PdfObjectStore store, PdfFontDecoder font, uint code) =>
        font.IsType3 && font.GlyphName(code) is { } name ? store.Get(store.Get<PdfDictionary>(font.Dictionary, "CharProcs"), name) as PdfStream : null;

    /// <summary>Follows the content of a page; when part of it could not be read, all that its resources name counts as drawn.</summary>
    public void Page(byte[] content, bool complete, PdfDictionary? resources, RedactionReading reading)
    {
        if (!complete)
        {
            Unreadable.Add(CurrentPage);
        }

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

        DrawsAll(AttachedFile(annotation));
        Drain();
    }

    /// <summary>Follows one drawing and the text it shows.</summary>
    public void Drawing(PdfStream drawing, PdfDictionary? resources)
    {
        Draw(drawing, resources, null, RedactionReading.Hidden);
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
            // The same form under another font: it was read already, and sets its own.
            if (work.Stream is not null && _selfContained.Contains(work.Place))
            {
                continue;
            }

            List(work.Resources);
            var whole = true;
            if ((work.Content ?? store.ReadBytes(work.Stream!, out whole)) is { } content)
            {
                var reader = new Reader(this, work);
                reader.Read(content);
                if (work.Stream is not null && !reader.Borrows)
                {
                    _selfContained.Add(work.Place);
                }
            }
            else
            {
                whole = false;
            }

            if (!whole)
            {
                Unreadable.Add(CurrentPage);
                DrawAll(work.Resources);
            }
        }
    }

    // Fonts that are not Type 3 draw nothing but their letters.
    private bool NamesOnlyFonts(PdfDictionary? resources) =>
        !Entries(resources, "XObject").Concat(Entries(resources, "Pattern")).Concat(Entries(resources, "ExtGState")).Concat(Entries(resources, "Properties")).Any()
        && !Entries(resources, "Font").OfType<PdfDictionary>().Any(IsType3);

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
            Draws(shading);
            UseState(Get(shading, "ExtGState") as PdfDictionary, resources);
        }
    }

    // A form, a tiling pattern or an image. One without resources of its own uses those of what draws it, and a form
    // starts with the font in force where it is drawn.
    private void Draw(PdfStream stream, PdfDictionary? resources, PdfDictionary? font, RedactionReading reading)
    {
        Draws(stream);
        if (Get(stream, "Subtype") is PdfName { Value: "Image" })
        {
            DrawImage(stream);
            return;
        }

        if (font is not null && !IsType3(font) && !Starts(stream, font))
        {
            // What it shows is then said to be unreadable.
            font = null;
        }

        var own = Get(stream, "Resources") as PdfDictionary;
        if (_visited.Add((stream, own is null ? resources : null, font, reading)))
        {
            _pending.Enqueue(new Work(stream, null, own ?? resources, font, reading));
        }
    }

    private bool Starts(PdfStream form, PdfDictionary font)
    {
        var fonts = _starts.TryGetValue(form, out var known) ? known : _starts[form] = new(ReferenceEqualityComparer.Instance);
        return fonts.Contains(font) || (fonts.Count < MaxStarts && fonts.Add(font));
    }

    private void DrawImage(PdfStream image)
    {
        if (!_visited.Add((image, null, null, RedactionReading.None)))
        {
            return;
        }

        DrawsAll(new[] { Get(image, "SMask"), Get(image, "Mask") }.OfType<PdfStream>());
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

        Draws(state);
        if (Get(Get(state, "SMask") as PdfDictionary, "G") is PdfStream group)
        {
            Draw(group, resources, null, RedactionReading.Hidden);
        }

        return Get(state, "Font") is PdfArray { Count: > 0 } font && Resolve(font[0]) is PdfDictionary dictionary ? UseFont(dictionary) : null;
    }

    private PdfDictionary UseFont(PdfDictionary font)
    {
        if (Draws(font))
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
        Draws(procedure);
        var own = Get(font, "Resources") as PdfDictionary ?? resources;
        if (_visited.Add((procedure, own, null, RedactionReading.Hidden)))
        {
            _pending.Enqueue(new Work(procedure, null, own, null, RedactionReading.Hidden));
        }
    }

    /// <summary>Reads one content stream: the font in force, what is drawn and, when asked, the text.</summary>
    private sealed class Reader(RedactionUsage usage, Work work)
    {
        private readonly Stack<(PdfDictionary? Font, bool IsOwn)> _saved = new();
        private readonly StringBuilder _shown = new();
        private PdfDictionary? _font = work.Font;

        // Whether the content set the font in force itself.
        private bool _isOwn;

        /// <summary>Whether what was read depends on the font the content starts with.</summary>
        public bool Borrows { get; private set; }

        public void Read(byte[] content)
        {
            foreach (var operation in ContentStreamReader.Read(content))
            {
                Step(operation.Operator, operation.Operands);
            }

            if (_shown.Length > 0)
            {
                (work.Reading.HasFlag(RedactionReading.Page) ? usage.PageText : usage.HiddenText).Add((usage.CurrentPage, _shown.ToString()));
            }
        }

        private void Step(string op, IReadOnlyList<PdfObject> operands)
        {
            var last = operands.Count > 0 ? operands[^1] : null;
            if (op is "Tj" or "TJ" or "'" or "\"")
            {
                Show(last);
            }
            else if (!FollowFont(op, operands, last))
            {
                Use(op, last);
            }
        }

        private bool FollowFont(string op, IReadOnlyList<PdfObject> operands, PdfObject? last)
        {
            switch (op)
            {
                case "q":
                    _saved.Push((_font, _isOwn));
                    return true;
                case "Q":
                    (_font, _isOwn) = _saved.Count > 0 ? _saved.Pop() : (_font, _isOwn);
                    return true;
                case "Tf" when operands.Count >= 2:
                    _font = usage.Resource(work.Resources, "Font", operands[0]) is PdfDictionary font ? usage.UseFont(font) : null;
                    _isOwn = true;
                    return true;
                case "gs":
                    var set = usage.UseState(usage.Resource(work.Resources, "ExtGState", last) as PdfDictionary, work.Resources);
                    (_font, _isOwn) = (set ?? _font, _isOwn || set is not null);
                    return true;
                default:
                    return false;
            }
        }

        private void Use(string op, PdfObject? last)
        {
            if (op == "Do" && usage.Resource(work.Resources, "XObject", last) is PdfStream drawing)
            {
                if (work.Stream is { } form && usage.Get(drawing, "Subtype") is not PdfName { Value: "Image" })
                {
                    Link(usage._showing.Drawn, form, drawing);
                    if (!_isOwn)
                    {
                        Borrows = true;
                        Link(usage._borrowing.Drawn, form, drawing);
                    }
                }

                usage.Draw(drawing, work.Resources, _font, work.Reading);
            }
            else if (op is "scn" or "SCN" && usage.Resource(work.Resources, "Pattern", last) is { } pattern)
            {
                usage.DrawOrPaint(pattern, work.Resources);
            }
            else if (op is "BDC" or "DP" && usage.Resource(work.Resources, "Properties", last) is { } properties)
            {
                usage.Draws(properties);
            }
        }

        private static void Link(Dictionary<PdfStream, HashSet<PdfStream>> links, PdfStream form, PdfStream drawing) =>
            (links.TryGetValue(form, out var drawn) ? drawn : links[form] = new(ReferenceEqualityComparer.Instance)).Add(drawing);

        private void Show(PdfObject? operand)
        {
            var reads = (work.Reading & (RedactionReading.Page | RedactionReading.Hidden)) != 0;
            var strings = (operand is PdfArray array ? array.Items : new[] { operand }.OfType<PdfObject>()).OfType<PdfString>();
            if (work.Stream is { } form)
            {
                usage._showing.Forms.Add(form);
                if (!_isOwn)
                {
                    Borrows = true;
                    usage._borrowing.Forms.Add(form);
                }
            }

            if (_font is not { } font)
            {
                if (strings.Any(s => s.Bytes.Length > 0))
                {
                    usage.WithoutFont.Add(usage.CurrentPage);
                }

                return;
            }

            if (!(reads || usage.IsType3(font)))
            {
                return;
            }

            var decoder = usage.Decoder(font);
            foreach (var glyph in strings.SelectMany(s => decoder.Decode(s.Bytes)))
            {
                if (reads)
                {
                    _shown.Append(glyph.Text);
                    if (decoder.IsUnread(glyph.Code))
                    {
                        usage.Unread.Add(usage.CurrentPage);
                    }
                }

                if (GlyphProcedure(usage.Store, decoder, glyph.Code) is { } procedure)
                {
                    usage.DrawGlyph(font, procedure, work.Resources);
                }
            }

            _shown.Append(reads ? "\n" : string.Empty);
        }
    }

    private PdfObjectStore Store => store;

    private PdfFontDecoder Decoder(PdfDictionary font) => decoder(font);
}
