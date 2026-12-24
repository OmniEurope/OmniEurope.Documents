// SPDX-License-Identifier: EUPL-1.2
using System.Runtime.CompilerServices;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>What the contents of a document use, each read once for all the parts copied out of it. A <see cref="ContentUse"/>
/// says what a content names, never what it was drawn with, and does not change: no part can tell what another one read.</summary>
internal sealed class ContentUses(PdfObjectStore store, CopyBudget budget)
{
    private readonly Dictionary<PdfObject, ContentUse> _pages = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<IReadOnlyList<PdfStream>, ContentUse> _sequences = new(new SameStreams());
    private readonly HashSet<PdfStream> _joined = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfStream, ContentUse> _streams = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfDictionary, Type3Names> _fonts = new(ReferenceEqualityComparer.Instance);

    /// <summary>What copying pages with these contents may cost.</summary>
    public CopyBudget Budget => budget;

    /// <summary>What the content of a page uses. Pages may share their content, or list the same streams each in an array of
    /// its own.</summary>
    public ContentUse Of(PdfPage page)
    {
        var contents = store.Get(page.Dictionary, "Contents") ?? page.Dictionary;
        if (!_pages.TryGetValue(contents, out var use))
        {
            var streams = page.ContentStreams();
            use = _pages[contents] = _sequences.TryGetValue(streams, out var same) ? same : _sequences[streams] = Read(page);
        }

        return use;
    }

    // Streams make sense only joined: one that pages join with others of their own is read again with each, which is counted.
    private ContentUse Read(PdfPage page)
    {
        var (content, _, unreadable, whole) = page.ReadContents((stream, length) =>
        {
            if (!_joined.Add(stream))
            {
                budget.Read(Math.Max(length, stream.Data.Length));
            }
        });
        return whole && unreadable == 0 ? ContentUse.Of(content, store) : ContentUse.Everything;
    }

    /// <summary>What a form, a pattern, a glyph or an appearance uses.</summary>
    public ContentUse Of(PdfStream content)
    {
        if (!_streams.TryGetValue(content, out var use))
        {
            use = _streams[content] = store.ReadBytes(content, out var whole) is { } data && whole ? ContentUse.Of(data, store) : ContentUse.Everything;
        }

        return use;
    }

    /// <summary>The drawings of a Type 3 font.</summary>
    public Type3Names Type3(PdfDictionary font) => _fonts.TryGetValue(font, out var known) ? known : _fonts[font] = new Type3Names(store, font, budget);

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
