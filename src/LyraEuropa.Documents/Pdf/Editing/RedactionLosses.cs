// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// Says what a document has beside what its pages display, and so what its reader loses when only that is kept: one gap
/// for each kind of content, whatever it says.
/// </summary>
internal sealed class RedactionLosses(PdfObjectStore store, RedactionGaps gaps)
{
    private static readonly HashSet<string> FileAnnotations = new(StringComparer.Ordinal) { "FileAttachment", "Sound", "Movie", "Screen", "RichMedia", "3D", "Projection" };

    // Entries of the format that say nothing a reader would miss.
    private static readonly HashSet<string> Silent = new(StringComparer.Ordinal)
    {
        "Type", "Length", "Filter", "DecodeParms", "Name", "OC", "StructParent", "StructParents", "Tabs", "LastModified", "ID", "DL", "Parent", "Rotate", "BleedBox", "TrimBox", "ArtBox", "Dur", "Trans", "OPI", "Alternates", "Ref",
        "BoxColorInfo", "SeparationInfo", "PZ", "UserUnit", "ProcSet", "Measure", "PtData", "TemplateInstantiated", "OutputIntents", "HTO",
    };

    // The entries of a page, a form or an image that tell a kind of content.
    private static readonly Dictionary<string, GapCode> ByKey = new(StringComparer.Ordinal)
    {
        ["Metadata"] = RedactGapCodes.RedactInformationRemoved,
        ["AF"] = RedactGapCodes.RedactAttachedFilesRemoved,
        ["AA"] = RedactGapCodes.RedactScriptsRemoved,
        ["B"] = RedactGapCodes.RedactPageNamesRemoved,
        ["PresSteps"] = RedactGapCodes.RedactScriptsRemoved,
        ["VP"] = RedactGapCodes.RedactApplicationDataRemoved,
        ["PieceInfo"] = RedactGapCodes.RedactApplicationDataRemoved,
        ["Thumb"] = RedactGapCodes.RedactApplicationDataRemoved,
    };

    public void Add(GapCode code) => gaps.Add(code);

    public void Add(GapCode code, int page) => gaps.Add(code, page);

    /// <summary>Notes the entries of a drawing that are not in the <paramref name="kept"/> ones.</summary>
    public void Entries(PdfDictionary dictionary, params ReadOnlySpan<string> kept)
    {
        foreach (var (key, _) in dictionary.Entries)
        {
            if (!kept.Contains(key) && !Silent.Contains(key))
            {
                Add(ByKey.GetValueOrDefault(key, RedactGapCodes.RedactApplicationDataRemoved));
            }
        }
    }

    /// <summary>Notes the properties of marked content: replacement texts, or data of an application.</summary>
    public void Mark(PdfDictionary properties)
    {
        if (properties.Entries.Any(e => e.Key is "ActualText" or "Alt" or "E" or "Lang"))
        {
            Add(RedactGapCodes.RedactAccessibilityRemoved);
        }
        else if (properties.Entries.Any(e => e.Key is "Metadata" || store.Resolve(e.Value) is PdfString))
        {
            Add(RedactGapCodes.RedactApplicationDataRemoved);
        }
    }

    /// <summary>Notes what the document has as a whole.</summary>
    public void Document()
    {
        var catalog = store.Catalog;
        void When(bool has, GapCode code)
        {
            if (has)
            {
                Add(code);
            }
        }

        bool Has(PdfDictionary? owner, params ReadOnlySpan<string> keys)
        {
            foreach (var key in keys)
            {
                if (store.Get(owner, key) is not (null or PdfNull))
                {
                    return true;
                }
            }

            return false;
        }

        var (names, form) = (store.Get<PdfDictionary>(catalog, "Names"), store.Get<PdfDictionary>(catalog, "AcroForm"));
        When(Has(catalog, "Metadata") || store.Get<PdfDictionary>(store.Trailer, "Info") is { Entries.Count: > 0 }, RedactGapCodes.RedactInformationRemoved);
        When(Has(catalog, "Outlines"), RedactGapCodes.RedactBookmarksRemoved);
        When(Has(catalog, "Dests", "PageLabels", "Threads") || Has(names, "Dests"), RedactGapCodes.RedactPageNamesRemoved);
        When(Has(catalog, "StructTreeRoot", "MarkInfo", "Lang"), RedactGapCodes.RedactAccessibilityRemoved);
        When(Has(catalog, "OCProperties"), RedactGapCodes.RedactLayersRemoved);
        When(Has(catalog, "AF", "Collection") || Has(names, "EmbeddedFiles"), RedactGapCodes.RedactAttachedFilesRemoved);
        When(Has(catalog, "AA") || Has(names, "JavaScript") || store.Get(store.Get<PdfDictionary>(catalog, "OpenAction"), "S") is PdfName { Value: not "GoTo" }, RedactGapCodes.RedactScriptsRemoved);
        When(Has(catalog, "PieceInfo"), RedactGapCodes.RedactApplicationDataRemoved);
        When(store.Get<PdfArray>(form, "Fields") is { Count: > 0 } || Has(form, "XFA"), RedactGapCodes.RedactFormFieldsRemoved);
        When(Has(catalog, "Perms") || store.Number(form, "SigFlags") != 0, RedactGapCodes.RedactSignaturesRemoved);
        When(HasUnused(), RedactGapCodes.RedactUnusedContentRemoved);
    }

    /// <summary>Notes what a page has beside its content.</summary>
    public void Page(PdfPage page)
    {
        Entries(page.Dictionary, "MediaBox", "CropBox", "Resources", "Contents", "Group", "Annots");
        foreach (var annotation in (store.Get<PdfArray>(page.Dictionary, "Annots")?.Items ?? []).Select(store.Resolve).OfType<PdfDictionary>())
        {
            Annotation(annotation);
        }
    }

    private void Annotation(PdfDictionary annotation)
    {
        var kind = (store.Get(annotation, "Subtype") as PdfName)?.Value ?? string.Empty;
        var type = store.Get(annotation, "FT") ?? store.Get(store.Get<PdfDictionary>(annotation, "Parent"), "FT");
        Add(kind switch
        {
            "Link" => RedactGapCodes.RedactLinksRemoved,
            "Widget" when type is PdfName { Value: "Sig" } => RedactGapCodes.RedactSignaturesRemoved,
            "Widget" => RedactGapCodes.RedactFormFieldsRemoved,
            _ when FileAnnotations.Contains(kind) => RedactGapCodes.RedactAttachedFilesRemoved,
            _ => RedactGapCodes.RedactNotesRemoved,
        });
        if (annotation.ContainsKey("AA") || store.Get(store.Get<PdfDictionary>(annotation, "A"), "S") is PdfName { Value: "JavaScript" or "Launch" or "SubmitForm" })
        {
            Add(RedactGapCodes.RedactScriptsRemoved);
        }
    }

    // Older versions of the file, or objects nothing leads to.
    private bool HasUnused()
    {
        if (store.Trailer.ContainsKey("Prev"))
        {
            return true;
        }

        var reached = new HashSet<int>();
        var pending = new Stack<PdfObject>([store.Trailer]);
        while (pending.TryPop(out var value))
        {
            switch (value)
            {
                case PdfReference reference when reached.Add(reference.Number) && store.Resolve(reference) is { } target:
                    pending.Push(target);
                    break;
                case PdfArray array:
                    Push(pending, array.Items);
                    break;
                case PdfDictionary dictionary:
                    Push(pending, dictionary.Entries.Select(e => e.Value));
                    break;
            }
        }

        return store.ObjectNumbers.Any(n => !reached.Contains(n) && IsContent(store.Resolve(new PdfReference(n, 0))));
    }

    private static void Push(Stack<PdfObject> pending, IEnumerable<PdfObject> values)
    {
        foreach (var value in values.Where(v => v is PdfReference or PdfArray or PdfDictionary))
        {
            pending.Push(value);
        }
    }

    // The objects that hold others and the table of the file are no content.
    private bool IsContent(PdfObject? value) => value is not (null or PdfNull) && !(value is PdfStream stream && store.Get(stream, "Type") is PdfName { Value: "ObjStm" or "XRef" });
}
