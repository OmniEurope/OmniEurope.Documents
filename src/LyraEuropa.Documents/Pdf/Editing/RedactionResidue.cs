// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using System.Xml;
using System.Xml.Linq;
using LyraEuropa.Documents.Internal;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;
using LyraEuropa.Documents.Pdf.Writing;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// Reads every object about to be written, whatever led to it, for removed text that is not drawn: metadata that
/// carries it is dropped, and what stays with it (a note, a link, a field, a script) is reported, as are embedded
/// files and media, which are not read.
/// </summary>
internal sealed class RedactionResidue(PdfObjectStore store, PdfObjectTable table, RemovedText removed, GapSet gaps)
{
    private const int MaxDepth = 64;

    // Strings that are not text: dates, identifiers, languages, font selections and signature data.
    private static readonly HashSet<string> NotText = new(StringComparer.Ordinal) { "M", "CreationDate", "ModDate", "ID", "Lang", "DA", "Cert", "ByteRange", "CIDSystemInfo", "CheckSum" };

    // Entries whose text may be stored in a stream.
    private static readonly HashSet<string> TextStreams = new(StringComparer.Ordinal) { "JS", "RC", "RV", "V", "DV", "Metadata" };

    private static readonly HashSet<string> Media = new(StringComparer.Ordinal) { "Sound", "Movie", "Screen", "RichMedia", "3D" };

    /// <summary>The information of the document without the entries that carry removed text.</summary>
    public PdfInformation Clean(PdfInformation information)
    {
        string? Kept(string? value)
        {
            if (value is null || !removed.IsIn(value))
            {
                return value;
            }

            gaps.Add(DocumentGap.Of(RedactGapCodes.RedactMetadataRemoved));
            return null;
        }

        return information with
        {
            Title = Kept(information.Title),
            Author = Kept(information.Author),
            Subject = Kept(information.Subject),
            Keywords = Kept(information.Keywords),
            Creator = Kept(information.Creator),
            Producer = Kept(information.Producer),
        };
    }

    /// <summary>Reports the texts that carry removed text and stay.</summary>
    public void Report(IEnumerable<string> texts)
    {
        if (texts.Any(removed.IsIn))
        {
            gaps.Add(DocumentGap.Of(RedactGapCodes.RedactTextRemainsElsewhere));
        }
    }

    /// <summary>Reads the objects of the table, dropping the metadata streams that carry removed text or cannot be decoded.</summary>
    public void Scan()
    {
        foreach (var (number, value) in table.Objects.ToList())
        {
            if (value is PdfStream stream && IsMetadata(stream))
            {
                if (Metadata(stream) is not { } texts || texts.Any(removed.IsIn))
                {
                    table.Set(new PdfReference(number, 0), PdfNull.Instance);
                    gaps.Add(DocumentGap.Of(RedactGapCodes.RedactMetadataRemoved));
                }
            }
            else
            {
                Scan(value, 0);
            }
        }
    }

    private static bool Is(PdfDictionary dictionary, string key, params ReadOnlySpan<string> names) => dictionary[key] is PdfName name && names.Contains(name.Value);

    private static bool IsMetadata(PdfStream stream) => Is(stream, "Type", "Metadata");

    private void Unreadable() => gaps.Add(DocumentGap.Of(RedactGapCodes.RedactUnreadableContentKept));

    private void Scan(PdfObject value, int depth)
    {
        if (depth > MaxDepth)
        {
            Unreadable();
            return;
        }

        switch (value)
        {
            case PdfString text:
                Report([text.ToText()]);
                break;
            case PdfArray array when array.Items.FirstOrDefault() is not PdfName { Value: "Indexed" }:
                array.Items.ForEach(item => Scan(item, depth + 1));
                break;
            case PdfDictionary dictionary:
                ScanEntries(dictionary, depth);
                break;
        }
    }

    private void ScanEntries(PdfDictionary dictionary, int depth)
    {
        if (dictionary.ContainsKey("EF") || Is(dictionary, "Type", "EmbeddedFile", "Sound") || dictionary["Subtype"] is PdfName subtype && Media.Contains(subtype.Value))
        {
            gaps.Add(DocumentGap.Of(RedactGapCodes.RedactEmbeddedFilesKept));
        }

        if (Is(dictionary, "Type", "Font", "FontDescriptor"))
        {
            // A code can stand for a whole word in the map from codes to text.
            if (Resolve(dictionary["ToUnicode"]) is PdfStream map)
            {
                Report(Mapped(map).Where(text => text.Length > 1));
            }

            return;
        }

        var signature = Is(dictionary, "Type", "Sig", "DocTimeStamp");
        foreach (var (key, entry) in dictionary.Entries.Where(e => !NotText.Contains(e.Key) && !(signature && e.Key == "Contents")))
        {
            Scan(entry, depth + 1);
            if (TextStreams.Contains(key) && Resolve(entry) is PdfStream stream && !IsMetadata(stream))
            {
                ScanText(stream);
            }
        }
    }

    private void ScanText(PdfStream stream)
    {
        if (Decoded(stream) is { } text)
        {
            Report([new PdfString(text).ToText()]);
        }
        else
        {
            Unreadable();
        }
    }

    private PdfObject? Resolve(PdfObject? value) => value is PdfReference reference ? table.Get(reference) : value;

    // The texts of an XMP packet: its elements and attributes; a packet that cannot be read is searched as it is.
    private List<string>? Metadata(PdfStream stream)
    {
        if (Decoded(stream) is not { } data)
        {
            return null;
        }

        try
        {
            using var input = new MemoryStream(data);
            using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return XDocument.Load(reader).Descendants()
                .SelectMany(e => e.Attributes().Where(a => !a.IsNamespaceDeclaration).Select(a => a.Value).Append(e.HasElements ? string.Concat(e.Nodes().OfType<XText>()) : e.Value)).ToList();
        }
        catch (XmlException)
        {
            return [Encoding.UTF8.GetString(data), Encoding.BigEndianUnicode.GetString(data)];
        }
    }

    private IEnumerable<string> Mapped(PdfStream map)
    {
        if (Decoded(map) is { } data)
        {
            return PdfCMap.Parse(data).Texts;
        }

        Unreadable();
        return [];
    }

    // The objects are already numbered for the output: the filters are looked up there, not in the source.
    private byte[]? Decoded(PdfStream stream)
    {
        try
        {
            var direct = new PdfStream(stream.Data);
            direct.Set("Filter", Resolve(stream["Filter"])).Set("DecodeParms", Resolve(stream["DecodeParms"]));
            return store.DecodeBytes(direct);
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException)
        {
            return null;
        }
    }
}
