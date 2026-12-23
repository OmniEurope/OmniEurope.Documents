// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>The resources of a content stream being rewritten: those of the source, the drawings and graphics states
/// that stand for the ones an area met, and what no longer belongs there.</summary>
internal sealed class RedactionResources(PdfObjectStore store, PdfDictionary? source)
{
    private readonly Dictionary<string, PdfObject> _drawings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PdfObject> _states = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Name, PdfObject Value), string> _names = [];
    private readonly HashSet<string> _replacedDrawings = new(StringComparer.Ordinal);
    private readonly HashSet<string> _removedPatterns = new(StringComparer.Ordinal);

    /// <summary>Adds the drawing that takes the place of <paramref name="name"/> somewhere; returns its new name.</summary>
    public string AddDrawing(string name, PdfObject drawing) => Add(name, drawing, "XObject", _drawings);

    /// <summary>Adds the graphics state that takes the place of <paramref name="name"/> somewhere; returns its new name.</summary>
    public string AddState(string name, PdfObject state) => Add(name, state, "ExtGState", _states);

    /// <summary>Notes a drawing replaced or removed at one place: it leaves when no other place draws it.</summary>
    public void ReplacedDrawing(string name) => _replacedDrawings.Add(name);

    public void RemovePattern(string name) => _removedPatterns.Add(name);

    public bool IsRemovedPattern(string name) => _removedPatterns.Contains(name);

    // A name no resource of the category has: a file redacted before already has names of this form.
    private string Add(string name, PdfObject value, string category, Dictionary<string, PdfObject> added)
    {
        if (_names.TryGetValue((name, value), out var known))
        {
            return known;
        }

        var existing = store.Get<PdfDictionary>(source, category);
        for (var number = added.Count + 1; ; number++)
        {
            var fresh = name + "_R" + number.ToString(CultureInfo.InvariantCulture);
            if (!added.ContainsKey(fresh) && existing?.ContainsKey(fresh) != true)
            {
                added[fresh] = value;
                _names[(name, value)] = fresh;
                return fresh;
            }
        }
    }

    /// <summary>The resources of the rewritten <paramref name="content"/>; the very source when nothing changed.</summary>
    public PdfDictionary? Patched(IEnumerable<ContentOperation> content)
    {
        // A drawing replaced or removed everywhere it was used leaves the resources, so its original is not written.
        var drawn = Drawn(content);
        var unused = _replacedDrawings.Where(n => !drawn.Contains(n)).ToHashSet(StringComparer.Ordinal);
        if (_drawings.Count + _states.Count + unused.Count + _removedPatterns.Count == 0)
        {
            return source;
        }

        var resources = Copied(source);
        if (_removedPatterns.Count > 0)
        {
            resources.Set("Pattern", Category("Pattern", [], _removedPatterns));
        }

        if (_states.Count > 0)
        {
            resources.Set("ExtGState", Category("ExtGState", _states, []));
        }

        return resources.Set("XObject", Category("XObject", _drawings, unused));
    }

    /// <summary>The page resources a form without its own inherited, keeping only the drawings the rewritten form uses:
    /// the page's entries for the form itself and for drawings the page replaced would otherwise carry the originals,
    /// with the text and pixels that were removed, into the output.</summary>
    public static PdfDictionary? DrawnOnly(PdfObjectStore store, PdfDictionary? resources, byte[] content)
    {
        if (store.Get<PdfDictionary>(resources, "XObject") is not { } drawings)
        {
            return resources;
        }

        var drawn = Drawn(ContentStreamReader.Read(content));
        return Copied(resources).Set("XObject", Where(drawings, drawn.Contains));
    }

    /// <summary>A new dictionary with the entries of another, empty for none.</summary>
    public static PdfDictionary Copied(PdfDictionary? dictionary) => Where(dictionary, _ => true);

    private PdfDictionary Category(string category, Dictionary<string, PdfObject> added, HashSet<string> removed) =>
        added.Aggregate(Where(store.Get<PdfDictionary>(source, category), n => !removed.Contains(n)), (d, e) => d.Set(e.Key, e.Value));

    private static PdfDictionary Where(PdfDictionary? dictionary, Func<string, bool> keeps) =>
        (dictionary?.Entries ?? []).Where(e => keeps(e.Key)).Aggregate(new PdfDictionary(), (d, e) => d.Set(e.Key, e.Value));

    private static HashSet<string> Drawn(IEnumerable<ContentOperation> content) =>
        content.Where(o => o.Operator == "Do" && o.Operands.Count > 0).Select(o => o.Operands[0]).OfType<PdfName>().Select(n => n.Value).ToHashSet(StringComparer.Ordinal);
}
