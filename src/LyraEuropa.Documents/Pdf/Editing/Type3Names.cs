// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>The drawings of a Type 3 font by code. Its encoding is read once for all the parts of a document.</summary>
internal sealed class Type3Names
{
    // What the names of the codes come from, and nothing else of the font: neither its widths nor the texts of its codes.
    private static readonly string[] Named = ["Subtype", "BaseFont", "Encoding", "CharProcs"];

    // Each drawing may be compared to the 256 letters of the encoding.
    private const int StepsPerDrawing = 16;


    // The text the names are looked for in takes twice as much as the program.
    private const int ReadingsOfProgram = 2;

    private readonly PdfDictionary? _drawings;
    private readonly Lazy<string?[]> _names;
    private readonly Lazy<ILookup<string, string>> _byText;

    public Type3Names(CountedObjects objects, PdfDictionary font)
    {
        _drawings = objects.Get<PdfDictionary>(font, "CharProcs");
        _names = new(() => Read(objects, font, _drawings?.Entries.Count ?? 0));
        _byText = new(() => objects.Entries(_drawings).Where(e => GlyphNames.ToUnicode(e.Key) is not null)
            .ToLookup(e => GlyphNames.ToUnicode(e.Key)!, e => e.Key, StringComparer.Ordinal));
    }

    // Thousands of fonts may share all this, which the decoder reads without counting it.
    private static string?[] Read(CountedObjects objects, PdfDictionary font, int drawings)
    {
        objects.Budget.Count(StepsPerDrawing * (long)drawings);
        objects.Items(objects.Get<PdfArray>(objects.Get(font, "Encoding") as PdfDictionary, "Differences"));

        var named = new PdfDictionary();
        foreach (var key in Named)
        {
            named.Set(key, font[key]);
        }

        // Such a font has no program, but nothing prevents a file from giving it one, whose encoding is then read.
        var descriptor = objects.Get<PdfDictionary>(font, "FontDescriptor");
        if (Array.Find(["FontFile", "FontFile3"], key => objects.Get<PdfStream>(descriptor, key) is not null) is { } program)
        {
            named.Set("FontDescriptor", Program(objects, objects.Get<PdfStream>(descriptor, program)!, program));
        }

        // Only the names are kept: 256 at most.
        var decoder = new PdfFontDecoder(objects.Store, named);
        return [.. Enumerable.Range(0, 256).Select(code => decoder.GlyphName((uint)code))];
    }

    // A descriptor whose program is decoded already.
    private static PdfDictionary? Program(CountedObjects objects, PdfStream program, string key)
    {
        if (objects.Read(program, out _) is not { } data)
        {
            return null;
        }

        objects.Budget.Read(ReadingsOfProgram * data.LongLength);
        var decoded = new PdfStream(data);
        foreach (var (name, value) in objects.Entries(program).Where(e => e.Key is not ("Filter" or "DecodeParms")))
        {
            decoded.Set(name, value);
        }

        return new PdfDictionary().Set(key, decoded);
    }

    /// <summary>The drawing with a name, or null.</summary>
    public PdfObject? Drawing(string name) => _drawings?[name];

    /// <summary>The names of the drawings a code may show. A code its font does not name stands, for some viewers, for the letter
    /// of a usual encoding.</summary>
    public IEnumerable<string> Of(byte code) => _names.Value[code] is { } name
        ? [name]
        : new[] { StandardEncodings.Standard[code], StandardEncodings.WinAnsi[code], StandardEncodings.MacRoman[code] }.OfType<string>().SelectMany(text => _byText.Value[text]);
}
