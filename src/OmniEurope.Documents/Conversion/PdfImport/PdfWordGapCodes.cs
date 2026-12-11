// SPDX-License-Identifier: EUPL-1.2
namespace OmniEurope.Documents.Conversion.PdfImport;

/// <summary>The codes of the gaps the PDF to Word conversion reports; each is a key of
/// <c>Resources/GapMessages.resx</c>.</summary>
internal static class PdfWordGapCodes
{
    public static readonly GapCode PdfToWordScannedPage = new(nameof(PdfToWordScannedPage));
    public static readonly GapCode PdfToWordRecognizedPage = new(nameof(PdfToWordRecognizedPage));
    public static readonly GapCode PdfToWordImageUnreadable = new(nameof(PdfToWordImageUnreadable));
}
