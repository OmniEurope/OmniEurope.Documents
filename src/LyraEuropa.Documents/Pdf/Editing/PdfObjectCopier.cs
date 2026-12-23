// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Writing;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// Copies pages and everything they reference from a source document into a new object table. Each source
/// object is copied once (shared fonts and images stay shared). References to pages that are not copied
/// (links, outline targets) become null instead of dragging those pages along. Strings and streams arrive
/// decrypted, so the output is never encrypted.
/// </summary>
internal sealed class PdfObjectCopier(PdfObjectTable target, Func<PdfObjectStore, PdfStream, PdfStream>? transformStream = null)
{
    private const int MaxDepth = 256;
    private readonly Dictionary<(PdfObjectStore, int), PdfReference> _copied = [];
    private readonly Queue<(PdfObjectStore Store, PdfObject Source, PdfReference Target, ISet<int>? Pages)> _pending = new();
    private readonly Dictionary<PdfObject, PdfObject> _replacements = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfObject, PdfReference> _replaced = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfObject> _purged = new(ReferenceEqualityComparer.Instance);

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
        foreach (var (key, value) in (entries ?? page.Dictionary).Entries)
        {
            // Resources are copied below (the inherited ones, or the replacement given): copying them here too would write unused objects.
            if (key is "Parent" or "B" or "StructParents" or "PieceInfo" or "Resources" || Omitted(store, page.Dictionary, key, value))
            {
                continue;
            }

            copy.Set(key, Copy(store, value, copiedPageNumbers, 0));
        }

        copy.SetName("Type", "Page").Set("Parent", parent);
        var ownResources = resources ?? page.Resources;
        copy.Set("Resources", ownResources is null ? new PdfDictionary() : Copy(store, ownResources, copiedPageNumbers, 0));
        SetFrame(copy, page, rotate ?? page.Rotation);
        target.Set(reference, copy);
        Drain();
        return reference;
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

    /// <summary>Reserves the target references of the pages to copy, so links between them survive.</summary>
    public void Reserve(PdfPage page)
    {
        if (page.Reference is { } reference)
        {
            Map(page.Store, reference);
        }
    }

    private PdfReference Map(PdfObjectStore store, PdfReference source)
    {
        if (!_copied.TryGetValue((store, source.Number), out var mapped))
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
                var source = transformStream?.Invoke(store, stream) ?? stream;
                var streamCopy = new PdfStream(source.Data);
                CopyEntries(store, source, streamCopy, pages, depth);
                return streamCopy;
            case PdfDictionary dictionary:
                var dictionaryCopy = new PdfDictionary();
                CopyEntries(store, dictionary, dictionaryCopy, pages, depth);
                return dictionaryCopy;
            case PdfArray array:
                return new PdfArray(array.Items.Where(item => !Purged(store, item)).Select(item => Copy(store, item, pages, depth + 1)));
            default:
                return value;
        }
    }

    private PdfObject CopyReference(PdfObjectStore store, PdfReference reference, ISet<int>? pages, int depth)
    {
        if (_copied.TryGetValue((store, reference.Number), out var existing))
        {
            return existing;
        }

        var resolved = store.Resolve(reference);
        if (resolved is null || _purged.Contains(resolved))
        {
            return PdfNull.Instance;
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
        foreach (var (key, value) in source.Entries)
        {
            if (Omitted(store, source, key, value))
            {
                continue;
            }

            if (pages is not null && key == "Parent" && value is PdfReference parent && store.Resolve(parent) is PdfDictionary { } p && p["Type"] is PdfName { Value: "Pages" })
            {
                continue;
            }

            destination.Set(key, Copy(store, value, pages, depth + 1));
        }
    }

    private bool Omitted(PdfObjectStore store, PdfDictionary source, string key, PdfObject value) =>
        LeaveOut?.Invoke(source, key) == true || Purged(store, value);

    private bool Purged(PdfObjectStore store, PdfObject value) => _purged.Count > 0 && store.Resolve(value) is { } resolved && _purged.Contains(resolved);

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
        while (_pending.TryDequeue(out var item))
        {
            target.Set(item.Target, Copy(item.Store, item.Source, item.Pages, 0));
        }
    }

    private static PdfArray Box(PdfRectangle box) => PdfArray.OfNumbers(box.Left, box.Bottom, box.Right, box.Top);
}
