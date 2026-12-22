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

    /// <summary>The number of components of a colour space, null when it cannot be told.</summary>
    public int? Components(PdfObject? value, int depth = 0) => value switch
    {
        PdfName { Value: "DeviceGray" or "G" or "CalGray" } => 1,
        PdfName { Value: "DeviceRGB" or "RGB" or "CalRGB" } => 3,
        PdfName { Value: "DeviceCMYK" or "CMYK" } => 4,
        PdfArray { Count: > 0 } array when depth < MaxDepth => (objects.Resolve(array[0]) as PdfName)?.Value switch
        {
            "ICCBased" when array.Count > 1 && objects.Resolve(array[1]) is PdfStream profile && objects.Get(profile, "N") is PdfNumber n => n.IntValue,
            "CalGray" or "Indexed" or "I" or "Separation" => 1,
            "CalRGB" or "Lab" => 3,
            "DeviceN" when array.Count > 1 && objects.Resolve(array[1]) is PdfArray inks => inks.Count,
            _ => Components(objects.Resolve(array[0]), depth + 1),
        },
        _ => null,
    };

    private PdfObject? Family(string family, PdfArray array, PdfDictionary? resources, int depth)
    {
        PdfObject? Part(int index) => index < array.Count ? objects.Resolve(array[index]) : null;
        PdfObject Named(params PdfObject?[] parts) => new PdfArray([PdfName.Of(family), .. parts.Select(p => p ?? PdfNull.Instance)]);
        switch (family)
        {
            case "ICCBased" when Part(1) is PdfStream profile:
                return Named(objects.Once(profile, null, () => objects.Copied(objects.Data.Profile(profile), profile, "N", "Range").Set("Alternate", Space(objects.Get(profile, "Alternate"), resources, depth + 1))));
            case "CalGray" or "CalRGB" or "Lab" when Part(1) is PdfDictionary parameters:
                return Named(objects.Copied(new PdfDictionary(), parameters, "WhitePoint", "BlackPoint", "Gamma", "Matrix", "Range"));
            case "Indexed" or "I" when Part(2) is PdfNumber high:
                var table = Part(3) switch { PdfString text => text.Bytes, PdfStream stream => objects.Context.Store.ReadBytes(stream, out _) ?? [], _ => [] };
                return Named(Space(Part(1), resources, depth + 1), high, Cut(table, high, Components(Part(1)) ?? 4));
            case "Separation":
                return Named(Ink(Part(1)), Space(Part(2), resources, depth + 1), Function(Part(3)));
            case "DeviceN" when Part(1) is PdfArray inks:
                return Named(new PdfArray(inks.Items.Select(i => Ink(objects.Resolve(i)))), Space(Part(2), resources, depth + 1), Function(Part(3)));
            case "Pattern":
                return Named(Space(Part(1), resources, depth + 1));
            default:
                return Space(PdfName.Of(family), resources, depth + 1);
        }
    }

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
            var copy = function is not PdfStream stream ? new PdfDictionary() : objects.Get(function, "FunctionType") is PdfNumber { Value: 4 } ? objects.Data.Calculation(stream) : objects.Data.Clean(stream);
            objects.Copied(copy, function, "FunctionType", "Domain", "Range", "Size", "BitsPerSample", "Order", "Encode", "Decode", "C0", "C1", "N", "Bounds");
            return copy.Set("Functions", Function(objects.Get<PdfArray>(function, "Functions"), depth + 1));
        });
    }

    /// <summary>A transfer function: a function, a list of four, or a name.</summary>
    public PdfObject? Transfer(PdfObject? value) => Function(value);
}
