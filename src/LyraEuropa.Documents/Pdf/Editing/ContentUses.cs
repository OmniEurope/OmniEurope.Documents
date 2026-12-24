// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>What the contents of a document use, each read once for all the parts copied out of it. A <see cref="ContentUse"/>
/// says what a content names, never what it was drawn with, and does not change: no part can tell what another one read.</summary>
internal sealed class ContentUses(PdfObjectStore store)
{
    private readonly Dictionary<PdfObject, ContentUse> _pages = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfStream, ContentUse> _streams = new(ReferenceEqualityComparer.Instance);

    /// <summary>What the content of a page uses. Pages may share their content.</summary>
    public ContentUse Of(PdfPage page)
    {
        var contents = store.Get(page.Dictionary, "Contents") ?? page.Dictionary;
        if (!_pages.TryGetValue(contents, out var use))
        {
            var (content, _, unreadable, whole) = page.ReadContents();
            use = _pages[contents] = whole && unreadable == 0 ? ContentUse.Of(content) : ContentUse.Everything;
        }

        return use;
    }

    /// <summary>What a form, a pattern, a glyph or an appearance uses.</summary>
    public ContentUse Of(PdfStream content)
    {
        if (!_streams.TryGetValue(content, out var use))
        {
            use = _streams[content] = store.ReadBytes(content, out var whole) is { } data && whole ? ContentUse.Of(data) : ContentUse.Everything;
        }

        return use;
    }
}
