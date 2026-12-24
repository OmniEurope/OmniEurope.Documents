// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// What belongs to the whole document or to one of its pages, read once for all the parts copied out of it: the page
/// tree, the structures the catalog holds, the notes of the pages and the form fields.
/// </summary>
internal sealed class PageSurvey
{
    // The entries of the catalog that describe the whole document. Those a page may share with it (the output intents,
    // the signature a permission names) are left out of this list.
    private static readonly string[] DocumentEntries =
        ["Pages", "Names", "Dests", "Outlines", "Threads", "AcroForm", "StructTreeRoot", "DPartRoot", "Metadata", "PageLabels", "Collection", "OCProperties", "PieceInfo"];

    private readonly HashSet<PdfObject> _document = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfObject> _attached = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfDictionary> _structure = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfDictionary> _outsideStructure = new(ReferenceEqualityComparer.Instance);
    private readonly PdfDictionary? _structureRoot;

    // From how many items an array is not read whole again for each part.
    private const int LongArray = 64;

    private readonly Dictionary<PdfArray, NoteItems> _noteItems = new(ReferenceEqualityComparer.Instance);

    /// <summary>Reads <paramref name="document"/> to copy pages of it within <paramref name="budget"/>.</summary>
    public PageSurvey(PdfDocument document, CopyBudget? budget = null)
    {
        Objects = new CountedObjects(document.Store, budget ?? new CopyBudget());
        Uses = new ContentUses(Objects);
        var catalog = document.Store.Catalog;
        Form = Objects.Get<PdfDictionary>(catalog, "AcroForm");
        _structureRoot = Objects.Get<PdfDictionary>(catalog, "StructTreeRoot");
        _document.Add(catalog);
        _document.UnionWith(DocumentEntries.Select(key => Objects.Get(catalog, key)).OfType<PdfObject>());
        _document.UnionWith(Items(Objects.Get<PdfArray>(catalog, "Threads")));
        _document.UnionWith(document.Pages.Select(p => p.Dictionary));
        Follow([Objects.Get<PdfArray>(Objects.Get<PdfDictionary>(catalog, "Pages"), "Kids")], _document, node => [Objects.Get<PdfArray>(node, "Kids")]);
        Follow(document.Pages.Select(NoteArray).Append(Objects.Get<PdfArray>(Form, "Fields")), _attached,
            field => [Objects.Get<PdfArray>(field, "Kids"), Objects.Get<PdfDictionary>(field, "Parent")]);
    }

    /// <summary>The objects of the document.</summary>
    public CountedObjects Objects { get; }

    /// <summary>The interactive form of the document, or null.</summary>
    public PdfDictionary? Form { get; }

    /// <summary>What the contents of the document use.</summary>
    public ContentUses Uses { get; }

    /// <summary>How many parents were read to tell the elements of the structure tree: each is read once.</summary>
    internal int StructureSteps { get; private set; }

    /// <summary>How many long arrays are remembered with the notes they hold: arrays of the document only, however many files are made.</summary>
    internal int LongArrays => _noteItems.Count;

    /// <summary>Whether an object is a page, or belongs to the document rather than to a page.</summary>
    public bool IsOfDocument(PdfObject value) => _document.Contains(value) || (value is PdfDictionary dictionary && (IsNamed(dictionary, "Catalog") || IsStructure(dictionary)));

    // A file may hold more than one copy of its catalog.
    private bool IsNamed(PdfDictionary value, string type) => Objects.Get(value, "Type") is PdfName name && name.Value == type;

    /// <summary>Whether an object is a note of a page or a form field.</summary>
    public bool IsAttached(PdfObject value) => _attached.Contains(value);

    /// <summary>The notes of <paramref name="pages"/>, and the fields above those that are widgets.</summary>
    public HashSet<PdfObject> AttachedTo(IEnumerable<PdfPage> pages)
    {
        var found = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);

        // Parts may share a list of notes, or the chain of fields above theirs.
        Follow(pages.Select(NoteArray), found, note => [Objects.Get<PdfDictionary>(note, "Parent")]);
        return found;
    }

    /// <summary>The items of an array but, when it is long, those that are notes outside <paramref name="attached"/>. The list of
    /// the fields of a document leads to those of all its pages, and is copied with each part.</summary>
    public IEnumerable<PdfObject> ItemsWith(PdfArray array, HashSet<PdfObject> attached)
    {
        if (array.Count <= Math.Max(LongArray, attached.Count))
        {
            return Objects.Items(array);
        }

        if (!_noteItems.TryGetValue(array, out var known))
        {
            var (notes, others) = (new List<(PdfObject Note, int Index)>(), new List<int>());
            foreach (var (index, item) in Objects.Items(array).Index())
            {
                if (item is PdfReference or PdfDictionary && Objects.Resolve(item) is { } value && IsAttached(value))
                {
                    notes.Add((value, index));
                }
                else
                {
                    others.Add(index);
                }
            }

            known = _noteItems[array] = new NoteItems(notes.ToLookup(n => (object?)n.Note, n => n.Index, ReferenceEqualityComparer.Instance), notes.Count == 0 ? [] : others);
        }

        if (known.Notes.Count == 0)
        {
            return Objects.Items(array);
        }

        Objects.Budget.Count(known.Others.Count + attached.Count);
        var kept = known.Others.Concat(attached.SelectMany(note => known.Notes[note])).Order().Select(index => array[index]).ToList();
        Objects.Budget.Count(Math.Max(0, kept.Count - known.Others.Count));
        return kept;
    }

    /// <summary>Where the notes of a long array are, and its other items.</summary>
    private sealed record NoteItems(ILookup<object?, int> Notes, IReadOnlyList<int> Others);

    /// <summary>The notes of a page.</summary>
    public IEnumerable<PdfDictionary> NotesOf(PdfPage page) => Items(NoteArray(page)).OfType<PdfDictionary>();

    private PdfArray? NoteArray(PdfPage page) => Objects.Get<PdfArray>(page.Dictionary, "Annots");

    private IEnumerable<PdfObject> Items(PdfArray? array) => Objects.Items(array).Select(Objects.Resolve).OfType<PdfObject>();

    // Adds the dictionaries, those the arrays list and all they lead to, each once; a parent that is a page stops there. An array
    // many lead to is read once too.
    private void Follow(IEnumerable<PdfObject?> from, HashSet<PdfObject> found, Func<PdfDictionary, IEnumerable<PdfObject?>> next)
    {
        var arrays = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<PdfObject?>(from);
        while (pending.TryPop(out var value))
        {
            if (value is null)
            {
                continue;
            }

            Objects.Budget.Count(1);
            if (value is PdfArray array && arrays.Add(array))
            {
                foreach (var item in Items(array).OfType<PdfDictionary>())
                {
                    pending.Push(item);
                }
            }

            if (value is not PdfDictionary dictionary || (found != _document && _document.Contains(dictionary)) || !found.Add(dictionary))
            {
                continue;
            }

            foreach (var other in next(dictionary))
            {
                pending.Push(other);
            }
        }
    }

    // An element of the structure tree does not have to say its type: it has a role and a parent, up to the root.
    private bool IsStructure(PdfDictionary value)
    {
        if (IsNamed(value, "StructElem") || IsNamed(value, "StructTreeRoot"))
        {
            return true;
        }

        var path = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        for (var element = value; element is not null; element = Objects.Get<PdfDictionary>(element, "P"))
        {
            StructureSteps++;
            if (element == _structureRoot || _structure.Contains(element))
            {
                _structure.UnionWith(path);
                return true;
            }

            if (_structureRoot is null || !element.ContainsKey("S") || _outsideStructure.Contains(element) || !path.Add(element))
            {
                break;
            }
        }

        _outsideStructure.UnionWith(path);
        return false;
    }
}

/// <summary>What a copy of some pages of a document may carry.</summary>
internal sealed class PageSelection(PageSurvey survey, IReadOnlyCollection<PdfPage> pages)
{
    // What the format gives a page, but what ties it to the rest of the document (its article threads, its place in the
    // structure tree and in the document parts) or is private to an application, which may keep there what other pages show.
    private static readonly HashSet<string> PageEntries = new(StringComparer.Ordinal)
    {
        "LastModified", "BleedBox", "TrimBox", "ArtBox", "BoxColorInfo", "Contents", "Group", "Thumb", "Dur", "Trans", "Annots", "AA", "Metadata", "PZ",
        "SeparationInfo", "Tabs", "PresSteps", "UserUnit", "VP", "AF", "OutputIntents",
    };

    private const int MaxFieldDepth = 32;

    private readonly HashSet<PdfObject> _attached = survey.AttachedTo(pages);
    private ContentUse? _fieldUse;
    private readonly HashSet<PdfObject> _pages = new(pages.Select(p => p.Dictionary), ReferenceEqualityComparer.Instance);

    /// <summary>The objects of the document.</summary>
    public CountedObjects Objects => survey.Objects;

    /// <summary>The interactive form of the document, or null.</summary>
    public PdfDictionary? Form => survey.Form;

    /// <summary>What the contents of the document use.</summary>
    public ContentUses Uses => survey.Uses;

    /// <summary>The items of an array but some of those that are notes of the pages left out.</summary>
    public IEnumerable<PdfObject> ItemsOf(PdfArray array) => survey.ItemsWith(array, _attached);

    /// <summary>The notes of one of the pages, and the fields above them.</summary>
    public HashSet<PdfObject> AttachedTo(PdfPage page) => survey.AttachedTo([page]);

    /// <summary>The items of a list of fields or widgets that are among <paramref name="attached"/>.</summary>
    public IEnumerable<PdfObject> ItemsAmong(PdfArray array, HashSet<PdfObject> attached) =>
        survey.ItemsWith(array, attached).Where(item => Objects.Resolve(item) is { } value && attached.Contains(value));

    /// <summary>Whether an object is a note of a page or a form field.</summary>
    public bool IsAttached(PdfObject value) => survey.IsAttached(value);

    /// <summary>Whether a page is copied with this entry.</summary>
    public static bool Carries(string pageEntry) => PageEntries.Contains(pageEntry);

    /// <summary>Whether an object belongs to a page left out or to the whole document.</summary>
    public bool Excludes(PdfObject value) => IsLeftOutNote(value) || (!_pages.Contains(value) && survey.IsOfDocument(value));

    /// <summary>Whether an object is a note of a page left out, or a field with no widget on the pages copied.</summary>
    public bool IsLeftOutNote(PdfObject value) => survey.IsAttached(value) && !_attached.Contains(value);

    /// <summary>The notes of a page.</summary>
    public IEnumerable<PdfDictionary> NotesOf(PdfPage page) => survey.NotesOf(page);

    /// <summary>Every form a note may be drawn with: its appearances in all their states, and its icons.</summary>
    public IEnumerable<PdfStream> AppearancesOf(PdfDictionary note)
    {
        var icons = Objects.Get<PdfDictionary>(note, "MK");
        var appearances = Objects.Entries(Objects.Get<PdfDictionary>(note, "AP")).Select(e => Objects.Resolve(e.Value));
        return appearances.Concat(new[] { "I", "RI", "IX" }.Select(key => Objects.Get(icons, key))).SelectMany(form => form switch
        {
            PdfStream stream => [stream],
            PdfDictionary states => Objects.Entries(states).Select(e => Objects.Resolve(e.Value)).OfType<PdfStream>(),
            _ => Array.Empty<PdfStream>(),
        });
    }

    /// <summary>The resources a note, and the fields above it, write their values with.</summary>
    public IEnumerable<PdfDictionary> ResourcesOf(PdfDictionary note)
    {
        var field = note;
        for (var depth = 0; field is not null && depth < MaxFieldDepth; depth++, field = Objects.Get<PdfDictionary>(field, "Parent"))
        {
            if (Objects.Get<PdfDictionary>(field, "DR") is { } resources)
            {
                yield return resources;
            }
        }
    }

    /// <summary>What the default appearances of the fields of the pages, and of the form itself, use.</summary>
    public ContentUse FieldUse => _fieldUse ??= ReadFieldUse();

    private ContentUse ReadFieldUse()
    {
        // Fields may share one, however long: it is read once for a part.
        var appearances = _attached.OfType<PdfDictionary>().Append(Form).Select(entry => Objects.Get(entry, "DA")).OfType<PdfString>().Distinct(ReferenceEqualityComparer.Instance).Cast<PdfString>();
        using var joined = new MemoryStream();
        foreach (var appearance in appearances)
        {
            Objects.Budget.Read(1 + appearance.Bytes.Length);
            joined.Write(appearance.Bytes);
            joined.WriteByte((byte)'\n');
        }

        return ContentUse.Of(joined.ToArray(), Objects);
    }

    /// <summary>The names of those of <paramref name="fonts"/> the fields of the pages, and the form itself, write their values
    /// with: all of them when a default appearance cannot be read with certainty.</summary>
    public IEnumerable<string> FieldFonts(PdfDictionary fonts) => FieldUse.ReadsAll
        ? Objects.Entries(fonts).Select(e => e.Key)
        : FieldUse.Names.Where(n => n.Category == "Font").Select(n => n.Name);
}
