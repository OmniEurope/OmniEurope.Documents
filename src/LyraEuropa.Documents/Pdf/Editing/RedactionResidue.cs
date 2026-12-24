// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using System.Xml;
using System.Xml.Linq;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;
using LyraEuropa.Documents.Pdf.Writing;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// Reads every object about to be written, whatever led to it, for removed text that is not drawn: metadata that
/// carries it is dropped, and what stays with it (a note, a link, a field, a script, a comment of a drawing) is
/// reported, as is what is not read: embedded files, media, and streams of a kind nothing tells. An object is said to
/// be on the page that draws it (<paramref name="drawnOn"/>), else on the first that leads to it.
/// </summary>
internal sealed class RedactionResidue(PdfObjectStore store, PdfObjectTable table, RedactionContext context, IReadOnlyDictionary<int, int> drawnOn)
{
    // Entries that hold no text: signature and check data, the character sets and family names of fonts.
    private static readonly HashSet<string> NotText = new(StringComparer.Ordinal) { "Cert", "ByteRange", "CIDSystemInfo", "CheckSum", "CharSet", "FontFamily" };

    // Strings of a form of their own (a language, a font selection, an identifier, the table of an indexed colour space), where only
    // a whole word is no coincidence.
    private static readonly HashSet<string> Coded = new(StringComparer.Ordinal) { "Lang", "DA", "ID", "Indexed" };

    private static readonly HashSet<string> Dates = new(StringComparer.Ordinal) { "M", "CreationDate", "ModDate" };

    // Entries whose names are chosen by who made the document.
    private static readonly HashSet<string> Named = new(StringComparer.Ordinal) { "Dest", "D", "SD", "V", "DV", "AS", "Name", "Separation", "DeviceN" };

    private static readonly HashSet<string> Media = new(StringComparer.Ordinal) { "Sound", "Movie", "Screen", "RichMedia", "3D" };

    /// <summary>How many letters of words the maps from codes to text of a document may have checked together: those of sixty fonts
    /// that give a character of two to each of their 65,536 codes, the most a font has.</summary>
    internal const long MaxLetters = 8 << 20;

    private long _letters;

    private readonly HashSet<int> _visited = [];
    private readonly Stack<Item> _pending = new();

    // Dictionaries whose entries have names of their own: what they hold is known by the key of the whole.
    private static readonly HashSet<string> Collections = new(StringComparer.Ordinal) { "AP", "CharProcs" };

    // A value to read, the key it is under, the dictionary that has the key and the page that led to it. The items of
    // an array have its key, or its first name when it is a colour space: [/ICCBased stream].
    private readonly record struct Item(PdfObject Value, string Key, PdfDictionary? Owner, int Page);

    /// <summary>The information of the document without the entries that carry removed text.</summary>
    public PdfInformation Clean(PdfInformation information)
    {
        string? Kept(string? value, bool names = false)
        {
            var match = value is null ? RemovedTextMatch.None : context.Find(value, 0, names);
            if (match == RemovedTextMatch.Certain)
            {
                context.Gaps.Add(RedactGapCodes.RedactMetadataRemoved);
                return null;
            }

            if (match == RemovedTextMatch.Similar)
            {
                context.Gaps.Add(RedactGapCodes.RedactSimilarMetadataKept);
            }

            return value;
        }

        return information with
        {
            Title = Kept(information.Title),
            Author = Kept(information.Author, names: true),
            Subject = Kept(information.Subject),
            Keywords = Kept(information.Keywords),
            Creator = Kept(information.Creator),
            Producer = Kept(information.Producer),
        };
    }

    /// <summary>Reads the objects each page leads to, then those none does, dropping the metadata streams that carry
    /// removed text or cannot be decoded.</summary>
    public void Scan(IReadOnlyList<PdfReference> pages)
    {
        _visited.UnionWith(pages.Select(p => p.Number));
        for (var i = 0; i < pages.Count; i++)
        {
            Follow(table.Get(pages[i]), i + 1);
        }

        foreach (var (number, value) in table.Objects.ToList())
        {
            if (_visited.Add(number))
            {
                Follow(value, 0);
            }
        }
    }

    private void Follow(PdfObject? root, int page)
    {
        _pending.Push(new Item(root ?? PdfNull.Instance, string.Empty, null, page));
        while (_pending.TryPop(out var item))
        {
            Read(item);
        }
    }

    private static bool Is(PdfDictionary? dictionary, string key, params ReadOnlySpan<string> names) => dictionary?[key] is PdfName name && names.Contains(name.Value);

    private void Read(Item item)
    {
        switch (item.Value)
        {
            case PdfReference reference when _visited.Add(reference.Number):
                ReadReferenced(reference, item with { Page = drawnOn.GetValueOrDefault(reference.Number, item.Page) });
                break;
            case PdfString text:
                ReadString(text, item);
                break;
            case PdfName { Value.Length: > 1 } name when Named.Contains(item.Key):
                context.Check(name.Value, item.Page);
                break;
            case PdfArray array:
                ReadItems(array, item);
                break;
            case PdfDictionary dictionary:
                ReadEntries(dictionary, item);
                break;
        }
    }

    private void ReadReferenced(PdfReference reference, Item item)
    {
        if (table.Get(reference) is PdfStream stream && RedactionStreams.KindOf(stream, item.Key, item.Owner, Resolve) == RedactionStreamKind.Metadata)
        {
            ReadMetadata(reference, stream, item);
        }
        else
        {
            Read(item with { Value = table.Get(reference) ?? PdfNull.Instance });
        }
    }

    private void ReadItems(PdfArray array, Item item)
    {
        var key = array.Items.FirstOrDefault() is PdfName { Value: "Indexed" or "ICCBased" or "Separation" or "DeviceN" } colours ? colours.Value : item.Key;
        foreach (var value in array.Items.Where(HoldsText))
        {
            _pending.Push(item with { Value = value, Key = key });
        }
    }

    private static bool HoldsText(PdfObject value) => value is not (PdfNumber or PdfNull or PdfBoolean);

    private void ReadString(PdfString text, Item item)
    {
        if (Dates.Contains(item.Key) && text.Bytes.All(b => b is (>= (byte)'0' and <= (byte)'9') or (byte)'D' or (byte)':' or (byte)'Z' or (byte)'+' or (byte)'-' or (byte)'\'' or (byte)' '))
        {
            return;
        }

        var certain = Coded.Contains(item.Key) || Is(item.Owner, "Type", "Font", "FontDescriptor");
        var author = item.Key == "T" && item.Owner?.ContainsKey("Subtype") == true && !Is(item.Owner, "Subtype", "Widget");
        foreach (var form in RedactionTextForms.Of(text))
        {
            context.Check(form, item.Page, certain, author);
        }
    }

    private void ReadEntries(PdfDictionary dictionary, Item item)
    {
        if (dictionary is PdfStream stream)
        {
            ReadStream(stream, item);
        }

        var signature = Is(dictionary, "Type", "Sig", "DocTimeStamp") || (dictionary.ContainsKey("ByteRange") && dictionary.ContainsKey("Contents"));
        ReportKept(dictionary, signature, item.Page);
        var collects = dictionary is not PdfStream && Collections.Contains(item.Key);
        foreach (var (key, value) in dictionary.Entries.Where(e => HoldsText(e.Value) && !(signature && e.Key == "Contents")))
        {
            if (!NotText.Contains(key) || Resolve(value) is PdfStream)
            {
                _pending.Push(new Item(value, collects ? item.Key : key, dictionary, item.Page));
            }

            // The states of a button are named after the choices it offers.
            if (collects && item.Key == "AP" && key.Length > 1)
            {
                context.Check(key, item.Page);
            }
        }
    }

    // What is kept as it is: attached files, media and signatures.
    private void ReportKept(PdfDictionary dictionary, bool signature, int page)
    {
        if (dictionary.ContainsKey("EF") || (dictionary["Subtype"] is PdfName subtype && Media.Contains(subtype.Value)))
        {
            context.Gaps.Add(RedactGapCodes.RedactEmbeddedFilesKept, page);
        }

        if (signature)
        {
            context.Gaps.Add(RedactGapCodes.RedactSignatureKept, page);
        }
    }

    // The comments and camera data of a picture; what follows a filter that hides them is not looked at.
    private void ReadPicture(PdfStream stream, int page)
    {
        var filter = Resolve(stream["Filter"]);
        filter = filter is PdfArray { Count: > 0 } several ? Resolve(several[^1]) : filter;
        if (filter is PdfName { Value: "DCTDecode" or "JPXDecode" or "JBIG2Decode" } name && Read(stream, out _) is { } picture)
        {
            using var dropped = new MemoryStream();
            DisplayedPictures.Of(name.Value, picture, dropped);
            CheckAll(dropped.ToArray(), page);
        }
    }

    private void ReadStream(PdfStream stream, Item item)
    {
        switch (RedactionStreams.KindOf(stream, item.Key, item.Owner, Resolve))
        {
            case RedactionStreamKind.Embedded:
                context.Gaps.Add(RedactGapCodes.RedactEmbeddedFilesKept, item.Page);
                break;
            case RedactionStreamKind.Content when Decoded(stream, item.Page) is { } content:
                context.Check(RedactionHeldText.Read(content), item.Page);
                break;
            case RedactionStreamKind.Text when Decoded(stream, item.Page) is { } text:
                CheckAll(text, item.Page);
                break;
            case RedactionStreamKind.Data:
                ReadPicture(stream, item.Page);
                break;
            case RedactionStreamKind.CharacterMap when Decoded(stream, item.Page) is { } map:
                // A code can stand for a whole word in the map from codes to text.
                CheckWords(PdfCMap.Parse(map), item.Page);
                break;
            case RedactionStreamKind.Unknown when Decoded(stream, item.Page) is { } data:
                CheckAll(data, item.Page);
                context.Gaps.Add(RedactGapCodes.RedactUncheckedContent, item.Page);
                break;
        }
    }

    // A map of a few kilobytes can give a word to billions of codes: past the limit, it is a text not checked.
    private void CheckWords(PdfCMap map, int page)
    {
        foreach (var word in map.Words)
        {
            _letters += word.Length;
            if (_letters > MaxLetters)
            {
                context.Gaps.Add(RedactGapCodes.RedactUncheckedContent, page);
                return;
            }

            context.Check(word, page);
        }
    }

    private void CheckAll(byte[] data, int page)
    {
        foreach (var text in RedactionTextForms.Of(data))
        {
            context.Check(text, page);
        }
    }

    private void ReadMetadata(PdfReference reference, PdfStream stream, Item item)
    {
        // The comments and instructions of a packet are searched like its texts.
        var match = Metadata(stream) is { } texts ? texts.Select(t => context.Find(t, item.Page)).DefaultIfEmpty().Max() : RemovedTextMatch.Certain;
        if (match == RemovedTextMatch.Certain)
        {
            table.Set(reference, PdfNull.Instance);
            context.Gaps.Add(RedactGapCodes.RedactMetadataRemoved);
        }
        else if (match == RemovedTextMatch.Similar)
        {
            context.Gaps.Add(RedactGapCodes.RedactSimilarMetadataKept);
        }
    }

    private PdfObject? Resolve(PdfObject? value) => value is PdfReference reference ? table.Get(reference) : value;

    // The texts of an XMP packet: its elements and attributes, and the whole of its text for a word that tags cut; a
    // packet that cannot be read is searched as it is.
    private List<string>? Metadata(PdfStream stream)
    {
        if (Read(stream, out _) is not { } data)
        {
            return null;
        }

        try
        {
            using var input = new MemoryStream(data);
            using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var root = XDocument.Load(reader).Root!;
            return root.DescendantsAndSelf()
                .SelectMany(e => e.Attributes().Where(a => !a.IsNamespaceDeclaration).Select(a => a.Value).Append(e.HasElements ? string.Concat(e.Nodes().OfType<XText>()) : e.Value)).Append(root.Value)
                .Concat(root.Document!.DescendantNodes().Select(n => n switch { XComment comment => comment.Value, XProcessingInstruction { Target: not "xpacket" } instruction => instruction.Target + " " + instruction.Data, _ => null }).OfType<string>()).ToList();
        }
        catch (XmlException)
        {
            return [Encoding.UTF8.GetString(data), Encoding.BigEndianUnicode.GetString(data), Encoding.Unicode.GetString(data)];
        }
    }

    private byte[]? Decoded(PdfStream stream, int page)
    {
        var data = Read(stream, out var whole);
        if (!whole)
        {
            context.Gaps.Add(RedactGapCodes.RedactUnreadableContentKept, page);
        }

        return data;
    }

    // The objects are already numbered for the output: the filters are looked up there, not in the source.
    private byte[]? Read(PdfStream stream, out bool whole)
    {
        var direct = new PdfStream(stream.Data);
        direct.Set("Filter", Direct(stream["Filter"])).Set("DecodeParms", Direct(stream["DecodeParms"]));
        return store.ReadBytes(direct, out whole);
    }

    private PdfObject? Direct(PdfObject? value) => Resolve(value) switch
    {
        PdfArray array => new PdfArray(array.Items.Select(i => Direct(i) ?? PdfNull.Instance)),
        PdfDictionary dictionary and not PdfStream => dictionary.Entries.Aggregate(new PdfDictionary(), (d, e) => d.Set(e.Key, Resolve(e.Value))),
        var other => other,
    };
}
