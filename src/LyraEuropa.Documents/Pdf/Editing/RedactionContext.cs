// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using System.IO.Compression;
using LyraEuropa.Documents.Imaging;
using LyraEuropa.Documents.Internal;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>What one redaction removed and met, shared by the pages and the forms they draw.</summary>
internal sealed class RedactionContext(PdfObjectStore store, PdfColor fill, PdfObjectCopier copier, RemovedText removed)
{
    private readonly Dictionary<PdfDictionary, PdfFontDecoder> _fonts = new(ReferenceEqualityComparer.Instance);

    public PdfObjectStore Store { get; } = store;

    public PdfColor Fill { get; } = fill;

    /// <summary>The areas of the page being rewritten.</summary>
    public IReadOnlyList<PdfRectangle> Areas { get; set; } = [];

    /// <summary>The changes made to the content of the page being rewritten: where the operation lay, and what replaces it.</summary>
    public List<(long Start, long End, string Replacement)> Edits { get; } = [];

    /// <summary>The number of vector drawings met under the areas so far, which are painted over and not removed.</summary>
    public int VectorsUnderAreas { get; set; }

    public HashSet<PdfStream> ActiveForms { get; } = new(ReferenceEqualityComparer.Instance);

    public HashSet<PdfDictionary> ReplacementProperties { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>The source objects part of whose content was removed, and what each one became.</summary>
    public RedactionTraces Traces { get; } = new(copier);

    /// <summary>The removed text, in the form that recognises it elsewhere.</summary>
    public RemovedText Removed { get; } = removed;

    public System.Text.StringBuilder RemovedText { get; } = new();

    public int RemovedGlyphs { get; set; }

    public int RemovedImages { get; set; }

    public int BlankedImages { get; set; }

    public GapSet Gaps { get; } = new();

    public bool Touches(PdfRectangle box) => Areas.Any(a => Touches(a, box));

    public static bool Touches(PdfRectangle area, PdfRectangle box) => box.Left < area.Right && box.Right > area.Left && box.Bottom < area.Top && box.Top > area.Bottom;

    public bool Covers(PdfRectangle box) => Areas.Any(a => box.Left >= a.Left && box.Right <= a.Right && box.Bottom >= a.Bottom && box.Top <= a.Top);

    public PdfFontDecoder Font(PdfDictionary dictionary)
    {
        if (!_fonts.TryGetValue(dictionary, out var decoder))
        {
            decoder = new PdfFontDecoder(Store, dictionary);
            _fonts[dictionary] = decoder;
        }

        return decoder;
    }

    /// <summary>A removed glyph of a Type 3 font: the procedure that draws it, when it draws text or an image rather
    /// than the shape of a letter, is content that was removed too.</summary>
    public void RemovedGlyphOf(PdfFontDecoder font, uint code)
    {
        if (RedactionUsage.GlyphProcedure(Store, font, code) is { } procedure && !Traces.IsWhole(procedure) && DrawsContent(procedure))
        {
            Traces.RemovedWhole(procedure, Store.Get<PdfDictionary>(font.Dictionary, "Resources"));
        }
    }

    private bool DrawsContent(PdfStream procedure)
    {
        try
        {
            return ContentStreamReader.Read(Store.DecodeBytes(procedure)).Any(o => o.Operator is "Tj" or "TJ" or "'" or "\"" or "Do");
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException)
        {
            return true;
        }
    }

    public static PdfRectangle Bounds(Matrix matrix, double width = 1, double height = 1, double x = 0, double y = 0)
    {
        var corners = new[] { matrix.Transform(x, y), matrix.Transform(x + width, y), matrix.Transform(x, y + height), matrix.Transform(x + width, y + height) };
        return new PdfRectangle(corners.Min(c => c.X), corners.Min(c => c.Y), corners.Max(c => c.X), corners.Max(c => c.Y));
    }

    public static PdfStream Compressed(byte[] data) => (PdfStream)new PdfStream(PngCodec.Deflate(data, CompressionLevel.Optimal)).SetName("Filter", "FlateDecode");
}

/// <summary>
/// Follows the source objects whose content was removed, wholly or in part, and the rewritten copies that stand for
/// them in the output. A copy is stored once however many pages need the same one. After the pages are rewritten this
/// tells whether what one place removed is still held by an original or by another copy.
/// </summary>
internal sealed class RedactionTraces(PdfObjectCopier copier)
{
    // What an object became where it was removed whole.
    private static readonly object Nothing = new();
    private readonly Dictionary<PdfObject, PdfStream> _copies = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfObject, Dictionary<string, PdfObject?>> _known = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfObject, HashSet<object>> _outcomes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfObject, int> _identities = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfStream, PdfDictionary?> _whole = new(ReferenceEqualityComparer.Instance);

    /// <summary>The source objects that held something that was removed.</summary>
    public IReadOnlyCollection<PdfObject> Sources => _outcomes.Keys;

    /// <summary>The drawings removed whole, with the resources in force for one that has none: what they draw is removed too.</summary>
    public IReadOnlyDictionary<PdfStream, PdfDictionary?> Whole => _whole;

    /// <summary>The streams that placeholders stand for in the output.</summary>
    public IReadOnlyDictionary<PdfObject, PdfStream> Copies => _copies;

    public bool IsWhole(PdfStream source) => _whole.ContainsKey(source);

    /// <summary>A source object with something removed from it that leaves no copy.</summary>
    public void RemovedPart(PdfObject source) => Outcomes(source).Add(Nothing);

    /// <summary>A source object with something removed from it, replaced by <paramref name="outcome"/>.</summary>
    public void RemovedPart(PdfObject source, string outcome) => Outcomes(source).Add(outcome);

    /// <summary>A drawing removed whole.</summary>
    public void RemovedWhole(PdfStream drawing, PdfDictionary? resources)
    {
        _whole.TryAdd(drawing, resources);
        Outcomes(drawing).Add(Nothing);
    }

    /// <summary>The copy made of <paramref name="source"/> under the same conditions before (null when it could not be
    /// made then); false when there was none.</summary>
    public bool TryGetCopy(PdfObject source, string conditions, out PdfObject? copy)
    {
        copy = null;
        return _known.TryGetValue(source, out var copies) && copies.TryGetValue(conditions, out copy);
    }

    /// <summary>Remembers what <paramref name="source"/> becomes under the conditions.</summary>
    public void Remember(PdfObject source, string conditions, PdfObject? copy)
    {
        if (!_known.TryGetValue(source, out var copies))
        {
            _known[source] = copies = new Dictionary<string, PdfObject?>(StringComparer.Ordinal);
        }

        copies[conditions] = copy;
    }

    /// <summary>Adds a stream to the output, written only if something copied reaches it, and returns the placeholder
    /// that stands for it in source objects. The same content for the same source gives the same placeholder.</summary>
    public PdfObject Copy(PdfObject source, PdfStream copy, string resources = "")
    {
        var content = "content " + Convert.ToHexString(Internal.Crypto.DocumentCrypto.Sha256(copy.Data)) + " " + resources;
        if (!TryGetCopy(source, content, out var placeholder) || placeholder is null)
        {
            placeholder = Add(copy);
            Remember(source, content, placeholder);
        }

        Outcomes(source).Add(placeholder);
        return placeholder;
    }

    /// <summary>Adds a stream that stands for no source object of its own.</summary>
    public PdfObject Add(PdfStream stream)
    {
        var placeholder = new PdfDictionary();
        _copies[placeholder] = stream;
        copier.Replace(placeholder, stream);
        return placeholder;
    }

    /// <summary>A text that names the objects a resource dictionary leads to, equal for dictionaries of the same objects.</summary>
    public string Describe(PdfDictionary? resources)
    {
        var parts = (resources?.Entries ?? []).Select(category => category.Key + ":" + (category.Value is PdfDictionary names and not PdfStream && !_copies.ContainsKey(names)
            ? string.Join(',', names.Entries.Select(e => e.Key + "=" + Identity(e.Value)))
            : Identity(category.Value)));
        return string.Join(';', parts);
    }

    /// <summary>A name for an object: its number for a reference, else one given to this very object.</summary>
    public string Identity(PdfObject? value)
    {
        if (value is null or PdfReference)
        {
            return value?.ToString() ?? "none";
        }

        if (!_identities.TryGetValue(value, out var identity))
        {
            _identities[value] = identity = _identities.Count + 1;
        }

        return "#" + identity.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Whether something removed from a source object is still in the output: the object itself is
    /// (<paramref name="kept"/>), or it became two different things, each keeping what the other lost.</summary>
    public bool Remains(PdfObject source, Func<PdfObject, bool> kept)
    {
        if (kept(source))
        {
            return true;
        }

        var outcomes = _outcomes.TryGetValue(source, out var all) ? all.Where(o => o is not PdfObject copy || kept(copy)).ToList() : [];
        return outcomes.Count > 1 && outcomes.Any(o => o != Nothing);
    }

    private HashSet<object> Outcomes(PdfObject source)
    {
        if (!_outcomes.TryGetValue(source, out var outcomes))
        {
            _outcomes[source] = outcomes = [];
        }

        return outcomes;
    }
}
