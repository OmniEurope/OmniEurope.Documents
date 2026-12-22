// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Forms;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;
using LyraEuropa.Documents.Pdf.Writing;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// Writes the pages of a redacted document with what they display and nothing else (<see cref="DisplayedObjects"/>):
/// the notes, fields and stamps seen on a page become drawings of the page. What the document has beside its pages is
/// not written, and is listed in the gaps by kind.
/// </summary>
internal sealed class DisplayedDocument
{
    // Hidden and NoView (ISO 32000-1 §12.5.3).
    private const int NotShown = 2 | 32;
    private readonly PdfDocument _document;
    private readonly RedactionPlan _plan;
    private readonly RedactionContext _context;
    private readonly DisplayedLayers _layers;
    private readonly DisplayedObjects _objects;

    public DisplayedDocument(PdfDocument document, RedactionPlan plan, RedactionContext context, PdfObjectTable table)
    {
        (_document, _plan, _context, _layers) = (document, plan, context, new DisplayedLayers(document.Store));
        _objects = new DisplayedObjects(context, table, _layers, new RedactionLosses(document.Store, context.Gaps)) { TextOf = plan.TextOf };
    }

    /// <summary>The pages, written under the page tree <paramref name="tree"/>.</summary>
    public IReadOnlyList<PdfObject> Write(PdfReference tree)
    {
        _objects.Losses.Document();
        var pages = _document.Pages.Select(page => (PdfObject)_objects.Table.Add(Page(page, tree))).ToList();
        _objects.Finish();
        return pages;
    }

    private PdfDictionary Page(PdfPage page, PdfReference tree)
    {
        _objects.Page = page.Number;
        _objects.Losses.Page(page);
        var copy = _plan[page];
        var content = new DisplayedContent(_objects, copy.Resources);
        var drawn = content.Write(copy.Content);
        var notes = _plan.Shown(page).Where(IsSeen).SelectMany(a => Note(content, a)).ToArray();
        var written = new PdfDictionary().SetName("Type", "Page").Set("Parent", tree);
        PdfObjectCopier.SetFrame(written, page, page.Rotation);
        written.Set("UserUnit", _objects.Get(page.Dictionary, "UserUnit") as PdfNumber).Set("Group", _objects.Group(page.Dictionary, copy.Resources));
        written.Set("Contents", _objects.Table.Add(RedactionContext.Compressed(RedactionPlan.Painted([.. "q\n"u8, .. drawn, .. "Q\n"u8, .. notes], _plan.Areas(page), _context.Fill))));
        return written.Set("Resources", content.Resources);
    }

    private bool IsSeen(PdfDictionary annotation) =>
        ((int)_document.Store.Number(annotation, "F") & NotShown) == 0 && _document.Store.Get(annotation, "Subtype") is not PdfName { Value: "Popup" } && !_layers.Hides(annotation["OC"]);

    private byte[] Note(DisplayedContent content, PdfDictionary annotation)
    {
        if (AnnotationAppearance.Normal(_document.Store, annotation) is not { } form)
        {
            // A link is seen by what the page draws; anything else without a drawing is drawn by some viewers only.
            if (_document.Store.Get(annotation, "Subtype") is not PdfName { Value: "Link" })
            {
                _context.Gaps.Add(RedactGapCodes.RedactUndrawnNotesRemoved, _objects.Page);
            }

            return [];
        }

        return AnnotationAppearance.Placement(_document.Store, form, annotation) is { } matrix ? content.Drawing(form, matrix) : [];
    }
}
