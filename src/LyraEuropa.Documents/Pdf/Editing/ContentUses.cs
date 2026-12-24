// SPDX-License-Identifier: EUPL-1.2
using System.Runtime.CompilerServices;
using LyraEuropa.Documents.Pdf.Objects;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>What the contents of a document use, each read once for all the parts copied out of it. A <see cref="ContentUse"/>
/// says what a content names, never what it was drawn with, and does not change: no part can tell what another one read.</summary>
internal sealed class ContentUses(CountedObjects objects)
{
    private readonly Dictionary<PdfObject, ContentUse> _pages = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IReadOnlyList<PdfStream>, ContentUse> _sequences = new(new SameStreams());
    private readonly Dictionary<PdfStream, ContentPart?> _parts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfStream, ContentUse> _streams = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfDictionary, Type3Names> _fonts = new(ReferenceEqualityComparer.Instance);

    /// <summary>What copying pages with these contents may cost.</summary>
    public CopyBudget Budget => objects.Budget;

    /// <summary>What the content of a page uses. Pages may share their content, or list the same streams each in an array of
    /// its own.</summary>
    public ContentUse Of(PdfPage page)
    {
        var contents = objects.Get(page.Dictionary, "Contents") ?? page.Dictionary;
        if (!_pages.TryGetValue(contents, out var use))
        {
            List<PdfStream> streams = contents is PdfStream single && single != page.Dictionary ? [single] : [.. objects.Items(contents as PdfArray).Select(objects.Resolve).OfType<PdfStream>()];
            use = _pages[contents] = _sequences.TryGetValue(streams, out var same) ? same : _sequences[streams] = Read(streams);
        }

        return use;
    }

    // Pages may join streams they share to their own. A stream that makes sense only with the next ones is read with them, again
    // for each page: an operator, a string or an array starts in one and ends in another.
    private ContentUse Read(List<PdfStream> streams)
    {
        if (streams is [var single])
        {
            return Of(single);
        }

        var parts = streams.Select(PartOf).TakeWhile(part => part is { IsSeparate: true }).OfType<ContentPart>().ToList();
        if (parts.Count == streams.Count)
        {
            return ContentUse.Of(parts, objects);
        }

        using var joined = new MemoryStream();
        foreach (var stream in streams)
        {
            if (objects.Read(stream, out var whole) is not { } data || !whole)
            {
                return ContentUse.Everything;
            }

            joined.Write(data);
            joined.WriteByte((byte)'\n');
        }

        return ContentUse.Of(joined.ToArray(), objects);
    }

    /// <summary>What a form, a pattern, a glyph or an appearance uses.</summary>
    public ContentUse Of(PdfStream content) =>
        _streams.TryGetValue(content, out var use) ? use : _streams[content] = PartOf(content) is { } part ? ContentUse.Of([part], objects) : ContentUse.Everything;

    private ContentPart? PartOf(PdfStream content) =>
        _parts.TryGetValue(content, out var known) ? known : _parts[content] = objects.Read(content, out var whole) is { } data && whole ? ContentPart.Read(data, objects) : null;

    /// <summary>The drawings of a Type 3 font.</summary>
    public Type3Names Type3(PdfDictionary font) => _fonts.TryGetValue(font, out var known) ? known : _fonts[font] = new Type3Names(objects, font);

    /// <summary>Compares lists of streams, each stream by identity.</summary>
    private sealed class SameStreams : IEqualityComparer<IReadOnlyList<PdfStream>>
    {
        public bool Equals(IReadOnlyList<PdfStream>? x, IReadOnlyList<PdfStream>? y) => x is not null && y is not null && x.SequenceEqual(y, ReferenceEqualityComparer.Instance);

        public int GetHashCode(IReadOnlyList<PdfStream> streams)
        {
            var hash = default(HashCode);
            foreach (var stream in streams)
            {
                hash.Add(RuntimeHelpers.GetHashCode(stream));
            }

            return hash.ToHashCode();
        }
    }
}
