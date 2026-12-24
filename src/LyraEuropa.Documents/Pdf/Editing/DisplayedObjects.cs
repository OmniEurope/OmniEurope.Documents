// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;
using LyraEuropa.Documents.Pdf.Writing;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// Rebuilds, object by object, what the pages of a document need to be drawn, and only that: every dictionary is made
/// again from the entries drawing uses, every stream from the part that draws, every name chosen by who made the
/// document becomes a neutral one. What has no place in these lists is not looked at: it is not in the new file. Each
/// object is written once however many pages use it. <see cref="RedactionContext.Traces"/> gives the rewritten copies
/// that stand for redacted drawings.
/// </summary>
internal sealed class DisplayedObjects
{
    private readonly RedactionContext _context;
    private readonly Dictionary<(PdfObject Source, PdfObject? Inherited, DisplayedText? Text), PdfReference> _written = [];
    private readonly Dictionary<PdfStream, HashSet<DisplayedText>> _starts = [];
    private readonly Queue<Action> _pending = new();
    private readonly Dictionary<PdfObject, int> _pages = new(ReferenceEqualityComparer.Instance);

    public DisplayedObjects(RedactionContext context, PdfObjectTable table, DisplayedLayers layers, RedactionLosses losses)
    {
        (_context, Table, Layers, Losses) = (context, table, layers, losses);
        Colors = new DisplayedColors(this);
        Data = new DisplayedData(context, losses) { Components = space => Colors.Components(space), Add = table.Add };
        Fonts = new DisplayedFonts(this);
    }

    public RedactionContext Context => _context;

    public PdfObjectTable Table { get; }

    public DisplayedLayers Layers { get; }

    public RedactionLosses Losses { get; }

    public DisplayedData Data { get; }

    public DisplayedColors Colors { get; }

    public DisplayedFonts Fonts { get; }

    /// <summary>The number of the page being written.</summary>
    public int Page
    {
        get => Data.Page;
        set => Data.Page = value;
    }

    /// <summary>Tells whether a form shows text, and whether it does with the font in force where it is drawn.</summary>
    public Func<PdfStream, (bool Shows, bool Borrows)> TextOf { get; init; } = _ => (true, true);

    /// <summary>The first page that draws a source object, 0 when none does.</summary>
    public int PageOf(PdfObject source) => _pages.GetValueOrDefault(source);

    /// <summary>The source objects written so far.</summary>
    public IEnumerable<PdfObject> Written => _pages.Keys;

    public PdfObject? Resolve(PdfObject? value) => value is not null && _context.Traces.Copies.TryGetValue(value, out var copy) ? copy : _context.Store.Resolve(value);

    public PdfObject? Get(PdfDictionary? dictionary, string key) => dictionary is null ? null : Resolve(dictionary[key]);

    public T? Get<T>(PdfDictionary? dictionary, string key)
        where T : PdfObject => Get(dictionary, key) as T;

    /// <summary>The object made of <paramref name="source"/>, made once for the same resources in force:
    /// <paramref name="make"/> runs later, so that long chains and drawings that name themselves are followed.</summary>
    public PdfReference Once(PdfObject source, PdfObject? inherited, Func<PdfObject> make, DisplayedText? text = null)
    {
        if (!_written.TryGetValue((source, inherited, text), out var reference))
        {
            _written[(source, inherited, text)] = reference = Table.Reserve();
            _pages.TryAdd(source, Page);
            var page = Page;
            _pending.Enqueue(() =>
            {
                Page = page;
                Table.Set(reference, make());
            });
        }

        return reference;
    }

    /// <summary>Reports a page that shows again words an area removed.</summary>
    public void CheckShown(string text) => _context.CheckShown(text, Page);

    /// <summary>Makes all that was asked for, fonts last: only the letters used are described in them.</summary>
    public void Finish()
    {
        do
        {
            while (_pending.TryDequeue(out var make))
            {
                make();
            }
        }
        while (Fonts.WriteNext());
    }

    /// <summary>The part of the text state in force that changes what a form drawn there is: null when it uses none.</summary>
    public DisplayedText? Starting(PdfStream form, DisplayedText state)
    {
        if ((!state.Hides && state.Font is null) || TextOf(form) is not { Shows: true } text || (!state.Hides && !text.Borrows))
        {
            return null;
        }

        // A group is painted as a whole with the opacity of the inside of shapes; in it, everything starts opaque.
        var isGroup = Get<PdfDictionary>(form, "Group") is not null;
        var start = state with { Leading = 0, Rise = 0, StrokeAlpha = (isGroup ? state.FillAlpha : state.StrokeAlpha) == 0 ? 0 : 1, FillAlpha = state.FillAlpha == 0 ? 0 : 1 };
        if (!text.Borrows)
        {
            (start.Font, start.FontSize) = (null, 1);
        }

        var known = _starts.TryGetValue(form, out var starts) ? starts : _starts[form] = [];
        if (known.Contains(start) || (known.Count < RedactionUsage.MaxStarts && known.Add(start)))
        {
            return start;
        }

        // Too many: what decides whether the text is seen is kept, not where the text after it goes, nor a font.
        Losses.Add(RedactGapCodes.RedactGlyphsMayMove, Page);
        return Seen(start);
    }

    private static DisplayedText Seen(DisplayedText start) =>
        new() { RenderMode = start.RenderMode, FillAlpha = start.FillAlpha, StrokeAlpha = start.StrokeAlpha, HorizontalScale = start.HorizontalScale == 0 ? 0 : 1, FontSize = start.FontSize == 0 ? 0 : 1 };

    /// <summary>A form drawn with <paramref name="resources"/> in force, which it uses when it has none, and with the text
    /// state <paramref name="text"/> (<see cref="Starting"/>).</summary>
    public PdfReference Form(PdfStream form, PdfDictionary? resources, DisplayedText? text = null)
    {
        var own = Get<PdfDictionary>(form, "Resources");
        return Once(form, own is null ? resources : null, () =>
        {
            Losses.Entries(form, "Subtype", "FormType", "BBox", "Matrix", "Resources", "Group");
            var copy = Content(form, own ?? resources, text).SetName("Type", "XObject").SetName("Subtype", "Form").Set("BBox", Numbers(form, "BBox")).Set("Matrix", Numbers(form, "Matrix"));
            return copy.Set("Group", Group(form, own ?? resources));
        }, text);
    }

    /// <summary>The transparency group of a form or a page.</summary>
    public PdfDictionary? Group(PdfDictionary owner, PdfDictionary? resources)
    {
        if (Get<PdfDictionary>(owner, "Group") is not { } group || Get(group, "S") is not PdfName { Value: "Transparency" })
        {
            return null;
        }

        return new PdfDictionary().SetName("Type", "Group").SetName("S", "Transparency").Set("CS", Colors.Space(Get(group, "CS"), resources)).Set("I", Flag(group, "I")).Set("K", Flag(group, "K"));
    }

    // A stream of drawing operators with the resources it uses.
    public PdfStream Content(PdfStream source, PdfDictionary? resources, DisplayedText? text = null)
    {
        var data = _context.Store.ReadBytes(source, out var whole);
        if (!whole)
        {
            _context.Gaps.Add(RedactGapCodes.RedactUnreadableContentLeftOut, Page);
        }

        var content = new DisplayedContent(this, resources, text);
        var stream = RedactionContext.Compressed(content.Write(data ?? []));
        stream.Set("Resources", content.Resources);
        return stream;
    }

    /// <summary>An image, with its masks.</summary>
    public PdfReference Image(PdfStream image) => Once(image, null, () =>
    {
        Losses.Entries(image, "Subtype", "Width", "Height", "ColorSpace", "BitsPerComponent", "ImageMask", "Mask", "SMask", "SMaskInData", "Decode", "Interpolate", "Intent", "Matte", "Filter", "DecodeParms");
        var space = Get(image, "ColorSpace");
        var copy = Data.Image(image, space).SetName("Type", "XObject").SetName("Subtype", "Image");
        foreach (var key in new[] { "Width", "Height", "BitsPerComponent", "SMaskInData" })
        {
            copy.Set(key, Get<PdfNumber>(image, key));
        }

        copy.Set("ColorSpace", Colors.Space(space, null)).Set("ImageMask", Flag(image, "ImageMask")).Set("Interpolate", Flag(image, "Interpolate"));
        copy.Set("Decode", Numbers(image, "Decode")).Set("Matte", Numbers(image, "Matte")).Set("Intent", Known(Get(image, "Intent"), DisplayedNames.Intents));
        copy.Set("Mask", Get(image, "Mask") is PdfStream stencil ? Image(stencil) : Numbers(image, "Mask"));
        return copy.Set("SMask", Get(image, "SMask") is PdfStream soft ? Image(soft) : null);
    });

    /// <summary>A tiling pattern, or a shading used as a colour.</summary>
    public PdfObject? Pattern(PdfObject? value, PdfDictionary? resources)
    {
        if (value is PdfStream tiling && Get(tiling, "PatternType") is PdfNumber { Value: 1 })
        {
            var own = Get<PdfDictionary>(tiling, "Resources");
            return Once(tiling, own is null ? resources : null, () =>
            {
                Losses.Entries(tiling, "PatternType", "PaintType", "TilingType", "BBox", "XStep", "YStep", "Matrix", "Resources");
                var copy = Content(tiling, own ?? resources).SetName("Type", "Pattern");
                return Copied(copy, tiling, "PatternType", "PaintType", "TilingType", "BBox", "XStep", "YStep", "Matrix");
            });
        }

        return value is PdfDictionary shaded && Get(shaded, "PatternType") is PdfNumber { Value: 2 }
            ? Once(shaded, null, () => Copied(new PdfDictionary().SetName("Type", "Pattern"), shaded, "PatternType", "Matrix")
                .Set("Shading", Shading(Get(shaded, "Shading"), resources)).Set("ExtGState", Get<PdfDictionary>(shaded, "ExtGState") is { } state ? State(state, resources) : null))
            : null;
    }

    /// <summary>A shading: a dictionary, or a stream for a mesh.</summary>
    public PdfObject? Shading(PdfObject? value, PdfDictionary? resources)
    {
        return value is not PdfDictionary shading ? null : Once(shading, null, () =>
        {
            var copy = Copied(shading is PdfStream mesh ? Data.Clean(mesh) : new PdfDictionary(), shading, "ShadingType", "Background", "BBox", "AntiAlias", "Domain", "Coords", "Extend", "Matrix",
                "BitsPerCoordinate", "BitsPerComponent", "BitsPerFlag", "VerticesPerRow", "Decode");
            return copy.Set("ColorSpace", Colors.Space(Get(shading, "ColorSpace"), resources)).Set("Function", Colors.Function(Get(shading, "Function")));
        });
    }

    /// <summary>A graphics state, its soft mask and its font.</summary>
    public PdfReference State(PdfDictionary state, PdfDictionary? resources) => Once(state, null, () =>
    {
        Losses.Entries(state, "LW", "LC", "LJ", "ML", "D", "RI", "OP", "op", "OPM", "Font", "BG", "BG2", "UCR", "UCR2", "TR", "TR2", "HT", "FL", "SM", "SA", "BM", "SMask", "CA", "ca", "AIS", "TK");
        var copy = Copied(new PdfDictionary().SetName("Type", "ExtGState"), state, "LW", "LC", "LJ", "ML", "D", "OP", "op", "OPM", "FL", "SM", "SA", "CA", "ca", "AIS", "TK");
        copy.Set("RI", Known(Get(state, "RI"), DisplayedNames.Intents)).Set("BM", Blend(Get(state, "BM"))).Set("SMask", Mask(Get(state, "SMask"), resources));
        copy.Set("TR", Colors.Transfer(Get(state, "TR"))).Set("TR2", Colors.Transfer(Get(state, "TR2")));
        return copy.Set("Font", Get<PdfArray>(state, "Font") is { Count: 2 } font && Resolve(font[0]) is PdfDictionary dictionary && Resolve(font[1]) is PdfNumber size
            ? new PdfArray(Fonts.Use(dictionary), size) : null);
    });

    private PdfObject? Blend(PdfObject? value) => value is PdfArray modes
        ? new PdfArray(modes.Items.Select(m => Known(Resolve(m), DisplayedNames.BlendModes)).OfType<PdfObject>())
        : Known(value, DisplayedNames.BlendModes);

    private PdfObject? Mask(PdfObject? value, PdfDictionary? resources)
    {
        if (value is not PdfDictionary mask)
        {
            return value is PdfName ? PdfName.Of("None") : null;
        }

        return Get(mask, "G") is not PdfStream group ? PdfName.Of("None") : new PdfDictionary().SetName("Type", "Mask").Set("S", Known(Get(mask, "S"), DisplayedNames.MaskKinds) ?? PdfName.Of("Luminosity"))
            .Set("G", Form(group, resources)).Set("BC", Numbers(mask, "BC")).Set("TR", Colors.Transfer(Get(mask, "TR")));
    }

    /// <summary>The name when it is one of the format, null for any other value.</summary>
    public static PdfName? Known(PdfObject? value, HashSet<string> names) => value is PdfName name && names.Contains(name.Value) ? name : null;

    private PdfBoolean? Flag(PdfDictionary owner, string key) => Get<PdfBoolean>(owner, key);

    /// <summary>Sets in <paramref name="copy"/> the entries of <paramref name="source"/> that are numbers, booleans or lists of them.</summary>
    public PdfDictionary Copied(PdfDictionary copy, PdfDictionary source, params ReadOnlySpan<string> keys)
    {
        foreach (var key in keys)
        {
            copy.Set(key, Numbers(source, key));
        }

        return copy;
    }

    // How many numbers the entries of a font take: what follows them draws nothing.
    private static readonly Dictionary<string, int> Lengths = new(StringComparer.Ordinal) { ["DW2"] = 2, ["FontBBox"] = 4, ["FontMatrix"] = 6 };

    /// <summary>An entry made of numbers and booleans, in lists or not; null for any other value.</summary>
    public PdfObject? Numbers(PdfDictionary source, string key) =>
        Numbers(Get(source, key), 0) is var value && value is PdfArray list && Lengths.TryGetValue(key, out var length) && list.Count > length ? new PdfArray(list.Items.Take(length)) : value;

    private PdfObject? Numbers(PdfObject? value, int depth) => value switch
    {
        PdfNumber or PdfBoolean => value,
        PdfArray array when depth < 4 => new PdfArray(array.Items.Select(i => Numbers(Resolve(i), depth + 1)).OfType<PdfObject>()),
        _ => null,
    };
}

/// <summary>The names the format gives a meaning to, where drawing needs one.</summary>
internal static class DisplayedNames
{
    public static readonly HashSet<string> Intents = new(StringComparer.Ordinal) { "AbsoluteColorimetric", "RelativeColorimetric", "Saturation", "Perceptual" };

    public static readonly HashSet<string> MaskKinds = new(StringComparer.Ordinal) { "Alpha", "Luminosity" };

    public static readonly HashSet<string> BlendModes = new(StringComparer.Ordinal)
    {
        "Normal", "Compatible", "Multiply", "Screen", "Overlay", "Darken", "Lighten", "ColorDodge", "ColorBurn", "HardLight", "SoftLight", "Difference", "Exclusion", "Hue", "Saturation", "Color", "Luminosity",
    };

    public static readonly HashSet<string> DeviceSpaces = new(StringComparer.Ordinal) { "DeviceGray", "DeviceRGB", "DeviceCMYK", "Pattern", "G", "RGB", "CMYK" };

    public static readonly HashSet<string> Colorants = new(StringComparer.Ordinal) { "All", "None", "Cyan", "Magenta", "Yellow", "Black" };

    public static readonly HashSet<string> Encodings = new(StringComparer.Ordinal) { "WinAnsiEncoding", "MacRomanEncoding", "MacExpertEncoding", "StandardEncoding", "PDFDocEncoding" };

    /// <summary>What the strings of a character map may say: who defined a character collection, and which.</summary>
    public static readonly HashSet<string> Collections = new(StringComparer.Ordinal) { "Adobe", "Identity", "UCS", "Japan1", "Japan2", "GB1", "CNS1", "Korea1", "KR" };
}
