// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// The objects of a document as a call that copies pages reads them: each reference followed, item, entry and byte decoded is
/// counted in its <see cref="CopyBudget"/>. All that copies pages goes through this class, never through the lists of an array
/// or a dictionary nor the <see cref="PdfObjectStore"/>, so that no way through the document is left uncounted.
/// </summary>
internal sealed class CountedObjects(PdfObjectStore store, CopyBudget budget)
{
    // A stream that cannot be decoded may take long to tell so, and is not tried again.
    private readonly HashSet<PdfStream> _unreadable = new(ReferenceEqualityComparer.Instance);

    /// <summary>What going through the objects may cost.</summary>
    public CopyBudget Budget => budget;

    /// <summary>The objects, for what counts by itself before reading them.</summary>
    public PdfObjectStore Store => store;

    /// <summary>Follows references until a direct object (null for missing objects and cycles).</summary>
    public PdfObject? Resolve(PdfObject? value)
    {
        budget.Read(1);
        return store.Resolve(value);
    }

    /// <summary>A dictionary entry resolved.</summary>
    public PdfObject? Get(PdfDictionary? dictionary, string key) => dictionary is null ? null : Resolve(dictionary[key]);

    /// <summary>A dictionary entry resolved, null when it is something else.</summary>
    public T? Get<T>(PdfDictionary? dictionary, string key)
        where T : PdfObject => Get(dictionary, key) as T;

    /// <summary>All the items of an array, to go through them once.</summary>
    public IReadOnlyList<PdfObject> Items(PdfArray? array)
    {
        budget.Count(array?.Count ?? 0);
        return array?.Items ?? [];
    }

    /// <summary>All the entries of a dictionary, to go through them once.</summary>
    public IReadOnlyList<KeyValuePair<string, PdfObject>> Entries(PdfDictionary? dictionary)
    {
        budget.Count(dictionary?.Entries.Count ?? 0);
        return dictionary?.Entries ?? [];
    }

    /// <summary>The bytes of a stream as far as they can be read, null when they cannot; <paramref name="whole"/> is false when
    /// some are missing. What each of its filters gives is counted, and no filter gives more than what is left to count.</summary>
    public byte[]? Read(PdfStream stream, out bool whole)
    {
        whole = false;
        if (_unreadable.Contains(stream))
        {
            return null;
        }

        budget.Read(1 + stream.Data.LongLength);
        budget.Count((Get<PdfArray>(stream, "Filter")?.Count ?? 0) + (Get<PdfArray>(stream, "DecodeParms")?.Count ?? 0));
        var most = Math.Min(PdfFilters.MaxDecodedSize, budget.BytesLeft);
        var data = store.ReadBytes(stream, out whole, new DecodingLimit(most, budget.Read));
        if (budget.IsExceeded)
        {
            throw CopyBudget.Exceeded();
        }

        if (data is null)
        {
            _unreadable.Add(stream);
        }

        return data;
    }
}
