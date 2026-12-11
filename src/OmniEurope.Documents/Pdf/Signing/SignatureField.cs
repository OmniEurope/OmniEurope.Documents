// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using OmniEurope.Documents.Pdf.Forms;
using OmniEurope.Documents.Pdf.Objects;
using OmniEurope.Documents.Pdf.Reading;

namespace OmniEurope.Documents.Pdf.Signing;

/// <summary>
/// The objects a signature adds (ISO 32000-1 §12.7.4.5, §12.8.1): the signature dictionary with its placeholders and,
/// unless an empty signature field of the form is named, a signature field merged with an invisible, printable and
/// locked widget on the first page, with the page's annotation list and the form's field list; the form gets
/// <c>SigFlags</c> 3 (signatures exist, append only).
/// </summary>
internal static class SignatureField
{
    /// <summary>The byte range written first, as wide as any final one; the signer overwrites it in place.</summary>
    public const string ByteRangePlaceholder = "[0 9999999999 9999999999 9999999999]";

    public static List<(int Number, int Generation, PdfObject Value)> Prepare(PdfDocument document, PdfSignatureOptions options)
    {
        var store = document.Store;
        var table = new PdfObjectTable(store.NextObjectNumber);
        var update = new IncrementalUpdate(store);
        var signature = table.Add(Signature(options));
        if (options.FieldName is { } name)
        {
            var empty = EmptyField(document, name);
            update.Edit(empty.Dictionary, empty.Reference).Set("V", signature);
            UpdateForm(store, update, null, signed: true);
        }
        else
        {
            AddInvisibleField(document, table, update, signature);
        }

        return [.. table.Objects.Select(o => (o.Number, 0, o.Value)), .. update.Objects];
    }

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

    private static PdfDictionary Signature(PdfSignatureOptions options)
    {
        var signature = new PdfDictionary()
            .SetName("Type", "Sig")
            .SetName("Filter", "Adobe.PPKLite")
            .SetName("SubFilter", "ETSI.CAdES.detached")
            .Set("ByteRange", PdfArray.OfNumbers(0, 9999999999, 9999999999, 9999999999))
            .Set("Contents", new PdfString(new byte[options.ReservedSize], hex: true))
            .Set("M", PdfString.FromText(Date(options.SigningTime ?? DateTimeOffset.Now)));
        Text(signature, "Name", options.Name);
        Text(signature, "Reason", options.Reason);
        Text(signature, "Location", options.Location);
        Text(signature, "ContactInfo", options.ContactInfo);
        return signature;
    }

    // The named signature field of the form, which must not be signed yet.
    private static FormFieldNode EmptyField(PdfDocument document, string name)
    {
        var field = FormTree.Collect(document).FirstOrDefault(f => f.Name == name && f.Kind == PdfFieldKind.Signature)
            ?? throw new ArgumentException($"The form has no signature field named '{name}'.", "options");
        return document.Store.Resolve(field.Value) is PdfDictionary
            ? throw new ArgumentException($"The signature field '{name}' is already signed.", "options")
            : field;
    }

    private static void AddInvisibleField(PdfDocument document, PdfObjectTable table, IncrementalUpdate update, PdfReference signature)
    {
        var store = document.Store;
        var page = document.Pages.FirstOrDefault() ?? throw new NotSupportedException("The PDF has no page to hold a signature field.");
        var names = FormTree.Collect(document).Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        var name = Enumerable.Range(1, names.Count + 1).Select(i => "Signature" + i.ToString(CultureInfo.InvariantCulture)).First(n => !names.Contains(n));
        var field = table.Add(new PdfDictionary()
            .SetName("FT", "Sig").Set("T", PdfString.FromText(name)).Set("V", signature)
            .SetName("Type", "Annot").SetName("Subtype", "Widget").Set("Rect", PdfArray.OfNumbers(0, 0, 0, 0)).SetNumber("F", 132)
            .Set("P", page.Reference ?? throw new NotSupportedException("The first page is a direct object; the PDF cannot be updated incrementally.")));
        update.Edit(page.Dictionary, page.Reference).Set("Annots", new PdfArray([.. store.Get<PdfArray>(page.Dictionary, "Annots")?.Items ?? [], field]));
        UpdateForm(store, update, field, signed: true);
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

    private static void Text(PdfDictionary dictionary, string key, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            dictionary.Set(key, PdfString.FromText(value));
        }
    }

    private static string Date(DateTimeOffset date)
    {
        var offset = date.Offset;
        var sign = offset < TimeSpan.Zero ? '-' : '+';
        return string.Create(CultureInfo.InvariantCulture, $"D:{date:yyyyMMddHHmmss}{sign}{Math.Abs(offset.Hours):00}'{Math.Abs(offset.Minutes):00}'");
    }
}
