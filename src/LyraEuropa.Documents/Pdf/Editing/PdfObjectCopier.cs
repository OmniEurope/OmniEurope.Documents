// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Writing;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// Copies pages and everything they reference from a source document into a new object table. Each source
/// object is copied once (shared fonts and images stay shared). References to pages that are not copied
/// (links, outline targets) become null instead of dragging those pages along. Strings and streams arrive
/// decrypted, so the output is never encrypted. With a <see cref="PageSelection"/>, the pages carry only what they
/// reach by themselves: nothing of the pages left out, nor of what describes the whole document.
/// </summary>
internal sealed class PdfObjectCopier(PdfObjectTable target, Func<PdfObjectStore, PdfStream, PdfStream>? transformStream = null)
{
    private const int MaxDepth = 256;
    private readonly Dictionary<(PdfObjectStore, int), PdfReference> _copied = [];
    private readonly Queue<(PdfObjectStore Store, PdfObject Source, PdfReference Target, ISet<int>? Pages)> _pending = new();
    private readonly Dictionary<PdfObject, PdfObject> _replacements = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfObject, PdfReference> _replaced = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfObject> _purged = new(ReferenceEqualityComparer.Instance);

    private PageSelection? _selection;
    private UsedResources? _used;

    // Set with the selection, or for a page asked for again: what copies whole documents, once, is not counted.
    private CountedObjects? _objects;

    // Set for a page asked for again: the numbers of all the pages asked for, which all such copiers read, the one that is not to be
    // read there, what belongs to its notes, and the copier of the first copies.
    private IReadOnlyDictionary<(PdfObjectStore, int), PdfReference>? _pages;
    private (PdfObjectStore, int) _repeated;
    private HashSet<PdfObject>? _ownNotes;
    private PdfObjectCopier? _first;

    /// <summary>Limits the pages copied from now on to what <paramref name="selection"/>, of their document, lets them carry.</summary>
    public void Limit(PageSelection selection)
    {
        _selection = selection;
        _objects = selection.Objects;
        _used = new UsedResources(selection.Objects, selection.Uses, target, value => Copy(selection.Objects.Store, value, NoPages, 0));
    }

    /// <summary>Makes this copier that of <paramref name="page"/>, copied once more: what leads to another page leads to the one
    /// <paramref name="pages"/> gives, and what leads to the page itself, <paramref name="number"/> there, to the new copy; what leads
    /// to a note or a field of other pages only leads to the copy <paramref name="first"/> makes of it. The work is counted by
    /// <paramref name="objects"/>.</summary>
    public void Repeat(PdfPage page, (PdfObjectStore, int) number, IReadOnlyDictionary<(PdfObjectStore, int), PdfReference> pages, PdfObjectCopier first, CountedObjects objects)
    {
        (_repeated, _pages, _first, _objects) = (number, pages, first, objects);
        _ownNotes = _selection?.AttachedTo(page);
    }

    // The pages copied have their numbers already: no other is copied from what the resources lead to.
    private static readonly HashSet<int> NoPages = [];

    /// <summary>The entries (a dictionary and one of its keys) that are not copied; null copies them all.</summary>
    public Func<PdfDictionary, string, bool>? LeaveOut { get; init; }

    /// <summary>Makes every later copy of <paramref name="source"/> (by identity) one copy of
    /// <paramref name="replacement"/>, an indirect object written only when something copied reaches it.</summary>
    public void Replace(PdfObject source, PdfObject replacement) => _replacements[source] = replacement;

    /// <summary>Leaves the objects (by identity) out of every later copy: the entries and array items that lead to
    /// one are not copied.</summary>
    public void Purge(IEnumerable<PdfObject> objects) => _purged.UnionWith(objects);

    /// <summary>Copies a whole object graph (a catalog with its page tree, an information dictionary): every
    /// reference is followed and parents are kept.</summary>
    public PdfObject CopyObject(PdfObjectStore store, PdfObject value)
    {
        var copy = Copy(store, value, null, 0);
        Drain();
        return copy;
    }

    /// <summary>Copies a page: inherited attributes become its own, its parent becomes <paramref name="parent"/>;
    /// <paramref name="entries"/> and <paramref name="resources"/> stand for the page's own when given.</summary>
    public PdfReference CopyPage(PdfPage page, PdfReference parent, ISet<int> copiedPageNumbers, int? rotate = null, PdfDictionary? entries = null, PdfDictionary? resources = null)
    {
        var store = page.Store;
        var reference = page.Reference is { } r ? Map(store, r) : target.Reserve();
        var copy = new PdfDictionary();
        var carried = Entries(entries ?? page.Dictionary);
        _objects?.Budget.HoldDictionary(carried.Count);
        foreach (var (key, value) in carried)
        {
            if (IsCarried(key) && !Omitted(store, page.Dictionary, key, value))
            {
                copy.Set(key, Copy(store, value, copiedPageNumbers, 0));
            }
        }

        copy.SetName("Type", "Page").Set("Parent", parent);
        var ownResources = resources ?? page.Resources;
        copy.Set("Resources", ownResources is null ? new PdfDictionary() : _used?.Copy(ownResources) ?? Copy(store, ownResources, copiedPageNumbers, 0));
        SetFrame(copy, page, rotate ?? page.Rotation);
        target.Set(reference, copy);
        Use(page);
        Drain();
        return reference;
    }

    // Resources are copied apart (the inherited ones, or the replacement given): copying them here too would write unused objects.
    private bool IsCarried(string key) =>
        key is not ("Parent" or "B" or "StructParents" or "PieceInfo" or "Resources") && (_selection is null || PageSelection.Carries(key));

    // The content of the page, and the appearances of its notes, which find what they lack in the resources of their field and
    // of the page.
    private void Use(PdfPage page)
    {
        if (_selection is not { } selection || _used is not { } used)
        {
            return;
        }

        used.Page(page);
        foreach (var note in selection.NotesOf(page))
        {
            var outer = selection.ResourcesOf(note).Concat(page.Resources is { } resources ? [resources] : []).ToList();
            foreach (var appearance in selection.AppearancesOf(note))
            {
                selection.Objects.Budget.Count(1 + outer.Count);
                used.Draw(appearance, outer);
            }
        }
    }

    /// <summary>The form of the pages copied: the fields they show, whose widgets some viewers draw only from a form, and what
    /// is needed to write in them. The order its values are calculated in (CO) and what it says of its signatures (SigFlags) are not
    /// kept. Null when they show none.</summary>
    public PdfDictionary? CopyForm()
    {
        if (_selection is not { } selection || selection.Form is not { } source)
        {
            return null;
        }

        var (store, objects) = (selection.Objects.Store, selection.Objects);
        var kept = CopyFields();
        if (kept.Count == 0)
        {
            return null;
        }

        var form = new PdfDictionary().Set("Fields", new PdfArray(kept));
        foreach (var key in new[] { "NeedAppearances", "DA", "Q" }.Where(source.ContainsKey))
        {
            form.Set(key, Copy(store, source[key]!, NoPages, 0));
        }

        var fonts = objects.Get<PdfDictionary>(objects.Get<PdfDictionary>(source, "DR"), "Font") ?? new PdfDictionary();
        objects.Budget.Count(selection.FieldUse.Names.Count);
        var used = selection.FieldFonts(fonts).Where(name => objects.Get(fonts, name) is PdfDictionary).Aggregate(new PdfDictionary(), (d, name) => d.Set(name, Copy(store, fonts[name]!, NoPages, 0)));
        form.Set("DR", used.Entries.Count > 0 ? new PdfDictionary().Set("Font", used) : null);
        Drain();
        return form;
    }

    /// <summary>The fields a page copied once more shows, to be added to the form.</summary>
    public List<PdfObject> CopyOwnFields()
    {
        var kept = CopyFields();
        Drain();
        return kept;
    }

    /// <summary>Copies what the pages copied once more lead to, of the notes and fields of the first copies.</summary>
    public void CopyPending() => Drain();

    private List<PdfObject> CopyFields()
    {
        if (_selection is not { } selection)
        {
            return [];
        }

        var (store, objects) = (selection.Objects.Store, selection.Objects);
        if (objects.Get<PdfArray>(selection.Form, "Fields") is not { } fields)
        {
            return [];
        }

        var items = _ownNotes is null ? selection.ItemsOf(fields) : selection.ItemsAmong(fields, _ownNotes);
        return items.Where(f => f is not PdfNull && !Purged(store, f)).Select(f => Copy(store, f, NoPages, 1)).Where(f => f is not PdfNull).ToList();
    }

    /// <summary>Sets the boxes and the rotation of a page.</summary>
    internal static void SetFrame(PdfDictionary copy, PdfPage page, int rotation)
    {
        copy.Set("MediaBox", Box(page.MediaBox));
        if (!page.CropBox.Equals(page.MediaBox))
        {
            copy.Set("CropBox", Box(page.CropBox));
        }

        copy.Set("Rotate", rotation == 0 ? null : PdfNumber.Of(rotation));
    }

    /// <summary>The indirect objects copied so far: each source object, or what replaced it, with its new number.</summary>
    public IEnumerable<(PdfObject Source, int Number)> Copied =>
        _copied.Select(c => (c.Key.Item1.Resolve(new PdfReference(c.Key.Item2, 0)) ?? PdfNull.Instance, c.Value.Number)).Concat(_replaced.Select(r => (_replacements[r.Key], r.Value.Number)));

    /// <summary>Reserves the target reference of a page to copy, so links between pages survive; null for a page no
    /// reference leads to.</summary>
    public PdfReference? Reserve(PdfPage page) => page.Reference is { } reference ? Map(page.Store, reference) : null;

    // What an object already has as its number: that given here, or that of another page asked for.
    private PdfReference? NumberOf(PdfObjectStore store, PdfReference source) =>
        _copied.TryGetValue((store, source.Number), out var known) || (_pages?.TryGetValue((store, source.Number), out known) == true && _repeated != (store, source.Number)) ? known : null;

    private PdfReference Map(PdfObjectStore store, PdfReference source)
    {
        if (NumberOf(store, source) is not { } mapped)
        {
            mapped = target.Reserve();
            _copied[(store, source.Number)] = mapped;
        }

        return mapped;
    }

    private PdfObject Copy(PdfObjectStore store, PdfObject value, ISet<int>? pages, int depth)
    {
        if (depth > MaxDepth)
        {
            return PdfNull.Instance;
        }

        if (_replacements.TryGetValue(value, out var replacement))
        {
            return Replaced(store, value, replacement, pages);
        }

        switch (value)
        {
            case PdfReference reference:
                return CopyReference(store, reference, pages, depth);
            case PdfStream stream:
                return CopyStream(store, stream, pages, depth);
            case PdfDictionary dictionary:
                var dictionaryCopy = new PdfDictionary();
                CopyEntries(store, dictionary, dictionaryCopy, pages, depth);
                return dictionaryCopy;
            case PdfArray array:
                var arrayCopy = new PdfArray((_selection?.ItemsOf(array) ?? _objects?.Items(array) ?? array.Items).Where(item => !Purged(store, item)).Select(item => Copy(store, item, pages, depth + 1)));
                _objects?.Budget.HoldArray(arrayCopy.Count);
                return arrayCopy;
            case PdfString text:
                _objects?.Budget.Write(text.Bytes.LongLength);
                return text;
            case PdfName name:
                _objects?.Budget.Write(name.Value.Length);
                return name;
            default:
                return value;
        }
    }

    private PdfStream CopyStream(PdfObjectStore store, PdfStream stream, ISet<int>? pages, int depth)
    {
        var source = transformStream?.Invoke(store, stream) ?? stream;
        _objects?.Budget.Write(source.Data.LongLength);
        var streamCopy = new PdfStream(source.Data);
        CopyEntries(store, source, streamCopy, pages, depth);
        if (_used?.IsContent(stream) == true)
        {
            _used.Draw(stream);
        }

        return streamCopy;
    }

    private IReadOnlyList<KeyValuePair<string, PdfObject>> Entries(PdfDictionary dictionary) => _objects?.Entries(dictionary) ?? dictionary.Entries;

    private PdfObject? Resolve(PdfObjectStore store, PdfObject? value) => _objects is null ? store.Resolve(value) : _objects.Resolve(value);

    private PdfObject CopyReference(PdfObjectStore store, PdfReference reference, ISet<int>? pages, int depth)
    {
        if (NumberOf(store, reference) is { } existing)
        {
            return existing;
        }

        var resolved = Resolve(store, reference);
        if (resolved is null || _purged.Contains(resolved) || _selection?.Excludes(resolved) == true)
        {
            return PdfNull.Instance;
        }

        // A copy of its own would be a field no page shows, outside the form: an action would change nothing.
        if (_ownNotes is not null && _selection?.IsAttached(resolved) == true && !_ownNotes.Contains(resolved))
        {
            return _first!.CopyReference(store, reference, pages, depth);
        }

        if (_replacements.TryGetValue(resolved, out var replacement))
        {
            return _copied[(store, reference.Number)] = Replaced(store, resolved, replacement, pages);
        }

        if (pages is not null && resolved is PdfDictionary { } dictionary && dictionary["Type"] is PdfName { Value: "Page" or "Pages" or "Template" } && !pages.Contains(reference.Number))
        {
            return PdfNull.Instance;
        }

        // Copied later from the queue: long reference chains never deepen the call stack.
        var mapped = Map(store, reference);
        _pending.Enqueue((store, resolved, mapped, pages));
        return mapped;
    }

    private void CopyEntries(PdfObjectStore store, PdfDictionary source, PdfDictionary destination, ISet<int>? pages, int depth)
    {
        var entries = Entries(source);
        _objects?.Budget.HoldDictionary(entries.Count);
        foreach (var (key, value) in entries)
        {
            if (Omitted(store, source, key, value))
            {
                continue;
            }

            if (pages is not null && key == "Parent" && value is PdfReference parent && Resolve(store, parent) is PdfDictionary { } p && p["Type"] is PdfName { Value: "Pages" })
            {
                continue;
            }

            _objects?.Budget.Write(key.Length);
            destination.Set(key, Limited(store, source, key) ?? OwnKids(store, source, key, pages, depth + 1) ?? Copy(store, value, pages, depth + 1));
        }
    }

    // A page copied once more has its own copy of the fields it shows, with its widgets alone: those of the other pages have theirs.
    // The list of these is made for this copy alone: it is not read as those of the document, which are remembered for the next files.
    private PdfArray? OwnKids(PdfObjectStore store, PdfDictionary source, string key, ISet<int>? pages, int depth)
    {
        if (key != "Kids" || _ownNotes is null || _selection is not { } selection || !selection.IsAttached(source) || selection.Objects.Get<PdfArray>(source, key) is not { } kids)
        {
            return null;
        }

        var own = new PdfArray(selection.ItemsAmong(kids, _ownNotes));
        var copy = new PdfArray(selection.Objects.Items(own).Where(item => !Purged(store, item)).Select(item => Copy(store, item, pages, depth + 1)));
        selection.Objects.Budget.HoldArray(copy.Count);
        return copy;
    }

    // The resources of a content or of a field, and the drawings of a font, take only what is used, once it is known.
    private PdfReference? Limited(PdfObjectStore store, PdfDictionary source, string key) => key switch
    {
        "Resources" when _used?.IsModel(source) == false && Resolve(store, source[key]) is PdfDictionary resources => _used.Copy(resources),
        "DR" when _used is not null && _selection is not null && Resolve(store, source[key]) is PdfDictionary resources => _used.Copy(resources, _selection.FieldUse),
        "CharProcs" when _used?.IsType3(source) == true => _used.Drawings(source),
        _ => null,
    };

    // An application keeps under PieceInfo what it wants, other pages included.
    private bool Omitted(PdfObjectStore store, PdfDictionary source, string key, PdfObject value) =>
        LeaveOut?.Invoke(source, key) == true || Purged(store, value) || (_selection is not null && (key == "PieceInfo" || IsExcluded(store, value)));

    private bool IsExcluded(PdfObjectStore store, PdfObject value) => value is PdfReference or PdfDictionary && Resolve(store, value) is { } resolved && _selection!.Excludes(resolved);

    private bool Purged(PdfObjectStore store, PdfObject value) =>
        (_purged.Count > 0 && Resolve(store, value) is { } resolved && _purged.Contains(resolved))
        || (_selection is not null && value is PdfReference or PdfDictionary && Resolve(store, value) is { } note && _selection!.IsLeftOutNote(note));

    private PdfReference Replaced(PdfObjectStore store, PdfObject source, PdfObject replacement, ISet<int>? pages)
    {
        if (!_replaced.TryGetValue(source, out var reference))
        {
            reference = target.Reserve();
            _replaced[source] = reference;
            _pending.Enqueue((store, replacement, reference, pages));
        }

        return reference;
    }

    private void Drain()
    {
        do
        {
            while (_pending.TryDequeue(out var item))
            {
                target.Set(item.Target, Copy(item.Store, item.Source, item.Pages, 0));
            }
        }
        while (_used?.Step() == true || _pending.Count > 0);
    }

    private static PdfArray Box(PdfRectangle box) => PdfArray.OfNumbers(box.Left, box.Bottom, box.Right, box.Top);
}
