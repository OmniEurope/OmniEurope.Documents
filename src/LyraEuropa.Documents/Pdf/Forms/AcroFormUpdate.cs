// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Forms;

/// <summary>Writes the interactive form dictionary of an incremental update: the fields it lists and its
/// signature flags.</summary>
internal static class AcroFormUpdate
{
    /// <summary>Adds a field to the form's <c>Fields</c> (when given) and, for a signature, sets <c>SigFlags</c> 3; a
    /// form that is a direct object of the catalog is rewritten.</summary>
    public static void UpdateForm(PdfObjectStore store, IncrementalUpdate update, PdfReference? field, bool signed)
    {
        var existing = FormTree.AcroForm(store);
        if (store.Catalog["AcroForm"] is PdfReference reference && existing is not null)
        {
            Extend(store, update.Edit(existing, reference), field, signed);
            return;
        }

        var form = Copy(existing);
        Extend(store, form, field, signed);
        update.Edit(store.Catalog, store.Trailer["Root"] as PdfReference).Set("AcroForm", form);
    }

    private static void Extend(PdfObjectStore store, PdfDictionary form, PdfReference? field, bool signed)
    {
        if (field is not null)
        {
            form.Set("Fields", new PdfArray([.. store.Get<PdfArray>(form, "Fields")?.Items ?? [], field]));
        }

        if (signed)
        {
            form.SetNumber("SigFlags", 3);
        }
    }

    private static PdfDictionary Copy(PdfDictionary? original)
    {
        var copy = new PdfDictionary();
        foreach (var (key, value) in original?.Entries ?? [])
        {
            copy.Set(key, value);
        }

        return copy;
    }
}
