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

    public PageSurvey(PdfDocument document)
    {
        Store = document.Store;
        Uses = new ContentUses(Store);
        var catalog = Store.Catalog;
        _structureRoot = Store.Get<PdfDictionary>(catalog, "StructTreeRoot");
        _document.Add(catalog);
        _document.UnionWith(DocumentEntries.Select(key => Store.Get(catalog, key)).OfType<PdfObject>());
        _document.UnionWith(Items(Store.Get(catalog, "Threads")));
        _document.UnionWith(document.Pages.Select(p => p.Dictionary));
        Follow(Items(Store.Get(Store.Get<PdfDictionary>(catalog, "Pages"), "Kids")), _document, node => Items(Store.Get(node, "Kids")));
        Follow(document.Pages.SelectMany(NotesOf).Concat(Items(Store.Get(FormTree.AcroForm(Store), "Fields"))), _attached, Relatives);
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
        Follow(pages.SelectMany(NotesOf), found, note => [Store.Get(note, "Parent")]);
        return found;
    }

    /// <summary>The notes of a page.</summary>
    public IEnumerable<PdfDictionary> NotesOf(PdfPage page) => Items(Store.Get(page.Dictionary, "Annots")).OfType<PdfDictionary>();

    private IEnumerable<PdfObject?> Relatives(PdfDictionary field) => Items(Store.Get(field, "Kids")).Append(Store.Get(field, "Parent"));

    private IEnumerable<PdfObject> Items(PdfObject? array) => ((array as PdfArray)?.Items ?? []).Select(Store.Resolve).OfType<PdfObject>();

    // Adds the dictionaries and all they lead to, each once; a parent that is a page stops there.
    private void Follow(IEnumerable<PdfObject?> from, HashSet<PdfObject> found, Func<PdfDictionary, IEnumerable<PdfObject?>> next)
    {
        var pending = new Stack<PdfObject?>(from);
        while (pending.TryPop(out var value))
        {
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
    public ContentUse FieldUse => _fieldUse ??= ContentUse.Of([.. _attached.OfType<PdfDictionary>().Append(FormTree.AcroForm(Store))
        .Select(entry => Store.Get(entry, "DA")).OfType<PdfString>().SelectMany(appearance => appearance.Bytes.Append((byte)'\n'))]);

    /// <summary>The names of those of <paramref name="fonts"/> the fields of the pages, and the form itself, write their values
    /// with: all of them when a default appearance cannot be read with certainty.</summary>
    public IEnumerable<string> FieldFonts(PdfDictionary fonts) => FieldUse.ReadsAll
        ? fonts.Entries.Select(e => e.Key)
        : FieldUse.Names.Where(n => n.Category == "Font").Select(n => n.Name);
}
