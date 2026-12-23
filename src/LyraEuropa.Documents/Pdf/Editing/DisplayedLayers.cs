// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>Tells which layers (optional content) a viewer hides when it opens the document: the new file has no layers,
/// so what they hide is left out and what they show is drawn for good.</summary>
internal sealed class DisplayedLayers
{
    private const int MaxDepth = 16;
    private readonly PdfObjectStore _store;
    private readonly HashSet<PdfObject> _listedOff = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<PdfObject> _listedOn = new(ReferenceEqualityComparer.Instance);
    private readonly bool _offByDefault;

    public DisplayedLayers(PdfObjectStore store)
    {
        _store = store;
        var configuration = store.Get<PdfDictionary>(store.Get<PdfDictionary>(store.Catalog, "OCProperties"), "D");
        _offByDefault = store.Get(configuration, "BaseState") is PdfName { Value: "OFF" };
        _listedOff.UnionWith(Groups(store.Get(configuration, "OFF")));
        _listedOn.UnionWith(Groups(store.Get(configuration, "ON")));
        foreach (var usage in Groups(store.Get(configuration, "AS")).Where(u => store.Get(u, "Event") is PdfName { Value: "View" } && Names(u["Category"]).Contains("View")))
        {
            Follow(Groups(usage["OCGs"]));
        }
    }

    // Layers whose state on a screen is what they say themselves, whatever the lists.
    private void Follow(IEnumerable<PdfDictionary> layers)
    {
        foreach (var layer in layers)
        {
            var state = _store.Get(_store.Get<PdfDictionary>(_store.Get<PdfDictionary>(layer, "Usage"), "View"), "ViewState");
            if (state is PdfName { Value: "ON" or "OFF" } name)
            {
                var (on, off) = name.Value == "ON" ? (_listedOn, _listedOff) : (_listedOff, _listedOn);
                on.Add(layer);
                off.Remove(layer);
            }
        }
    }

    private IEnumerable<string> Names(PdfObject? value) => (_store.Resolve(value) is PdfArray several ? several.Items.Select(_store.Resolve) : [_store.Resolve(value)]).OfType<PdfName>().Select(n => n.Value);

    /// <summary>Whether something was left out because its layer is hidden.</summary>
    public bool HasHidden { get; private set; }

    /// <summary>Whether what belongs to a layer, or to a set of layers, is hidden; false for no layer.</summary>
    public bool Hides(PdfObject? layer)
    {
        var hides = _store.Resolve(layer) is PdfDictionary dictionary && !IsShown(dictionary, 0);
        HasHidden |= hides;
        return hides;
    }

    private IEnumerable<PdfDictionary> Groups(PdfObject? value) => _store.Resolve(value) switch
    {
        PdfArray several => several.Items.Select(_store.Resolve).OfType<PdfDictionary>(),
        PdfDictionary one => [one],
        _ => [],
    };

    private bool IsShown(PdfDictionary layer, int depth)
    {
        if (_store.Get(layer, "Type") is not PdfName { Value: "OCMD" })
        {
            return _offByDefault ? _listedOn.Contains(layer) : !_listedOff.Contains(layer);
        }

        if (_store.Get<PdfArray>(layer, "VE") is { Count: > 1 } expression)
        {
            return Evaluated(expression, depth);
        }

        var shown = Groups(layer["OCGs"]).Select(g => IsShown(g, depth + 1)).ToList();
        return shown.Count == 0 || (_store.Get(layer, "P") as PdfName)?.Value switch
        {
            "AllOn" => shown.TrueForAll(s => s),
            "AnyOff" => shown.Contains(false),
            "AllOff" => !shown.Contains(true),
            _ => shown.Contains(true),
        };
    }

    // [/And ...], [/Or ...] or [/Not x] of layers and other expressions.
    private bool Evaluated(PdfArray expression, int depth)
    {
        var operands = depth > MaxDepth ? [] : expression.Items.Skip(1).Select(_store.Resolve)
            .Select(o => o switch { PdfArray inner => Evaluated(inner, depth + 1), PdfDictionary group => IsShown(group, depth + 1), _ => true }).ToList();
        return (_store.Resolve(expression[0]) as PdfName)?.Value switch
        {
            "Not" => !operands.Contains(true),
            "Or" => operands.Count == 0 || operands.Contains(true),
            _ => !operands.Contains(false),
        };
    }
}
