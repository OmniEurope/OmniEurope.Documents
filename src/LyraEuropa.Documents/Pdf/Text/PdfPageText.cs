// SPDX-License-Identifier: EUPL-1.2
using System.Runtime.CompilerServices;

namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>
/// The text and images of a <see cref="PdfPage"/>. They are read from the page's content stream on first use and
/// kept for the life of the page. They live in this namespace, beside the extraction code, so the page model does
/// not depend on the text layer built on top of it.
/// </summary>
public static class PdfPageText
{
    private static readonly ConditionalWeakTable<PdfPage, IReadOnlyList<PdfLetter>> LetterCache = [];
    private static readonly ConditionalWeakTable<PdfPage, IReadOnlyList<PdfPageImage>> ImageCache = [];

    extension(PdfPage page)
    {
        /// <summary>Every glyph drawn on the page, in drawing order, with its Unicode text and position (user
        /// space, unrotated). Invisible text (render mode 3, such as an OCR layer) is included.</summary>
        public IReadOnlyList<PdfLetter> Letters => LetterCache.GetValue(page, static p => TextExtractor.Extract(p));

        /// <summary>The images drawn on the page with where they are placed.</summary>
        public IReadOnlyList<PdfPageImage> Images => ImageCache.GetValue(page, static p => PageImages.Collect(p));

        /// <summary>The page text in a simple reading order: lines from top to bottom, letters left to right,
        /// spaces where glyphs are far apart. For multi-column layout use the layout analysis.</summary>
        public string Text => SimpleTextOrder.Build(page.Letters);
    }
}
