// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Forms;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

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
        Store = document.Store;
        Uses = new ContentUses(Store, budget ?? new CopyBudget());
        var catalog = Store.Catalog;
        _structureRoot = Store.Get<PdfDictionary>(catalog, "StructTreeRoot");
        _document.Add(catalog);
        _document.UnionWith(DocumentEntries.Select(key => Store.Get(catalog, key)).OfType<PdfObject>());
        _document.UnionWith(Items(Store.Get(catalog, "Threads")));
        _document.UnionWith(document.Pages.Select(p => p.Dictionary));
        Follow([Store.Get<PdfArray>(Store.Get<PdfDictionary>(catalog, "Pages"), "Kids")], _document, node => [Store.Get<PdfArray>(node, "Kids")]);
        Follow(document.Pages.Select(NoteArray).Append(Store.Get<PdfArray>(FormTree.AcroForm(Store), "Fields")), _attached,
            field => [Store.Get<PdfArray>(field, "Kids"), Store.Get<PdfDictionary>(field, "Parent")]);
    }

    /// <summary>The objects of the document.</summary>
    public PdfObjectStore Store { get; }

    /// <summary>What the contents of the document use.</summary>
    public ContentUses Uses { get; }

    /// <summary>How many parents were read to tell the elements of the structure tree: each is read once.</summary>
    internal int StructureSteps { get; private set; }

    /// <summary>Whether an object is a page, or belongs to the document rather than to a page.</summary>
    public bool IsOfDocument(PdfObject value) => _document.Contains(value) || (value is PdfDictionary dictionary && (IsNamed(dictionary, "Catalog") || IsStructure(dictionary)));

    // A file may hold more than one copy of its catalog.
    private bool IsNamed(PdfDictionary value, string type) => Store.Get(value, "Type") is PdfName name && name.Value == type;

    /// <summary>Whether an object is a note of a page or a form field.</summary>
    public bool IsAttached(PdfObject value) => _attached.Contains(value);

    /// <summary>The notes of <paramref name="pages"/>, and the fields above those that are widgets.</summary>
    public HashSet<PdfObject> AttachedTo(IEnumerable<PdfPage> pages)
    {
        var found = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);

        // Parts may share a list of notes, or the chain of fields above theirs.
        Uses.Budget.Count(Follow(pages.Select(NoteArray), found, note => [Store.Get<PdfDictionary>(note, "Parent")]));
        return found;
    }

    /// <summary>The items of an array but, when it is long, those that are notes outside <paramref name="attached"/>. The list of
    /// the fields of a document leads to those of all its pages, and is copied with each part.</summary>
    public IEnumerable<PdfObject> ItemsWith(PdfArray array, HashSet<PdfObject> attached)
    {
        if (array.Count <= Math.Max(LongArray, attached.Count))
        {
            return array.Items;
        }

        if (!_noteItems.TryGetValue(array, out var known))
        {
            var items = array.Items.Select((item, index) => (Index: index, Value: item is PdfReference or PdfDictionary ? Store.Resolve(item) : null)).ToLookup(i => i.Value is { } value && IsAttached(value));
            known = _noteItems[array] = new NoteItems(items[true].ToLookup(i => i.Value!, i => i.Index, ReferenceEqualityComparer.Instance), [.. items[false].Select(i => i.Index)]);
        }

        return known.Notes.Count == 0 ? array.Items : known.Others.Concat(attached.SelectMany(note => known.Notes[note])).Order().Select(index => array[index]).ToList();
    }

    /// <summary>Where the notes of a long array are, and its other items.</summary>
    private sealed record NoteItems(ILookup<object?, int> Notes, IReadOnlyList<int> Others);

    /// <summary>The notes of a page.</summary>
    public IEnumerable<PdfDictionary> NotesOf(PdfPage page) => Items(NoteArray(page)).OfType<PdfDictionary>();

    private PdfArray? NoteArray(PdfPage page) => Store.Get<PdfArray>(page.Dictionary, "Annots");

    private IEnumerable<PdfObject> Items(PdfObject? array) => ((array as PdfArray)?.Items ?? []).Select(Store.Resolve).OfType<PdfObject>();

    // Adds the dictionaries, those the arrays list and all they lead to, each once; a parent that is a page stops there. An array
    // many lead to is read once too. Returns how many objects were looked at.
    private int Follow(IEnumerable<PdfObject?> from, HashSet<PdfObject> found, Func<PdfDictionary, IEnumerable<PdfObject?>> next)
    {
        var steps = 0;
        var arrays = new HashSet<PdfObject>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<PdfObject?>(from);
        while (pending.TryPop(out var value))
        {
            steps++;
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

        return steps;
    }

    // An element of the structure tree does not have to say its type: it has a role and a parent, up to the root.
    private bool IsStructure(PdfDictionary value)
    {
        if (IsNamed(value, "StructElem") || IsNamed(value, "StructTreeRoot"))
        {
            return true;
        }

        var path = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        for (var element = value; element is not null; element = Store.Get<PdfDictionary>(element, "P"))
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
    public PdfObjectStore Store => survey.Store;

    /// <summary>What the contents of the document use.</summary>
    public ContentUses Uses => survey.Uses;

    /// <summary>What copying the pages may cost.</summary>
    public CopyBudget Budget => survey.Uses.Budget;

    /// <summary>The items of an array but some of those that are notes of the pages left out.</summary>
    public IEnumerable<PdfObject> ItemsOf(PdfArray array) => survey.ItemsWith(array, _attached);

    /// <summary>Whether a page is copied with this entry.</summary>
    public static bool Carries(string pageEntry) => PageEntries.Contains(pageEntry);

    /// <summary>Whether an object belongs to a page left out or to the whole document.</summary>
    public bool Excludes(PdfObject value) => IsLeftOutNote(value) || (!_pages.Contains(value) && survey.IsOfDocument(value));

    /// <summary>Whether an object is a note of a page left out, or a field with no widget on the pages copied.</summary>
    public bool IsLeftOutNote(PdfObject value) => survey.IsAttached(value) && !_attached.Contains(value);

    /// <summary>The notes of a page.</summary>
    public IEnumerable<PdfDictionary> NotesOf(PdfPage page) => survey.NotesOf(page);

    /// <summary>The resources a note, and the fields above it, write their values with.</summary>
    public IEnumerable<PdfDictionary> ResourcesOf(PdfDictionary note)
    {
        var field = note;
        for (var depth = 0; field is not null && depth < MaxFieldDepth; depth++, field = Store.Get<PdfDictionary>(field, "Parent"))
        {
            if (Store.Get<PdfDictionary>(field, "DR") is { } resources)
            {
                yield return resources;
            }
        }
    }

    /// <summary>What the default appearances of the fields of the pages, and of the form itself, use.</summary>
    public ContentUse FieldUse => _fieldUse ??= ReadFieldUse();

    private ContentUse ReadFieldUse()
    {
        byte[] appearances = [.. _attached.OfType<PdfDictionary>().Append(FormTree.AcroForm(Store))
            .Select(entry => Store.Get(entry, "DA")).OfType<PdfString>().SelectMany(appearance => appearance.Bytes.Append((byte)'\n'))];

        // Those of the form and of the fields above the notes are read again for each part.
        Budget.Read(appearances.Length);
        return ContentUse.Of(appearances, Store);
    }

    /// <summary>The names of those of <paramref name="fonts"/> the fields of the pages, and the form itself, write their values
    /// with: all of them when a default appearance cannot be read with certainty.</summary>
    public IEnumerable<string> FieldFonts(PdfDictionary fonts) => FieldUse.ReadsAll
        ? fonts.Entries.Select(e => e.Key)
        : FieldUse.Names.Where(n => n.Category == "Font").Select(n => n.Name);
}
