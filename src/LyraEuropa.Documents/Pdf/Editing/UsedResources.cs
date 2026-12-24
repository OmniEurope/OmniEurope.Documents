// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Writing;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// Copies the resources of some pages with only the entries their content uses. A resource dictionary is written empty,
/// then receives what each content copied names: the pages, the forms, patterns, soft masks and Type 3 glyphs they draw
/// and the appearances of their notes. A dictionary several of them share stays one dictionary, with what they use together.
/// A name the resources of a content lack counts as used in those of everything that draws it, up to the page: viewers look
/// it up there, some in the nearest, some in those of the page. Content that cannot be read with certainty may use anything:
/// its resources, and what they lack of those of its callers, are then copied whole.
/// </summary>
/// <remarks>
/// All it reads is counted (<see cref="CountedObjects"/>), so that a small file cannot ask for hours. Besides that, a name of a
/// content is counted each time the content is met with resources it was not met with, or in another file, and each time it is
/// looked up in the resources of one more caller: this second kind, and the names of a content met again in the same file, are
/// also limited for each file (<see cref="CopyBudget.MaxPerFile"/>), as what they lead to is kept until it is written.
/// </remarks>
internal sealed class UsedResources(CountedObjects objects, ContentUses uses, PdfObjectTable target, Func<PdfObject, PdfObject> copy)
{
    private static readonly string[] Categories = ["XObject", "Font", "ExtGState", "Pattern", "Shading", "ColorSpace", "Properties"];

    // Used without being named as a resource: in the place of the device colour spaces, or by the name of one.
    private static readonly string[] UnnamedSpaces = ["DefaultGray", "DefaultRGB", "DefaultCMYK", "DeviceGray", "DeviceRGB", "DeviceCMYK", "Pattern"];

    // The colour spaces every viewer knows: a content that names one lacks nothing.
    private static readonly HashSet<string> KnownSpaces = new(StringComparer.Ordinal) { "DeviceGray", "DeviceRGB", "DeviceCMYK", "Pattern", "G", "RGB", "CMYK" };

    private readonly Dictionary<PdfDictionary, PdfReference> _resources = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfDictionary, CategoryCopy> _categories = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfDictionary, Type3Copy> _drawnFonts = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ContentUse> _applied = [];
    private readonly Dictionary<PdfDictionary, ResourceScope> _scopes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfStream, ResourceScope> _contents = new(ReferenceEqualityComparer.Instance);
    private readonly Queue<Action> _pending = new();
    private CodeSet _borrowedCodes;
    private long _borrowed;

    /// <summary>The copy of a resource dictionary, to be completed by what is read next.</summary>
    public PdfReference Copy(PdfDictionary resources)
    {
        if (_resources.TryGetValue(resources, out var known))
        {
            return known;
        }

        var written = new PdfDictionary();
        uses.Budget.HoldDictionary(Categories.Length + 1);
        var reference = _resources[resources] = target.Add(written);
        foreach (var category in Categories)
        {
            written.Set(category, Category(resources, category)?.Reference);
        }

        if (resources["ProcSet"] is { } procedures)
        {
            written.Set("ProcSet", copy(procedures));
        }

        foreach (var name in UnnamedSpaces.Where(name => Has(resources, "ColorSpace", name)))
        {
            _pending.Enqueue(() => Take(ScopeOf(resources), resources, "ColorSpace", name));
        }

        return reference;
    }

    /// <summary>The copy of the resources a field writes its value with, to be completed with what
    /// <paramref name="appearances"/>, the default appearances of the fields, name.</summary>
    public PdfReference Copy(PdfDictionary resources, ContentUse appearances)
    {
        Apply(ScopeOf(resources), appearances);
        return Copy(resources);
    }

    /// <summary>The copy of the drawings of a Type 3 font, to be completed with those shown.</summary>
    public PdfReference Drawings(PdfDictionary font) => Font(font).Copy;

    /// <summary>Whether a dictionary is a Type 3 font.</summary>
    public bool IsType3(PdfDictionary font) => objects.Get(font, "Subtype") is PdfName { Value: "Type3" } && objects.Get(font, "CharProcs") is PdfDictionary;

    /// <summary>Notes what a page uses.</summary>
    public void Page(PdfPage page)
    {
        if (page.Resources is not { } resources)
        {
            return;
        }

        var scope = ScopeOf(resources);
        Apply(scope, uses.Of(page));
        Space(scope, objects.Get(objects.Get<PdfDictionary>(page.Dictionary, "Group"), "CS"));
    }

    /// <summary>Notes that a content is copied, drawn with <paramref name="outer"/> besides its own resources.</summary>
    public void Draw(PdfStream content, params IEnumerable<PdfDictionary> outer)
    {
        var scope = ContentOf(content);
        foreach (var resources in outer)
        {
            Link(ScopeOf(resources), scope);
        }
    }

    /// <summary>Follows one content or one name still to be read; false when none is left.</summary>
    public bool Step()
    {
        if (!_pending.TryDequeue(out var next))
        {
            return false;
        }

        next();
        return true;
    }

    // Counts names looked up again: those of a content drawn once more with other resources, those looked up in the resources
    // of whatever draws it, and all there is to name when it cannot be read.
    private void Count(int borrowed)
    {
        _borrowed += borrowed;
        if (_borrowed > CopyBudget.MaxPerFile)
        {
            throw uses.Budget.Exceeded();
        }

        uses.Budget.Count(borrowed);
    }

    // The scope of a page is that of its resources: nothing draws it.
    private ResourceScope ScopeOf(PdfDictionary resources) =>
        _scopes.TryGetValue(resources, out var known) ? known : _scopes[resources] = new ResourceScope(resources) { IsOutermost = true };

    private ResourceScope ContentOf(PdfStream content)
    {
        if (_contents.TryGetValue(content, out var known))
        {
            return known;
        }

        var scope = _contents[content] = new ResourceScope(objects.Get<PdfDictionary>(content, "Resources"));
        _pending.Enqueue(() => Read(scope, content));
        return scope;
    }

    private void Read(ResourceScope scope, PdfStream content)
    {
        Apply(scope, uses.Of(content));
        Space(scope, objects.Get(objects.Get<PdfDictionary>(content, "Group"), "CS"));
    }

    // Contents without resources of their own, drawn from one place, all look up what they name in the same ones: they share
    // one scope, so that the glyphs of a font are not each looked up in the resources of thousands of pages.
    private void Follow(ResourceScope scope, PdfStream content)
    {
        if (objects.Get<PdfDictionary>(content, "Resources") is { Entries.Count: > 0 })
        {
            Link(scope, ContentOf(content));
            return;
        }

        var shared = SharedBy(scope);
        if (shared.Contents.Add(content))
        {
            _pending.Enqueue(() => Read(shared, content));
        }
    }

    // The scope itself when what it names is looked up in the same resources. Otherwise it has some, where its own names stop,
    // while those of a content without any go on to the resources of its callers.
    private ResourceScope SharedBy(ResourceScope scope)
    {
        if (scope.IsOutermost || scope.Own is null)
        {
            return scope;
        }

        if (scope.Lent is not { } shared)
        {
            shared = scope.Lent = new ResourceScope(null);
            shared.Outer.Add(scope.Own);
            Link(scope, shared);
        }

        return shared;
    }

    private void Link(ResourceScope caller, ResourceScope drawn)
    {
        if (!drawn.Callers.Add(caller))
        {
            return;
        }

        if (drawn.IsOpen)
        {
            caller.OpenDrawn.Add(drawn);
            Open(caller);
            Pass(caller, drawn);
        }
    }

    // From now on the scope sees the resources of its callers, which must then see those of theirs.
    private void Open(ResourceScope scope)
    {
        if (scope.IsOpen)
        {
            return;
        }

        scope.IsOpen = true;
        _pending.Enqueue(() =>
        {
            foreach (var caller in scope.Callers.ToList())
            {
                caller.OpenDrawn.Add(scope);
                Open(caller);
                Pass(caller, scope);
            }
        });
    }

    private void Pass(ResourceScope caller, ResourceScope drawn)
    {
        foreach (var resources in caller.Own is { } own ? caller.Outer.Append(own).ToList() : caller.Outer.ToList())
        {
            See(drawn, resources);
        }
    }

    private void See(ResourceScope scope, PdfDictionary resources)
    {
        Count(1);
        if (resources == scope.Own || !scope.Outer.Add(resources))
        {
            return;
        }

        Count(scope.Missing.Count);
        _pending.Enqueue(() =>
        {
            foreach (var (category, name) in scope.Missing.ToList())
            {
                Take(scope, resources, category, name);
            }

            if (scope.ReadsAll)
            {
                TakeAll(scope, resources);
            }

            foreach (var drawn in scope.OpenDrawn.ToList())
            {
                See(drawn, resources);
            }
        });
    }

    private void Apply(ResourceScope scope, ContentUse use)
    {
        if (!scope.Uses.Add(use))
        {
            return;
        }

        // Drawn again with other resources in the same file, or used for the first time in this one.
        if (!_applied.Add(use))
        {
            Count(use.Names.Count);
        }
        else
        {
            uses.Budget.Count(1 + use.Names.Count);
        }

        if (use.ReadsAll)
        {
            ReadAll(scope);
        }

        foreach (var (category, name) in use.Names)
        {
            Use(scope, category, name);
        }

        foreach (var (category, name, codes) in use.Shown)
        {
            Use(scope, category, name, codes);
        }

        // Shown with the font of whatever draws this content: any of those met. Each code is new once only.
        var borrowed = (use.ReadsAll ? CodeSet.All : use.Borrowed).Except(_borrowedCodes);
        _borrowedCodes |= borrowed;
        uses.Budget.Count(borrowed.IsEmpty ? 0 : _drawnFonts.Count);
        foreach (var font in borrowed.IsEmpty ? [] : _drawnFonts.Values.ToList())
        {
            Add(font, borrowed);
        }
    }

    private void ReadAll(ResourceScope scope)
    {
        scope.ReadsAll = true;
        Open(scope);
        _pending.Enqueue(() =>
        {
            foreach (var resources in scope.Own is { } own ? scope.Outer.Append(own).ToList() : scope.Outer.ToList())
            {
                TakeAll(scope, resources);
            }
        });
    }

    private void TakeAll(ResourceScope scope, PdfDictionary resources)
    {
        foreach (var category in Categories)
        {
            foreach (var (name, _) in objects.Entries(Category(resources, category)?.Source))
            {
                Count(1);
                if (resources == scope.Own || !Has(scope.Own, category, name))
                {
                    Take(scope, resources, category, name);
                }
            }
        }
    }

    // A name used: in its own resources, or else in those of every caller, known now or met later.
    private void Use(ResourceScope scope, string category, string name, CodeSet codes = default)
    {
        var isOwn = Has(scope.Own, category, name);
        if (!isOwn && category == "ColorSpace" && KnownSpaces.Contains(name))
        {
            return;
        }

        var isKnown = scope.Names.TryGetValue((category, name), out var known);
        var shown = known | codes;
        if (isKnown && shown == known)
        {
            return;
        }

        scope.Names[(category, name)] = shown;

        if (isOwn)
        {
            _pending.Enqueue(() => Take(scope, scope.Own!, category, name));
            return;
        }

        if (!isKnown)
        {
            scope.Missing.Add((category, name));
            Open(scope);
        }

        // The first of them is paid with the names of the content.
        Count(Math.Max(0, scope.Outer.Count - 1));
        foreach (var resources in scope.Outer)
        {
            _pending.Enqueue(() => Take(scope, resources, category, name));
        }
    }

    // Copies the entry a name leads to, and follows what it draws from there.
    private void Take(ResourceScope scope, PdfDictionary resources, string category, string name)
    {
        if (Category(resources, category) is not { } known || known.Source[name] is not { } value || objects.Resolve(value) is not { } used)
        {
            return;
        }

        if (known.Names.Add(name))
        {
            uses.Budget.Write(name.Length);
            uses.Budget.Hold(CopyBudget.HeldPerEntry);
            known.Written.Set(name, copy(value));
        }

        var codes = scope.ReadsAll ? CodeSet.All : scope.Names.GetValueOrDefault((category, name));
        switch (category)
        {
            case "ColorSpace":
                Space(scope, used, resources);
                break;
            case "ExtGState":
                State(scope, used as PdfDictionary, codes);
                break;
            case "Font" when used is PdfDictionary font && IsType3(font):
                Shows(scope, font, codes);
                break;
            case "XObject" or "Pattern" or "Shading" when used is PdfDictionary drawing:
                Drawing(scope, drawing, resources);
                break;
        }
    }

    private void Drawing(ResourceScope scope, PdfDictionary drawing, PdfDictionary resources)
    {
        Space(scope, objects.Get(drawing, "ColorSpace"), resources);
        Space(scope, objects.Get(objects.Get<PdfDictionary>(drawing, "Shading"), "ColorSpace"), resources);
        State(scope, objects.Get<PdfDictionary>(drawing, "ExtGState"), default);
        if (IsContent(drawing))
        {
            Follow(scope, (PdfStream)drawing);
        }
    }

    /// <summary>Whether an object is a content of its own: a form or a tiling pattern.</summary>
    public bool IsContent(PdfDictionary value) => value is PdfStream && !IsModel(value)
        && (objects.Get(value, "Subtype") is PdfName { Value: "Form" } || objects.Get(value, "PatternType") is PdfNumber || value.ContainsKey("Resources"));

    /// <summary>Whether an object is a 3D model: its resources are files its script opens by name, not those of a content.</summary>
    public bool IsModel(PdfDictionary value) => objects.Get(value, "Type") is PdfName { Value: "3D" } || objects.Get(value, "Subtype") is PdfName { Value: "U3D" or "PRC" };

    private void State(ResourceScope scope, PdfDictionary? state, CodeSet codes)
    {
        if (objects.Get(objects.Get<PdfDictionary>(state, "SMask"), "G") is PdfStream group)
        {
            Follow(scope, group);
        }

        if (objects.Get(state, "Font") is PdfArray { Count: > 0 } set && objects.Resolve(set[0]) is PdfDictionary font && IsType3(font))
        {
            Shows(scope, font, codes);
        }
    }

    // A colour space may be another name, or rest on one: looked up from the content, or where the colour space was found.
    private void Space(ResourceScope scope, PdfObject? space, PdfDictionary? found = null)
    {
        if (ContentUse.SpaceNamed(space, objects) is not { } name)
        {
            return;
        }

        if (!KnownSpaces.Contains(name))
        {
            Count(1);
        }

        Use(scope, "ColorSpace", name);
        if (found is not null && found != scope.Own)
        {
            Use(ScopeOf(found), "ColorSpace", name);
        }
    }

    private bool Has(PdfDictionary? resources, string category, string name) => resources is not null && Category(resources, category) is { } known
        && objects.Get(known.Source, name) is not (null or PdfNull);

    private CategoryCopy? Category(PdfDictionary resources, string category)
    {
        if (objects.Get<PdfDictionary>(resources, category) is not { } entries)
        {
            return null;
        }

        if (!_categories.TryGetValue(entries, out var known))
        {
            var written = new PdfDictionary();
            uses.Budget.HoldDictionary(0);
            known = _categories[entries] = new CategoryCopy(entries, written, target.Add(written));
        }

        return known;
    }

    private Type3Copy Font(PdfDictionary font)
    {
        if (!_drawnFonts.TryGetValue(font, out var known))
        {
            uses.Budget.HoldDictionary(0);
            known = _drawnFonts[font] = new Type3Copy(uses.Type3(font), target.Add(new PdfDictionary()), new ResourceScope(objects.Get<PdfDictionary>(font, "Resources")));
            Add(known, _borrowedCodes);
        }

        return known;
    }

    // The drawings of the codes shown, drawn with the resources of the font, then with those in force.
    private void Shows(ResourceScope scope, PdfDictionary dictionary, CodeSet codes)
    {
        var font = Font(dictionary);
        Link(scope, font.Scope);
        Add(font, codes);
    }

    private void Add(Type3Copy font, CodeSet codes)
    {
        var written = (PdfDictionary)target.Get(font.Copy)!;
        foreach (var (name, value) in font.NewDrawings(codes))
        {
            uses.Budget.Write(name.Length);
            uses.Budget.Hold(CopyBudget.HeldPerEntry);
            written.Set(name, copy(value));
            if (objects.Resolve(value) is PdfStream procedure)
            {
                Follow(font.Scope, procedure);
            }
        }
    }

    /// <summary>A category of resources being copied: its entries, and those written so far.</summary>
    private sealed class CategoryCopy(PdfDictionary source, PdfDictionary written, PdfReference reference)
    {
        public PdfDictionary Source => source;

        public PdfReference Reference => reference;

        public PdfDictionary Written => written;

        public HashSet<string> Names { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>A Type 3 font being copied: the drawings written so far, and where they find what they name.</summary>
    private sealed class Type3Copy(Type3Names drawings, PdfReference copy, ResourceScope scope)
    {
        private readonly HashSet<string> _names = new(StringComparer.Ordinal);
        private CodeSet _codes;

        public PdfReference Copy => copy;

        public ResourceScope Scope => scope;

        public List<(string Name, PdfObject Value)> NewDrawings(CodeSet codes)
        {
            var added = codes.Except(_codes);
            _codes |= added;
            return [.. added.IsEmpty ? [] : added.Codes().SelectMany(drawings.Of).Where(_names.Add).Select(name => (name, drawings.Drawing(name)!)).Where(d => d.Item2 is not null)];
        }
    }
}
