// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using LyraEuropa.Documents.Pdf.Objects;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>Rebuilds colour spaces and the functions that compute colours, with what drawing uses: a spot ink loses its
/// name, a colour profile the texts that describe it.</summary>
internal sealed class DisplayedColors(DisplayedObjects objects)
{
    private const int MaxDepth = 8;
    private readonly Dictionary<string, string> _inks = new(StringComparer.Ordinal);

    /// <summary>A colour space; a name is looked up in <paramref name="resources"/>. Null when it is none.</summary>
    public PdfObject? Space(PdfObject? value, PdfDictionary? resources, int depth = 0)
    {
        if (value is PdfName name)
        {
            return DisplayedNames.DeviceSpaces.Contains(name.Value) ? name
                : depth < MaxDepth ? Space(objects.Get(objects.Get<PdfDictionary>(resources, "ColorSpace"), name.Value), resources, depth + 1) : null;
        }

        if (value is not PdfArray { Count: > 0 } array || objects.Resolve(array[0]) is not PdfName family || depth >= MaxDepth)
        {
            return null;
        }

        return array.Count == 1 ? Space(family, resources, depth + 1) : objects.Once(array, null, () => Family(family.Value, array, resources, depth) ?? PdfNull.Instance);
    }

    /// <summary>The colour space of an inline image that is not a name: a palette of device colours.</summary>
    public PdfObject? Palette(PdfObject? value) => value is PdfArray { Count: 4 } array && array[0] is PdfName { Value: "I" or "Indexed" } family && array[1] is PdfName space
        && DisplayedNames.DeviceSpaces.Contains(space.Value) && array[2] is PdfNumber high && array[3] is PdfString table
            ? new PdfArray(family, space, high, Cut(table.Bytes, high, Components(space) ?? 4))
            : null;

    // The number of components of the colour spaces that always have the same.
    private static readonly Dictionary<string, int> Counts = new(StringComparer.Ordinal)
    {
        ["DeviceGray"] = 1, ["G"] = 1, ["CalGray"] = 1, ["Indexed"] = 1, ["I"] = 1, ["Separation"] = 1,
        ["DeviceRGB"] = 3, ["RGB"] = 3, ["CalRGB"] = 3, ["Lab"] = 3, ["DeviceCMYK"] = 4, ["CMYK"] = 4,
    };

    /// <summary>The number of components of a colour space, null when it cannot be told.</summary>
    public int? Components(PdfObject? value)
    {
        var array = value as PdfArray;
        var family = array is { Count: > 0 } ? objects.Resolve(array[0]) as PdfName : value as PdfName;
        if (family is null || Counts.TryGetValue(family.Value, out var count))
        {
            return family is null ? null : Counts[family.Value];
        }

        return array is { Count: > 1 } ? objects.Resolve(array[1]) switch
        {
            PdfStream profile when family.Value == "ICCBased" && objects.Get(profile, "N") is PdfNumber n => n.IntValue,
            PdfArray inks when family.Value == "DeviceN" => inks.Count,
            _ => null,
        }
        : null;
    }

    private PdfObject? Family(string family, PdfArray array, PdfDictionary? resources, int depth)
    {
        PdfObject? Part(int index) => index < array.Count ? objects.Resolve(array[index]) : null;
        PdfObject Named(params PdfObject?[] parts) => new PdfArray([PdfName.Of(family), .. parts.Select(p => p ?? PdfNull.Instance)]);
        return family switch
        {
            "ICCBased" when Part(1) is PdfStream profile => Named(Profile(profile, resources, depth)),
            "CalGray" or "CalRGB" or "Lab" when Part(1) is PdfDictionary parameters => Named(objects.Copied(new PdfDictionary(), parameters, "WhitePoint", "BlackPoint", "Gamma", "Matrix", "Range")),
            "Indexed" or "I" when Part(2) is PdfNumber high => Named(Space(Part(1), resources, depth + 1), high, Cut(Table(Part(3)), high, Components(Part(1)) ?? 4)),
            "Separation" or "DeviceN" => Named(Inks(Part(1)), Space(Part(2), resources, depth + 1), Function(Part(3))),
            "Pattern" => Named(Space(Part(1), resources, depth + 1)),
            _ => Space(PdfName.Of(family), resources, depth + 1),
        };
    }

    private PdfObject Profile(PdfStream profile, PdfDictionary? resources, int depth) =>
        objects.Once(profile, null, () => objects.Copied(objects.Data.Profile(profile), profile, "N", "Range").Set("Alternate", Space(objects.Get(profile, "Alternate"), resources, depth + 1)));

    private byte[] Table(PdfObject? value) => value switch
    {
        PdfString text => text.Bytes,
        PdfStream stream => objects.Context.Store.ReadBytes(stream, out _) ?? [],
        _ => [],
    };

    private PdfObject Inks(PdfObject? value) => value is PdfArray inks ? new PdfArray(inks.Items.Select(i => Ink(objects.Resolve(i)))) : Ink(value);

    // The colours the indexes can name, no more; a table can still spell a text.
    private PdfString Cut(byte[] table, PdfNumber high, int components)
    {
        var colors = new PdfString(table[..Math.Min(table.Length, (Math.Clamp(high.IntValue, 0, 255) + 1) * components)], hex: true);
        objects.Context.Check(colors.ToText(), objects.Page, onlyCertain: true);
        return colors;
    }

    // The inks of a printing press have a meaning for viewers; any other name is chosen by who made the document.
    private PdfName Ink(PdfObject? value)
    {
        var name = (value as PdfName)?.Value ?? "None";
        if (DisplayedNames.Colorants.Contains(name))
        {
            return PdfName.Of(name);
        }

        if (!_inks.TryGetValue(name, out var fresh))
        {
            objects.Losses.Add(RedactGapCodes.RedactResourceNamesRemoved);
            _inks[name] = fresh = "Spot" + (_inks.Count + 1).ToString(CultureInfo.InvariantCulture);
        }

        return PdfName.Of(fresh);
    }

    /// <summary>A function, or a list of them.</summary>
    public PdfObject? Function(PdfObject? value, int depth = 0)
    {
        if (value is PdfArray several && depth < MaxDepth)
        {
            return new PdfArray(several.Items.Select(f => Function(objects.Resolve(f), depth + 1)).OfType<PdfObject>());
        }

        if (value is PdfName)
        {
            return value is PdfName { Value: "Identity" or "Default" } ? value : null;
        }

        return value is not PdfDictionary function || depth >= MaxDepth ? null : objects.Once(function, null, () =>
        {
            var copy = function is not PdfStream stream ? new PdfDictionary() : objects.Get(function, "FunctionType") is PdfNumber { Value: 4 } ? objects.Data.Calculation(stream) : objects.Data.Samples(stream, SampleLength(stream));
            objects.Copied(copy, function, "FunctionType", "Domain", "Range", "Size", "BitsPerSample", "Order", "Encode", "Decode", "C0", "C1", "N", "Bounds");
            return copy.Set("Functions", Function(objects.Get<PdfArray>(function, "Functions"), depth + 1));
        });
    }

    // The bytes the samples of a function take, the largest number when that cannot be told.
    private long SampleLength(PdfStream function)
    {
        var sizes = (objects.Get<PdfArray>(function, "Size")?.Items ?? []).Select(s => PdfNumber.ValueOf(objects.Resolve(s))).ToList();
        var bits = sizes.Aggregate(PdfNumber.ValueOf(objects.Get(function, "BitsPerSample")) * ((objects.Get<PdfArray>(function, "Range")?.Count ?? 0) / 2), (product, size) => product * size);
        return sizes.Count > 0 && bits is > 0 and < int.MaxValue ? (long)Math.Ceiling(bits / 8) : long.MaxValue;
    }

    /// <summary>A transfer function: a function, a list of four, or a name.</summary>
    public PdfObject? Transfer(PdfObject? value) => Function(value);
}
