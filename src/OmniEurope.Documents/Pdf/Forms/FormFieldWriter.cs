// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using System.Text;
using OmniEurope.Documents.Pdf.Editing;
using OmniEurope.Documents.Pdf.Objects;
using OmniEurope.Documents.Pdf.Signing;

namespace OmniEurope.Documents.Pdf.Forms;

/// <summary>Changes the definition of a form as an incremental update: a field's format actions, a new signature field.</summary>
internal static class FormFieldWriter
{
    public static byte[] SetFormat(byte[] original, string fieldName, PdfFieldFormat format)
    {
        var document = PdfForm.OpenForUpdate(original);
        var store = document.Store;
        var field = FormTree.Collect(document).FirstOrDefault(f => f.Name == fieldName)
            ?? throw new ArgumentException($"The form has no field named '{fieldName}'.", nameof(fieldName));
        if (field.Kind is not (PdfFieldKind.Text or PdfFieldKind.ComboBox))
        {
            throw new ArgumentException($"Field '{fieldName}' is a {field.Kind}; only text and combo boxes take a format.", nameof(fieldName));
        }

        var update = new IncrementalUpdate(store);
        var actions = new PdfDictionary();
        foreach (var (key, value) in store.Get<PdfDictionary>(field.Dictionary, "AA")?.Entries.Where(e => e.Key is not ("F" or "K")) ?? [])
        {
            actions.Set(key, value);
        }

        if (FieldFormatScript.Scripts(format) is { } scripts)
        {
            actions.Set("F", JavaScript(scripts.Format)).Set("K", JavaScript(scripts.Keystroke));
        }

        update.Edit(field.Dictionary, field.Reference).Set("AA", actions.Entries.Any() ? actions : null);
        return PdfIncrementalWriter.Append(original, store, update.Objects.ToList());
    }

    public static byte[] AddSignatureField(byte[] original, string name, int pageNumber, PdfRectangle rectangle, string? tooltip)
    {
        var document = PdfForm.OpenForUpdate(original);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageNumber, document.PageCount);
        var store = document.Store;
        if (FormTree.Collect(document).Exists(f => f.Name == name || f.Name.StartsWith(name + ".", StringComparison.Ordinal)))
        {
            throw new ArgumentException($"The form already has a field named '{name}'.", nameof(name));
        }

        var page = document.GetPage(pageNumber);
        var table = new PdfObjectTable(store.NextObjectNumber);
        var update = new IncrementalUpdate(store);
        var widget = new PdfDictionary()
            .SetName("FT", "Sig").Set("T", PdfString.FromText(name))
            .SetName("Type", "Annot").SetName("Subtype", "Widget").Set("Rect", PdfArray.OfNumbers(rectangle.Left, rectangle.Bottom, rectangle.Right, rectangle.Top))
            .SetNumber("F", 4).Set("MK", new PdfDictionary().Set("BC", PdfArray.OfNumbers(0.5)))
            .Set("AP", new PdfDictionary().Set("N", table.Add(Box(rectangle.Right - rectangle.Left, rectangle.Top - rectangle.Bottom))))
            .Set("P", page.Reference ?? throw new NotSupportedException("The page is a direct object; the PDF cannot be updated incrementally."));
        if (!string.IsNullOrEmpty(tooltip))
        {
            widget.Set("TU", PdfString.FromText(tooltip));
        }

        var field = table.Add(widget);
        update.Edit(page.Dictionary, page.Reference).Set("Annots", new PdfArray([.. store.Get<PdfArray>(page.Dictionary, "Annots")?.Items ?? [], field]));
        SignatureField.UpdateForm(store, update, field, signed: false);
        return PdfIncrementalWriter.Append(original, store, [.. table.Objects.Select(o => (o.Number, 0, o.Value)), .. update.Objects]);
    }

    private static PdfDictionary JavaScript(string script) => new PdfDictionary().SetName("S", "JavaScript").Set("JS", PdfString.FromText(script));

    // The empty box's appearance: a grey frame inside the widget rectangle.
    private static PdfStream Box(double width, double height)
    {
        var content = string.Create(CultureInfo.InvariantCulture, $"0.5 G 1 w 0.5 0.5 {width - 1:0.###} {height - 1:0.###} re S");
        var stream = new PdfStream(Encoding.ASCII.GetBytes(content));
        stream.SetName("Type", "XObject").SetName("Subtype", "Form").Set("BBox", PdfArray.OfNumbers(0, 0, width, height)).Set("Resources", new PdfDictionary());
        return stream;
    }
}
