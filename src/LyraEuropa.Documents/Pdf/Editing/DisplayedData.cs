// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;
using LyraEuropa.Documents.Imaging;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// The data of streams without what no viewer draws: what follows the compressed data or the last row of pixels, the
/// comments and descriptions of pictures, the texts of colour profiles, the comments of programs. The data that has
/// nothing of the kind is written as it is.
/// </summary>
internal sealed class DisplayedData(RedactionContext context, RedactionLosses losses)
{
    private static readonly string[] Parameters =
    [
        "Predictor", "Colors", "BitsPerComponent", "Columns", "EarlyChange", "K", "EndOfLine", "EncodedByteAlign", "Rows", "EndOfBlock", "BlackIs1", "DamagedRowsBeforeError", "ColorTransform",
    ];

    private readonly Dictionary<PdfStream, PdfReference> _globals = new(ReferenceEqualityComparer.Instance);

    /// <summary>The page being written.</summary>
    public int Page { get; set; }

    private PdfObjectStore Store => context.Store;

    /// <summary>A stream with its data alone, no entry but those of its filters.</summary>
    public PdfStream Clean(PdfStream source) => Written(source, long.MaxValue);

    /// <summary>The values a sampled function has, <paramref name="length"/> bytes once decoded; reported when that cannot be told.</summary>
    public PdfStream Samples(PdfStream source, long length) => Written(source, Known(source, length));

    /// <summary>A stream whose decoded data <paramref name="change"/> rewrites; the data is kept when that gives null, and
    /// reported: nobody can say what it holds.</summary>
    public PdfStream Changed(PdfStream source, Func<byte[], byte[]?> change)
    {
        if (Store.ReadBytes(source, out _) is { } data)
        {
            if (change(data) is { } changed)
            {
                return RedactionContext.Compressed(changed);
            }

            context.Gaps.Add(RedactGapCodes.RedactUnreadableContentKept, Page);
        }

        return Clean(source);
    }

    /// <summary>A program in the syntax of PostScript (a function, a character map) without its comments, its strings
    /// naming a character collection or nothing.</summary>
    public PdfStream Program(PdfStream source) => Changed(source, DisplayedPrograms.WithoutComments);

    /// <summary>The calculation of a function.</summary>
    public PdfStream Calculation(PdfStream source) => Changed(source, DisplayedPrograms.Calculation);

    /// <summary>A colour profile whose texts are blank.</summary>
    public PdfStream Profile(PdfStream source) => Changed(source, DisplayedPrograms.WithoutTexts);

    /// <summary>The data of an image in the given colour space (null when it says none).</summary>
    public PdfStream Image(PdfStream image, PdfObject? space) => Written(image, Known(image, Length(image, space)));

    /// <summary>The data of an inline image, whose entries may have their short names.</summary>
    public PdfStream Inline(PdfDictionary image, PdfObject? space, byte[] data)
    {
        var stream = new PdfStream(data);
        stream.Set("Filter", image["F"] ?? image["Filter"]).Set("DecodeParms", image["DP"] ?? image["DecodeParms"]);
        return Written(stream, Known(stream, Length(image, space)));
    }

    /// <summary>Tells how many components a colour space has; set once the colours exist.</summary>
    public Func<PdfObject?, int?> Components { get; set; } = _ => null;

    /// <summary>Gives a stream a place of its own in the file.</summary>
    public Func<PdfObject, PdfReference> Add { get; set; } = _ => throw new InvalidOperationException("The data has no file to go to.");

    // The bytes the pixels of an image take once decoded, the largest number when that cannot be told.
    private long Length(PdfDictionary image, PdfObject? space)
    {
        long Value(string name, string brief) => (long)PdfNumber.ValueOf(Store.Resolve(image[name] ?? image[brief]));
        var mask = Store.Resolve(image["ImageMask"] ?? image["IM"]) is PdfBoolean { Value: true };
        var row = ((Value("Width", "W") * (mask ? 1 : Components(space) ?? 0) * (mask ? 1 : Value("BitsPerComponent", "BPC"))) + 7) / 8;
        return row > 0 && Value("Height", "H") > 0 ? row * Value("Height", "H") : long.MaxValue;
    }

    // Values without a length: what follows them cannot be told from them. A picture in a format of its own says where it ends.
    private long Known(PdfStream source, long length)
    {
        if (length == long.MaxValue && !Filters(source).Names.Exists(DisplayedPictures.IsPicture))
        {
            context.Gaps.Add(RedactGapCodes.RedactUnreadableContentKept, Page);
        }

        return length;
    }

    private PdfStream Written(PdfStream source, long length)
    {
        var (names, parameters) = Filters(source);
        if (names.Count == 1 && names[0] is "FlateDecode" or "Fl" && Untouched(source.Data, parameters[0], length))
        {
            return Named(source.Data, "FlateDecode", parameters[0]);
        }

        if (names.Count == 0)
        {
            return new PdfStream(source.Data.Length > length ? source.Data[..(int)length] : source.Data);
        }

        try
        {
            var (data, filter, last) = PdfFilters.Decode(source.Data, names, parameters);
            return filter is null
                ? RedactionContext.Compressed(data.Length > length ? data[..(int)length] : data)
                : Named(Picture(data, filter), Full(filter), last);
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException or IndexOutOfRangeException or ArgumentException)
        {
            // Nobody can say what such data holds, nor that no viewer draws it.
            context.Gaps.Add(RedactGapCodes.RedactUnreadableContentKept, Page);
            var kept = new PdfStream(source.Data);
            kept.Set("Filter", new PdfArray(names.Select(n => PdfName.Of(n)))).Set("DecodeParms", new PdfArray(parameters.Select(p => (PdfObject?)Kept(p) ?? PdfNull.Instance)));
            return kept;
        }
    }

    private static string Full(string filter) => filter switch { "DCT" => "DCTDecode", "CCF" => "CCITTFaxDecode", _ => filter };

    private (List<string> Names, List<PdfDictionary?> Parameters) Filters(PdfStream source)
    {
        var names = Store.Get(source, "Filter") switch
        {
            PdfName name => [name.Value],
            PdfArray several => several.Items.Select(Store.Resolve).OfType<PdfName>().Select(n => n.Value).ToList(),
            _ => new List<string>(),
        };
        var parameters = Store.Get(source, "DecodeParms") switch
        {
            PdfDictionary one => [one],
            PdfArray several => several.Items.Select(i => Store.Resolve(i) as PdfDictionary).ToList(),
            _ => new List<PdfDictionary?>(),
        };
        while (parameters.Count < names.Count)
        {
            parameters.Add(null);
        }

        return (names, parameters);
    }

    private PdfStream Named(byte[] data, string filter, PdfDictionary? parameters)
    {
        var stream = new PdfStream(data);
        stream.SetName("Filter", filter).Set("DecodeParms", Kept(parameters));
        return stream;
    }

    private PdfDictionary? Kept(PdfDictionary? parameters)
    {
        if (parameters is null)
        {
            return null;
        }

        var kept = new PdfDictionary();
        foreach (var key in Parameters)
        {
            kept.Set(key, Store.Get(parameters, key) is PdfNumber or PdfBoolean ? Store.Get(parameters, key) : null);
        }

        // The symbols several pages of a scan share.
        kept.Set("JBIG2Globals", Store.Get(parameters, "JBIG2Globals") is PdfStream globals ? Globals(globals) : null);
        return kept.Entries.Count == 0 ? null : kept;
    }

    private PdfReference Globals(PdfStream globals)
    {
        if (!_globals.TryGetValue(globals, out var reference))
        {
            _globals[globals] = reference = Add(Changed(globals, data => DisplayedPictures.WithoutExtensions(data, Stream.Null)));
        }

        return reference;
    }

    // Whether Flate data ends with its checksum (an end of line may follow), and holds no more than the pixels.
    private bool Untouched(byte[] data, PdfDictionary? parameters, long length)
    {
        try
        {
            var decoded = PdfFilters.Inflate(data);
            var row = ((long)(Store.Number(parameters, "Columns", 1) * Store.Number(parameters, "Colors", 1) * Store.Number(parameters, "BitsPerComponent", 8)) + 7) / 8;
            var filtered = Store.Number(parameters, "Predictor", 1) >= 10 && length != long.MaxValue;
            var sum = Adler32(decoded);
            return decoded.Length <= length + (filtered ? length / Math.Max(row, 1) : 0) && Enumerable.Range(0, 3).Any(after =>
                data.Length >= after + 6 && data.AsSpan(data.Length - after).IndexOfAnyExcept((byte)'\r', (byte)'\n') < 0 && BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(data.Length - after - 4)) == sum);
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private static uint Adler32(ReadOnlySpan<byte> data)
    {
        uint a = 1, b = 0;
        while (data.Length > 0)
        {
            // As many bytes as the sums can take before they overflow.
            var part = data[..Math.Min(data.Length, 5552)];
            foreach (var value in part)
            {
                a += value;
                b += a;
            }

            (a, b) = (a % 65521, b % 65521);
            data = data[part.Length..];
        }

        return (b << 16) | a;
    }

    // Pictures with a format of their own, which carries more than pixels.
    private byte[] Picture(byte[] data, string filter)
    {
        using var dropped = new MemoryStream();
        var clean = DisplayedPictures.Of(filter, data, dropped);
        if (dropped.Length > 0)
        {
            losses.Add(RedactGapCodes.RedactImageMetadataRemoved);
        }

        if (clean is null)
        {
            // Fax data, or a picture whose parts cannot be told: what follows the pixels stays, and is searched.
            foreach (var text in RedactionTextForms.Of(data).Where(_ => !context.Removed.IsEmpty))
            {
                context.Check(text, Page);
            }
        }

        // A fax has no mark at its end; a JPEG picture without its own may go on with anything.
        if (Full(filter) == "DCTDecode" ? clean is not [.., 0xFF, 0xD9] : clean is null && Full(filter) != "CCITTFaxDecode")
        {
            context.Gaps.Add(RedactGapCodes.RedactUnreadableContentKept, Page);
        }

        return clean ?? data;
    }
}
