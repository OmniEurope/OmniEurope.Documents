// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>What a stream of a PDF holds, for who looks for text in it.</summary>
internal enum RedactionStreamKind
{
    /// <summary>Nothing tells: a stream under an entry of no known meaning.</summary>
    Unknown,

    /// <summary>Drawing operators: a form, a pattern, a glyph, an appearance.</summary>
    Content,

    /// <summary>A text: a script, a rich text, the value of a field.</summary>
    Text,

    /// <summary>An XMP packet.</summary>
    Metadata,

    /// <summary>The map from codes to text of a font.</summary>
    CharacterMap,

    /// <summary>A file or a medium.</summary>
    Embedded,

    /// <summary>Data that is no text: pixels, a font, colours, a function; or the content of a page, read before.</summary>
    Data,
}

/// <summary>Tells the kind of a stream by what it says of itself, then by the entry that leads to it: one of the entries
/// below, the name of a colour space for what is in its array, <c>AP</c> or <c>CharProcs</c> for all that they hold.</summary>
internal static class RedactionStreams
{
    private static readonly Dictionary<string, RedactionStreamKind> ByKey = new(StringComparer.Ordinal)
    {
        ["Metadata"] = RedactionStreamKind.Metadata,
        ["ToUnicode"] = RedactionStreamKind.CharacterMap,
        ["JS"] = RedactionStreamKind.Text,
        ["RC"] = RedactionStreamKind.Text,
        ["RV"] = RedactionStreamKind.Text,
        ["V"] = RedactionStreamKind.Text,
        ["DV"] = RedactionStreamKind.Text,
        ["OnInstantiate"] = RedactionStreamKind.Text,
        ["FontFile"] = RedactionStreamKind.Data,
        ["FontFile2"] = RedactionStreamKind.Data,
        ["FontFile3"] = RedactionStreamKind.Data,
        ["CIDToGIDMap"] = RedactionStreamKind.Data,
        ["CIDSet"] = RedactionStreamKind.Data,
        ["Encoding"] = RedactionStreamKind.Data,
        ["UseCMap"] = RedactionStreamKind.Data,
        ["JBIG2Globals"] = RedactionStreamKind.Data,
        ["DestOutputProfile"] = RedactionStreamKind.Data,
        ["Thumb"] = RedactionStreamKind.Data,
        ["SMask"] = RedactionStreamKind.Data,
        ["Mask"] = RedactionStreamKind.Data,
        ["ICCBased"] = RedactionStreamKind.Data,
        ["Indexed"] = RedactionStreamKind.Data,
        ["CharProcs"] = RedactionStreamKind.Content,
        ["AP"] = RedactionStreamKind.Content,
        ["Sound"] = RedactionStreamKind.Embedded,
        ["UF"] = RedactionStreamKind.Embedded,
        ["F"] = RedactionStreamKind.Embedded,
    };

    private static readonly Dictionary<string, RedactionStreamKind> BySubtype = new(StringComparer.Ordinal)
    {
        ["XML"] = RedactionStreamKind.Metadata,
        ["Form"] = RedactionStreamKind.Content,
        ["Image"] = RedactionStreamKind.Data,
        ["U3D"] = RedactionStreamKind.Embedded,
        ["PRC"] = RedactionStreamKind.Embedded,
    };

    // Entries only the streams of one kind have.
    private static readonly string[] DataEntries = ["FunctionType", "ShadingType", "HalftoneType"];

    public static RedactionStreamKind KindOf(PdfStream stream, string key, PdfDictionary? owner, Func<PdfObject?, PdfObject?> resolve)
    {
        var type = (resolve(stream["Type"]) as PdfName)?.Value;
        if (type is "Metadata")
        {
            return RedactionStreamKind.Metadata;
        }

        if (type is "EmbeddedFile" or "Sound" or "3D")
        {
            return RedactionStreamKind.Embedded;
        }

        if (resolve(stream["Subtype"]) is PdfName subtype && BySubtype.TryGetValue(subtype.Value, out var known))
        {
            return known;
        }

        if (PdfNumber.ValueOf(resolve(stream["PatternType"])) == 1)
        {
            return RedactionStreamKind.Content;
        }

        if (DataEntries.Any(stream.ContainsKey))
        {
            return RedactionStreamKind.Data;
        }

        return owner is not null && key == "Contents" && owner["Type"] is PdfName { Value: "Page" } ? RedactionStreamKind.Data : ByKey.GetValueOrDefault(key);
    }
}
