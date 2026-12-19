// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Writing;

namespace LyraEuropa.Documents.Conversion;

/// <summary>
/// The document information a conversion writes (Info dictionary, and XMP under PDF/A, both from the same values):
/// each entry the caller gives wins, an entry left null takes the source document's own value, an empty string leaves
/// the entry out. The creator defaults to the library's name; the producer is written as the caller gives it, the
/// library's name otherwise; the dates are only the caller's (none by default, so equal documents stay byte-identical).
/// </summary>
internal static class ConversionInformation
{
    public static void Apply(PdfDocumentBuilder builder, PdfInformation? given, PdfInformation own)
    {
        builder.Title = given?.Title ?? own.Title;
        builder.Author = given?.Author ?? own.Author;
        builder.Subject = given?.Subject ?? own.Subject;
        builder.Keywords = given?.Keywords ?? own.Keywords;
        builder.Creator = given?.Creator ?? "LyraEuropa.Documents";
        builder.Producer = given?.Producer;
        builder.CreationDate = given?.CreationDate;
        builder.ModificationDate = given?.ModificationDate;
    }
}
