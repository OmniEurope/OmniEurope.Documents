// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Fonts;

namespace LyraEuropa.Documents.Pdf.Writing;

/// <summary>
/// The document services a <see cref="PdfCanvas"/> draws with: text measure, font faces and embedding, images, the
/// archive (PDF/A) rules and the resource names. <see cref="PdfDocumentBuilder"/> provides them, so a canvas depends on
/// this contract and never on the builder that owns its pages.
/// </summary>
internal interface IPdfCanvasHost
{
    /// <summary>True when the document follows a PDF/A conformance level.</summary>
    bool IsArchive { get; }

    /// <summary>The prefix of every resource name of the document.</summary>
    string ResourcePrefix { get; }

    double MeasureText(string text, PdfFont font, double size, double characterSpacing);

    PdfFontMetrics Metrics(PdfFont font, double size);

    PdfImage AddImage(byte[] file);

    TrueTypeFont Face(PdfFont font, int codePoint);

    EmbeddedFont Embed(TrueTypeFont face);

    /// <summary>Counts one character left out because no font of the document can draw it.</summary>
    void CountOmittedCharacter();
}
