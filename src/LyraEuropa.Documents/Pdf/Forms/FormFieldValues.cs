// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Forms;

/// <summary>Opens a PDF that an incremental update will be appended to, refusing what such an update cannot carry.</summary>
internal static class UpdatablePdf
{
    public static PdfDocument Open(byte[] original)
    {
        var document = PdfDocument.Open(original);
        if (document.Store.IsEncrypted)
        {
            throw new NotSupportedException("Encrypted PDFs cannot be updated.");
        }

        if (document.Store.Repaired || document.Store.StartXref <= 0)
        {
            throw new NotSupportedException("The PDF's cross-reference information is damaged; it cannot be updated incrementally.");
        }

        return document;
    }
}

/// <summary>Reads the values a form field and its widgets declare: on states, choice options, texts.</summary>
internal static class FormFieldValues
{
    /// <summary>The state other than Off in a widget's normal (else down) appearances.</summary>
    public static string? OnState(PdfObjectStore store, PdfDictionary widget)
    {
        var appearances = store.Get<PdfDictionary>(widget, "AP");
        foreach (var key in new[] { "N", "D" })
        {
            if (store.Get(appearances, key) is PdfDictionary states and not PdfStream
                && states.Entries.Select(e => e.Key).FirstOrDefault(k => k != "Off") is { } state)
            {
                return state;
            }
        }

        return null;
    }

    /// <summary>The options of a choice field: single strings, or export and display pairs.</summary>
    public static List<PdfChoiceOption> Options(PdfObjectStore store, PdfDictionary field) =>
        (store.Get<PdfArray>(field, "Opt")?.Items ?? []).Select(store.Resolve).Select(item => item switch
        {
            PdfString text => new PdfChoiceOption(text.ToText(), text.ToText()),
            PdfArray { Count: >= 2 } pair => new PdfChoiceOption(Text(store, pair[0]) ?? string.Empty, Text(store, pair[1]) ?? string.Empty),
            _ => null,
        }).OfType<PdfChoiceOption>().ToList();

    public static string? Text(PdfObjectStore store, PdfObject? value) => store.Resolve(value) switch
    {
        PdfString text => text.ToText(),
        PdfName name => name.Value,
        _ => null,
    };
}
