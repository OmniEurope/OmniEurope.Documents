// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// Decides which annotations leave with the areas: those whose rectangle meets one, then those that only exist for
/// them (the pop-up window of a note, the replies to it), wherever they lie. The form fields above a removed widget
/// leave too unless another widget still shows them.
/// </summary>
internal sealed class RedactionAnnotations
{
    private const int MaxDepth = 64;
    private static readonly string[] ValueKeys = ["V", "DV", "RV", "Opt", "I"];

    private readonly PdfObjectStore _store;
    private readonly RemovedText _removed;
    private readonly Dictionary<PdfPage, List<(PdfObject Item, PdfDictionary? Annotation, bool Touched)>> _pages = [];
    private readonly HashSet<PdfObject> _shown = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfDictionary, bool> _hasShown = new(ReferenceEqualityComparer.Instance);

    public RedactionAnnotations(PdfObjectStore store, IReadOnlyList<PdfPage> pages, IReadOnlyDictionary<int, List<PdfRectangle>> areas, RemovedText removed)
    {
        (_store, _removed) = (store, removed);
        foreach (var page in pages)
        {
            var pageAreas = areas.GetValueOrDefault(page.Number) ?? [];
            _pages[page] = (store.Get<PdfArray>(page.Dictionary, "Annots")?.Items ?? [])
                .Select(item => (item, store.Resolve(item) as PdfDictionary)).Select(a => (a.item, a.Item2, Meets(a.Item2, pageAreas))).ToList();
        }

        // An annotation two pages list stays on the one where no area meets it.
        var all = _pages.Values.SelectMany(p => p).Where(a => a.Annotation is not null).ToList();
        var kept = all.Where(a => !a.Touched).Select(a => a.Annotation!).ToHashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        Touched = all.Where(a => a.Touched).Select(a => a.Annotation!).ToHashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        FollowRelations(all.Select(a => a.Annotation!), Touched.Where(a => !kept.Contains(a)));
        _shown.UnionWith(kept.Where(a => !Purged.Contains(a)));
        foreach (var annotation in Touched.ToList())
        {
            Note(annotation);
            NoteOwner(annotation);
            RemoveFields(annotation);
        }
    }

    /// <summary>The annotations an area meets.</summary>
    public HashSet<PdfDictionary> Touched { get; }

    /// <summary>The annotations taken off a page, with its number.</summary>
    public IEnumerable<(PdfDictionary Annotation, int Page)> Gone =>
        _pages.SelectMany(p => p.Value.Where(a => a.Annotation is not null && !Stays(a.Annotation, a.Touched)).Select(a => (a.Annotation!, p.Key.Number)));

    /// <summary>The annotations and fields that leave the document.</summary>
    public HashSet<PdfObject> Purged { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>The fields that stay without their value: buttons one of whose choices was removed.</summary>
    public Dictionary<PdfDictionary, PdfDictionary> Emptied { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>The number of annotations taken off the pages.</summary>
    public int Removed => _pages.Values.Sum(p => p.Count(a => !Stays(a.Annotation, a.Touched)));

    /// <summary>The annotation list of a page, null when it has none.</summary>
    public PdfArray? Kept(PdfPage page) =>
        _store.Get<PdfArray>(page.Dictionary, "Annots") is null ? null : new PdfArray(_pages[page].Where(a => Stays(a.Annotation, a.Touched)).Select(a => a.Item));

    /// <summary>The annotations a page keeps.</summary>
    public IEnumerable<PdfDictionary> Shown(PdfPage page) => _pages[page].Where(a => a.Annotation is not null && Stays(a.Annotation, a.Touched)).Select(a => a.Annotation!);

    private bool Stays(PdfDictionary? annotation, bool touched) => !touched && (annotation is null || !Purged.Contains(annotation));

    private bool Meets(PdfDictionary? annotation, List<PdfRectangle> areas)
    {
        if (areas.Count == 0 || _store.Get<PdfArray>(annotation, "Rect") is not { Count: 4 } r)
        {
            return false;
        }

        var box = new PdfRectangle(Number(r[0]), Number(r[1]), Number(r[2]), Number(r[3])).Normalize();
        return areas.Any(a => RedactionContext.Touches(a, box));
    }

    private double Number(PdfObject value) => PdfNumber.ValueOf(_store.Resolve(value));

    // A pop-up shows the text of its parent and a reply answers it: neither has a meaning, nor a text, without it. A
    // member of a group is a drawing of its own and only loses its link to the removed one.
    private void FollowRelations(IEnumerable<PdfDictionary> annotations, IEnumerable<PdfDictionary> removed)
    {
        var dependents = new Dictionary<PdfObject, List<PdfDictionary>>(ReferenceEqualityComparer.Instance);
        void Depends(PdfDictionary annotation, PdfObject? on)
        {
            if (on is not null)
            {
                (dependents.TryGetValue(on, out var list) ? list : dependents[on] = []).Add(annotation);
            }
        }

        foreach (var annotation in annotations)
        {
            if (_store.Get(annotation, "RT") is not PdfName { Value: "Group" })
            {
                Depends(annotation, _store.Get(annotation, "IRT"));
            }

            if (_store.Get<PdfDictionary>(annotation, "Popup") is { } popup)
            {
                Depends(popup, annotation);
            }

            if (_store.Get(annotation, "Subtype") is PdfName { Value: "Popup" })
            {
                Depends(annotation, _store.Get(annotation, "Parent"));
            }
        }

        var pending = new Queue<PdfDictionary>(removed);
        while (pending.TryDequeue(out var annotation))
        {
            if (Purged.Add(annotation))
            {
                Note(annotation);
                (dependents.GetValueOrDefault(annotation) ?? []).ForEach(pending.Enqueue);
            }
        }
    }

    // Everything a removed annotation or field said: its text, plain or rich, its value and its captions. The subject,
    // the author and the target of a link say less: another note can have the same without repeating anything.
    private void Note(PdfDictionary annotation)
    {
        var captions = _store.Get<PdfDictionary>(annotation, "MK");
        foreach (var text in Texts(annotation, "Contents", "V", "DV").Concat(Texts(captions, "CA", "RC", "AC")).Concat(Texts(annotation, "RC", "RV").Select(RedactionTextForms.Plain)))
        {
            _removed.Add(text);
        }

        foreach (var subject in Texts(annotation, "Subj").Where(s => !DefaultSubjects.Contains(s.Trim())))
        {
            _removed.AddHint(subject);
        }

        foreach (var link in Texts(_store.Get<PdfDictionary>(annotation, "A"), "URI"))
        {
            _removed.AddLink(link);
        }

        // The T of a form field is its name.
        if (_store.Get(annotation, "Subtype") is PdfName { Value: not "Widget" })
        {
            foreach (var author in Texts(annotation, "T"))
            {
                _removed.AddAuthor(author);
            }
        }
    }

    // The subjects writers give to a note by themselves, after the tool it was made with.
    private static readonly HashSet<string> DefaultSubjects = new(StringComparer.OrdinalIgnoreCase)
    {
        "Highlight", "Sticky Note", "Note", "Comment", "Comment on Text", "Text Box", "Typewritten Text", "Typewriter", "Callout", "Underline", "Strikethrough", "Cross-Out",
        "Inserted Text", "Replacement Text", "Pencil", "Line", "Arrow", "Rectangle", "Oval", "Ellipse", "Polygon", "Cloud", "Stamp", "Link", "File Attachment",
        "Surligner", "Texte surligné", "Commentaire", "Commentaire sur le texte", "Zone de texte", "Texte de la machine à écrire", "Souligner", "Texte souligné", "Biffer", "Texte barré",
        "Texte inséré", "Texte de remplacement", "Crayon", "Ligne", "Flèche", "Rectangle", "Ovale", "Polygone", "Nuage", "Tampon", "Lien", "Pièce jointe",
    };

    // The texts of some entries: strings, lists of strings, or streams.
    private IEnumerable<string> Texts(PdfDictionary? dictionary, params string[] keys) =>
        keys.Select(key => _store.Get(dictionary, key)).SelectMany(v => v is PdfArray several ? several.Items.Select(_store.Resolve) : [v]).Select(v => v switch
        {
            PdfString text => text.ToText(),
            PdfStream stream when _store.ReadBytes(stream, out _) is { } data => RedactionTextForms.Of(data).Last(),
            _ => string.Empty,
        }).Where(text => text.Length > 0);

    // A removed pop-up showed the text of its note.
    private void NoteOwner(PdfDictionary annotation)
    {
        if (_store.Get(annotation, "Subtype") is PdfName { Value: "Popup" } && _store.Get<PdfDictionary>(annotation, "Parent") is { } note)
        {
            Note(note);
        }
    }

    private void RemoveFields(PdfDictionary annotation)
    {
        if (_store.Get(annotation, "Subtype") is not PdfName { Value: "Widget" } || !Purged.Contains(annotation))
        {
            return;
        }

        var button = FieldType(annotation) == "Btn";
        var field = _store.Get<PdfDictionary>(annotation, "Parent");
        for (var depth = 0; field is not null && depth < MaxDepth; depth++, field = _store.Get<PdfDictionary>(field, "Parent"))
        {
            Note(field);
            if (!HasShownWidget(field, 0))
            {
                Purged.Add(field);
            }
            else if (button && ValueKeys.Any(field.ContainsKey))
            {
                Emptied[field] = field.Entries.Where(e => !ValueKeys.Contains(e.Key)).Aggregate(new PdfDictionary(), (d, e) => d.Set(e.Key, e.Value));
            }

            Purged.UnionWith(Kids(field).Where(k => !k.ContainsKey("T") && !k.ContainsKey("Kids") && !_shown.Contains(k)));
        }
    }

    private string? FieldType(PdfDictionary? field)
    {
        for (var depth = 0; field is not null && depth < MaxDepth; depth++, field = _store.Get<PdfDictionary>(field, "Parent"))
        {
            if (_store.Get(field, "FT") is PdfName type)
            {
                return type.Value;
            }
        }

        return null;
    }

    private IEnumerable<PdfDictionary> Kids(PdfDictionary field) => (_store.Get<PdfArray>(field, "Kids")?.Items ?? []).Select(_store.Resolve).OfType<PdfDictionary>();

    private bool HasShownWidget(PdfDictionary field, int depth)
    {
        if (!_hasShown.TryGetValue(field, out var shown))
        {
            _hasShown[field] = false;
            shown = _shown.Contains(field) || (depth < MaxDepth && Kids(field).Any(k => HasShownWidget(k, depth + 1)));
            _hasShown[field] = shown;
        }

        return shown;
    }
}
