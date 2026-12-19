// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Pdf.Writing;

/// <summary>
/// The position a table is painted at in a flow of pages: the current page and line, the column, the bottom of the
/// page and the page breaks. <see cref="PdfFlowLayout"/> provides it, so the table painter depends on this contract and
/// never on the layout that calls it.
/// </summary>
internal interface IPdfFlowCursor
{
    PdfDocumentBuilder Document { get; }

    PdfCanvas Page { get; }

    double Y { get; set; }

    double Left { get; }

    double ContentWidth { get; }

    double Bottom { get; }

    PdfCanvas NewPage();

    void EnsureSpace(double height);
}
