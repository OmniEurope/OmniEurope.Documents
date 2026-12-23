// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;
using LyraEuropa.Documents.Pdf.Writing;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// Copies the resources of some pages with only the entries their content uses. A resource dictionary is written empty,
/// then receives what each content copied names: the pages, the forms, patterns, soft masks and Type 3 glyphs they draw
/// and the appearances of their notes. A dictionary several of them share stays one dictionary, with what they use together.
/// Content that cannot be read to its end may use anything: its resources are then copied whole.
/// </summary>
internal sealed class UsedResources(PdfObjectStore store, PdfObjectTable target, Func<PdfObject, PdfObject> copy)
{
    /// <summary>How many names contents without resources of their own may look up in those of what draws them: a small
    /// file can draw thousands of them from thousands of pages.</summary>
    internal const int MaxBorrowed = 2_000_000;

    private static readonly string[] Categories = ["XObject", "Font", "ExtGState", "Pattern", "Shading", "ColorSpace", "Properties"];

    // Used without being named, in the place of the device colour spaces.
    private static readonly string[] DefaultSpaces = ["DefaultGray", "DefaultRGB", "DefaultCMYK"];

    private readonly Dictionary<PdfDictionary, PdfReference> _resources = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfDictionary, CategoryCopy> _categories = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfDictionary, Type3Copy> _drawnFonts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfObject, ContentUse> _uses = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<(PdfObject Content, PdfDictionary Resources)> _read = [];
    private readonly HashSet<(PdfDictionary Resources, string Category, string Name)> _used = [];
    private readonly Queue<(PdfStream? Content, string Category, string Name, PdfDictionary Resources)> _pending = new();
    private readonly HashSet<byte> _borrowedCodes = [];
    private int _borrowed;

    /// <summary>The copy of a resource dictionary, to be completed by what is read next.</summary>
    public PdfReference Copy(PdfDictionary resources)
    {
        if (_resources.TryGetValue(resources, out var known))
        {
            return known;
        }

        var written = new PdfDictionary();
        var reference = _resources[resources] = target.Add(written);
        foreach (var category in Categories.Where(c => store.Get(resources, c) is PdfDictionary))
        {
            written.Set(category, Category(store.Get<PdfDictionary>(resources, category)!).Reference);
        }

        if (resources["ProcSet"] is { } procedures)
        {
            written.Set("ProcSet", copy(procedures));
        }

        foreach (var name in DefaultSpaces)
        {
            Use(resources, "ColorSpace", name);
        }

        return reference;
    }

    /// <summary>The copy of the drawings of a Type 3 font, to be completed with those shown.</summary>
    public PdfReference Drawings(PdfDictionary font) => Font(font).Copy;

    /// <summary>Whether a dictionary is a Type 3 font.</summary>
    public bool IsType3(PdfDictionary font) => store.Get(font, "Subtype") is PdfName { Value: "Type3" } && store.Get(font, "CharProcs") is PdfDictionary;

    /// <summary>Notes what a page uses.</summary>
    public void Page(PdfPage page)
    {
        if (page.Resources is not { } resources)
        {
            return;
        }

        // Pages may share their content.
        var contents = store.Get(page.Dictionary, "Contents");
        if (contents is null || !_uses.TryGetValue(contents, out var use))
        {
            var (content, _, unreadable, whole) = page.ReadContents();
            use = whole && unreadable == 0 ? ContentUse.Of(content) : ContentUse.Everything;
            _uses[contents ?? page.Dictionary] = use;
        }

        else
        {
            Count(use.Names.Count);
        }

        Apply(use, resources);
        Space(resources, store.Get(store.Get<PdfDictionary>(page.Dictionary, "Group"), "CS"));
    }

    private void Count(int borrowed)
    {
        _borrowed += borrowed;
        if (_borrowed > MaxBorrowed)
        {
            throw new InvalidDataException("The contents of the pages share their resources too many times to be followed.");
        }
    }

    /// <summary>Notes that a content is drawn: it uses its own resources, or else <paramref name="inherited"/>.</summary>
    public void Draw(PdfStream content, PdfDictionary? inherited)
    {
        var own = store.Get<PdfDictionary>(content, "Resources");
        if ((own ?? inherited) is { } resources && _read.Add((content, resources)))
        {
            Count(own is null ? 1 : 0);
            _pending.Enqueue((content, string.Empty, string.Empty, resources));
        }
    }

    /// <summary>Follows one content or one name still to be read; false when none is left.</summary>
    public bool Step()
    {
        if (!_pending.TryDequeue(out var next))
        {
            return false;
        }

        if (next.Content is not { } content)
        {
            Take(next.Resources, next.Category, next.Name);
            return true;
        }

        if (!_uses.TryGetValue(content, out var use))
        {
            use = _uses[content] = store.ReadBytes(content, out var whole) is { } data && whole ? ContentUse.Of(data) : ContentUse.Everything;
        }

        Count(store.Get(content, "Resources") is PdfDictionary ? 0 : use.Names.Count);
        Apply(use, next.Resources);
        Space(next.Resources, store.Get(store.Get<PdfDictionary>(content, "Group"), "CS"));
        return true;
    }

    private void Apply(ContentUse use, PdfDictionary resources)
    {
        var all = use.ReadsAll ? AllOf(resources).ToList() : [];
        Count(all.Count);
        foreach (var (category, name) in use.ReadsAll ? all : use.Names)
        {
            Use(resources, category, name);
        }

        foreach (var space in use.Spaces)
        {
            Space(resources, space);
        }

        foreach (var (category, name, codes) in use.ReadsAll ? all.Select(n => (n.Category, n.Name, ContentUse.AllCodes)) : use.Shown)
        {
            if (FontNamed(resources, category, name) is { } font)
            {
                Shows(font, codes, resources);
            }
        }

        // Shown with the font of whatever draws this content: any of those met.
        var borrowed = (use.ReadsAll ? ContentUse.AllCodes : use.Borrowed).Where(_borrowedCodes.Add).ToList();
        foreach (var font in borrowed.Count > 0 ? _drawnFonts.Values.ToList() : [])
        {
            Add(font, borrowed);
        }
    }

    private IEnumerable<(string Category, string Name)> AllOf(PdfDictionary resources) =>
        Categories.SelectMany(c => (store.Get<PdfDictionary>(resources, c)?.Entries ?? []).Select(e => (c, e.Key)));

    private void Use(PdfDictionary resources, string category, string name)
    {
        if (_used.Add((resources, category, name)))
        {
            _pending.Enqueue((null, category, name, resources));
        }
    }

    // Copies the entry a name leads to, and follows what it draws with the same resources.
    private void Take(PdfDictionary resources, string category, string name)
    {
        if (store.Get<PdfDictionary>(resources, category) is not { } entries || Category(entries) is not { } known
            || !known.Entries.TryGetValue(name, out var value) || store.Resolve(value) is not { } used)
        {
            return;
        }

        if (known.Names.Add(name))
        {
            known.Written.Set(name, copy(value));
        }

        switch (category)
        {
            case "ColorSpace":
                Space(resources, used);
                break;
            case "ExtGState":
                State(used as PdfDictionary, resources);
                break;
            case "Font" when used is PdfDictionary font && IsType3(font):
                Shows(font, [], resources);
                break;
            case "XObject" or "Pattern" or "Shading" when used is PdfDictionary drawing:
                Drawing(drawing, resources);
                break;
        }
    }

    private void Drawing(PdfDictionary drawing, PdfDictionary resources)
    {
        Space(resources, store.Get(drawing, "ColorSpace"));
        Space(resources, store.Get(store.Get<PdfDictionary>(drawing, "Shading"), "ColorSpace"));
        State(store.Get<PdfDictionary>(drawing, "ExtGState"), resources);
        if (IsContent(drawing))
        {
            Draw((PdfStream)drawing, resources);
        }
    }

    /// <summary>Whether an object is a content of its own: a form or a tiling pattern.</summary>
    public bool IsContent(PdfDictionary value) => value is PdfStream && !IsModel(value)
        && (store.Get(value, "Subtype") is PdfName { Value: "Form" } || store.Get(value, "PatternType") is PdfNumber || value.ContainsKey("Resources"));

    /// <summary>Whether an object is a 3D model: its resources are files its script opens by name, not those of a content.</summary>
    public bool IsModel(PdfDictionary value) => store.Get(value, "Type") is PdfName { Value: "3D" } || store.Get(value, "Subtype") is PdfName { Value: "U3D" or "PRC" };

    private void State(PdfDictionary? state, PdfDictionary resources)
    {
        if (store.Get(store.Get<PdfDictionary>(state, "SMask"), "G") is PdfStream group)
        {
            Draw(group, resources);
        }

        if (FontOf(state) is { } font)
        {
            Shows(font, [], resources);
        }
    }

    // A colour space may be another name, or rest on one.
    private void Space(PdfDictionary resources, PdfObject? space)
    {
        foreach (var name in (space is PdfArray array ? array.Items.Select(store.Resolve) : [space]).OfType<PdfName>())
        {
            Use(resources, "ColorSpace", name.Value);
        }
    }

    private CategoryCopy Category(PdfDictionary entries)
    {
        if (!_categories.TryGetValue(entries, out var known))
        {
            var written = new PdfDictionary();
            known = _categories[entries] = new CategoryCopy(entries, written, target.Add(written));
        }

        return known;
    }

    private PdfDictionary? FontNamed(PdfDictionary resources, string category, string name) =>
        store.Get(store.Get<PdfDictionary>(resources, category), name) is not PdfDictionary named ? null
        : category == "ExtGState" ? FontOf(named)
        : category == "Font" && IsType3(named) ? named
        : null;

    private PdfDictionary? FontOf(PdfDictionary? state) =>
        store.Get(state, "Font") is PdfArray { Count: > 0 } set && store.Resolve(set[0]) is PdfDictionary font && IsType3(font) ? font : null;

    private Type3Copy Font(PdfDictionary font)
    {
        if (!_drawnFonts.TryGetValue(font, out var known))
        {
            known = _drawnFonts[font] = new Type3Copy(store, font, target.Add(new PdfDictionary()));
            Add(known, _borrowedCodes);
        }

        return known;
    }

    // The drawings of the codes shown, drawn with the resources of the font or else those in force.
    private void Shows(PdfDictionary dictionary, IEnumerable<byte> codes, PdfDictionary resources)
    {
        var font = Font(dictionary);
        var used = store.Get<PdfDictionary>(dictionary, "Resources") ?? resources;
        if (font.Resources.Add(used))
        {
            foreach (var procedure in font.Procedures)
            {
                Draw(procedure, used);
            }
        }

        Add(font, codes);
    }

    private void Add(Type3Copy font, IEnumerable<byte> codes)
    {
        var written = (PdfDictionary)target.Get(font.Copy)!;
        foreach (var (name, value) in font.NewDrawings(codes))
        {
            written.Set(name, copy(value));
            if (store.Resolve(value) is PdfStream procedure)
            {
                font.Procedures.Add(procedure);
                foreach (var resources in font.Resources)
                {
                    Draw(procedure, resources);
                }
            }
        }
    }

    /// <summary>A category of resources being copied: its entries by name, and those written so far.</summary>
    private sealed class CategoryCopy(PdfDictionary source, PdfDictionary written, PdfReference reference)
    {
        public PdfReference Reference => reference;

        public PdfDictionary Written => written;

        public HashSet<string> Names { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, PdfObject> Entries { get; } = source.Entries.DistinctBy(e => e.Key).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
    }

    /// <summary>A Type 3 font being copied: the drawings written so far and the resources they are drawn with.</summary>
    private sealed class Type3Copy(PdfObjectStore store, PdfDictionary font, PdfReference copy)
    {
        private readonly HashSet<byte> _codes = [];
        private readonly HashSet<string> _names = new(StringComparer.Ordinal);
        private readonly Lazy<PdfFontDecoder> _decoder = new(() => new PdfFontDecoder(store, font));
        private readonly Lazy<ILookup<string, string>> _byText = new(() => (store.Get<PdfDictionary>(font, "CharProcs")?.Entries ?? [])
            .Where(e => GlyphNames.ToUnicode(e.Key) is not null).ToLookup(e => GlyphNames.ToUnicode(e.Key)!, e => e.Key, StringComparer.Ordinal));

        public PdfReference Copy => copy;

        public HashSet<PdfDictionary> Resources { get; } = new(ReferenceEqualityComparer.Instance);

        public List<PdfStream> Procedures { get; } = [];

        public IEnumerable<(string Name, PdfObject Value)> NewDrawings(IEnumerable<byte> codes)
        {
            var drawings = store.Get<PdfDictionary>(font, "CharProcs");
            foreach (var name in codes.Where(_codes.Add).SelectMany(NamesOf).Where(_names.Add))
            {
                if (drawings?[name] is { } value)
                {
                    yield return (name, value);
                }
            }
        }

        // A code its font does not name stands, for some viewers, for the letter of a usual encoding.
        private IEnumerable<string> NamesOf(byte code) => _decoder.Value.GlyphName(code) is { } name
            ? [name]
            : new[] { StandardEncodings.Standard[code], StandardEncodings.WinAnsi[code], StandardEncodings.MacRoman[code] }.OfType<string>().SelectMany(text => _byText.Value[text]);
    }
}
