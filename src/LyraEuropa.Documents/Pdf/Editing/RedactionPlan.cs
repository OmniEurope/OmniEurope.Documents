// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Internal;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// The pages as they will be written: each page with areas is rewritten, then all of them are followed to tell what
/// is still drawn. What the redaction removed from, and what nothing draws, leaves the document; what it removed at one
/// place and is still drawn at another stays and is reported.
/// </summary>
internal sealed class RedactionPlan
{
    private static readonly HashSet<string> VectorOperators = new(StringComparer.Ordinal) { "m", "l", "c", "v", "y", "re", "sh" };

    private readonly RedactionContext _context;
    private readonly RedactionAnnotations _annotations;
    private readonly Dictionary<PdfPage, PageCopy> _pages = [];
    private readonly HashSet<PdfObject> _keptParts = new(ReferenceEqualityComparer.Instance);

    /// <exception cref="PdfRedactionException">Text of a page with areas is shown with a font that cannot be resolved.</exception>
    public RedactionPlan(PdfDocument document, IReadOnlyDictionary<int, List<PdfRectangle>> areas, RedactionContext context)
    {
        _context = context;
        _annotations = new RedactionAnnotations(document.Store, document.Pages, areas, context.Removed);
        foreach (var page in document.Pages)
        {
            _pages[page] = areas.GetValueOrDefault(page.Number) is { Count: > 0 } pageAreas ? Rewrite(page, pageAreas) : Untouched(page);
        }
    }

    /// <summary>A page to write: its entries and resources, null for those of the source, and its content.</summary>
    public sealed record PageCopy(PdfDictionary? Entries, PdfDictionary? Resources, byte[] Content, bool Complete);

    public PageCopy this[PdfPage page] => _pages[page];

    public int RemovedAnnotations => _annotations.Removed;

    private PdfObjectStore Store => _context.Store;

    private PageCopy Untouched(PdfPage page)
    {
        var (content, parts, unreadable) = page.ReadContents();
        _keptParts.UnionWith(parts.Select(p => p.Stream));
        return new PageCopy(null, page.Resources, content, unreadable == 0);
    }

    private PageCopy Rewrite(PdfPage page, List<PdfRectangle> areas)
    {
        var (content, parts, unreadable) = page.ReadContents();
        if (unreadable > 0)
        {
            _context.Gaps.Add(DocumentGap.Of(RedactGapCodes.RedactUnreadableContentLeftOut));
        }

        _context.Areas = areas;
        _context.Edits.Clear();
        var rewritten = RedactionRewriter.Rewrite(_context, content, page.Resources, Text.Matrix.Identity, 0);
        TraceParts(parts);
        var body = rewritten?.Content ?? content;
        if (Text.ContentStreamReader.Read(body).Any(o => VectorOperators.Contains(o.Operator)))
        {
            _context.Gaps.Add(DocumentGap.Of(RedactGapCodes.RedactVectorsPaintedOver));
        }

        // The thumbnail is a picture of the page before redaction, and its associated files hold its content in another form.
        var entries = page.Dictionary.Entries.Where(e => e.Key is not ("Thumb" or "AF")).Aggregate(new PdfDictionary(), (d, e) => d.Set(e.Key, e.Value));
        foreach (var beside in new[] { "Thumb", "AF" }.Select(key => Store.Get(page.Dictionary, key)).OfType<PdfObject>())
        {
            RemoveBeside(beside);
        }

        entries.Set("Contents", _context.Traces.Add(RedactionContext.Compressed(Painted(body, areas, _context.Fill)))).Set("Annots", _annotations.Kept(page));
        return new PageCopy(entries, rewritten?.Resources ?? page.Resources, body, true);
    }

    private void RemoveBeside(PdfObject beside)
    {
        _context.Traces.RemovedPart(beside);
        foreach (var file in (beside is PdfArray array ? array.Items : [beside]).Select(Store.Resolve).OfType<PdfDictionary>().SelectMany(Usage().FileObjects))
        {
            _context.Traces.RemovedPart(file);
        }
    }

    // Pages may share streams of their content: each one becomes what the changes inside it make of it.
    private void TraceParts(IReadOnlyList<(PdfStream Stream, long End)> parts)
    {
        long start = 0;
        foreach (var (stream, end) in parts)
        {
            var edits = _context.Edits.Where(e => e.Start < end && e.End > start).Select(e => FormattableString.Invariant($"{e.Start - start} {e.Replacement}")).ToList();
            if (edits.Count == 0)
            {
                _keptParts.Add(stream);
            }
            else
            {
                _context.Traces.RemovedPart(stream, string.Join('\n', edits));
            }

            start = end;
        }
    }

    // The page's own drawing inside q/Q (whatever it leaves in the graphics state), then the areas filled.
    private static byte[] Painted(byte[] content, List<PdfRectangle> areas, PdfColor fill)
    {
        var rgb = FormattableString.Invariant($"{fill.R / 255.0:0.###} {fill.G / 255.0:0.###} {fill.B / 255.0:0.###} rg\n");
        var rectangles = string.Concat(areas.Select(a => FormattableString.Invariant($"{a.Left:0.###} {a.Bottom:0.###} {a.Width:0.###} {a.Height:0.###} re\n")));
        return [.. "q\n"u8, .. content, .. "\nQ\nq\n"u8, .. System.Text.Encoding.ASCII.GetBytes(rgb + rectangles + "f\nQ\n")];
    }

    private RedactionUsage Usage() => new(Store, _context.Traces.Copies, _context.Font);

    /// <summary>Tells the copier what leaves, and records the gaps of what stays; <paramref name="readsPages"/> looks
    /// for the text asked for in the text of the pages too.</summary>
    public void Prepare(PdfObjectCopier copier, bool readsPages)
    {
        var usage = Usage();
        foreach (var (page, copy) in _pages)
        {
            var reading = (readsPages ? RedactionReading.Page : RedactionReading.None) | (copy.Entries is null ? RedactionReading.None : RedactionReading.Operands);
            usage.Page(copy.Content, copy.Complete, copy.Resources, reading);
            foreach (var annotation in _annotations.Shown(page))
            {
                usage.Annotation(annotation, copy.Resources);
            }
        }

        // What nothing draws may still hold the replacement texts of what was removed.
        _context.ReplacementProperties.UnionWith(usage.Properties.Where(p => !usage.Drawn.Contains(p) && RedactionRewriter.HasReplacementText(p)));
        foreach (var properties in _context.ReplacementProperties)
        {
            copier.Replace(properties, RedactionRewriter.WithoutReplacementText(properties));
        }

        foreach (var (field, emptied) in _annotations.Emptied)
        {
            copier.Replace(field, emptied);
        }

        var removed = RemovedObjects();
        copier.Purge(_annotations.Purged);
        copier.Purge(DocumentStructures());
        copier.Purge(FollowAlternates(usage, removed));
        copier.Purge(removed.Concat(usage.Named).Where(o => !usage.Drawn.Contains(o) && !_keptParts.Contains(o)));
        ReportRemains(usage, removed);
    }

    // Everything the redaction removed something from: what it rewrote, and what it removed whole with all that draws.
    private HashSet<PdfObject> RemovedObjects()
    {
        var removed = new HashSet<PdfObject>(_context.Traces.Sources, ReferenceEqualityComparer.Instance);
        var whole = Usage();
        foreach (var (drawing, resources) in _context.Traces.Whole)
        {
            whole.Drawing(drawing, resources);
        }

        foreach (var annotation in _annotations.Touched)
        {
            foreach (var form in whole.Appearances(annotation).ToList())
            {
                whole.Drawing(form, null);
            }

            removed.UnionWith(whole.AttachedFile(annotation));
        }

        // The letters of a Type 3 font are shapes, like those of any font: they are not what was removed.
        removed.UnionWith(whole.Drawn.OfType<PdfStream>().Where(o => !whole.Glyphs.Contains(o)));
        removed.UnionWith(whole.Alternates.Select(a => a.Image));
        return removed;
    }

    // An alternate of an image that shows a removed one leaves; any other counts as drawn.
    private static List<PdfObject> FollowAlternates(RedactionUsage usage, HashSet<PdfObject> removed)
    {
        usage.Drawn.UnionWith(usage.Alternates.Where(a => !removed.Contains(a.Image)).Select(a => a.Image));
        return usage.Alternates.Where(a => removed.Contains(a.Image)).Select(a => (PdfObject)a.Alternate).ToList();
    }

    // The structures of the whole document, which the new file has not: an action or a signature can still lead to them.
    private IEnumerable<PdfObject> DocumentStructures() =>
        new[] { "StructTreeRoot", "Outlines", "Names", "Dests", "AcroForm", "Threads" }.Select(key => Store.Get(Store.Catalog, key)).OfType<PdfObject>().Append(Store.Catalog);

    private void ReportRemains(RedactionUsage usage, HashSet<PdfObject> removed)
    {
        var copies = _context.Traces.Copies;
        bool Kept(PdfObject value) => _keptParts.Contains(value) || usage.Drawn.Contains(copies.TryGetValue(value, out var copy) ? copy : value);
        if (removed.Any(o => _context.Traces.Remains(o, Kept)) || HasTwin(usage, removed))
        {
            _context.Gaps.Add(DocumentGap.Of(RedactGapCodes.RedactContentStillDrawnElsewhere));
        }

        if (usage.PageText.Any(_context.Removed.IsTargetedIn) || usage.HiddenText.Any(_context.Removed.IsIn))
        {
            _context.Gaps.Add(DocumentGap.Of(RedactGapCodes.RedactTextRemainsElsewhere));
        }

        if (usage.Unreadable)
        {
            _context.Gaps.Add(DocumentGap.Of(RedactGapCodes.RedactUnreadableContentKept));
        }
    }

    // A drawing still used may be another object with the very bytes of a removed one.
    private static bool HasTwin(RedactionUsage usage, HashSet<PdfObject> removed)
    {
        var byLength = removed.OfType<PdfStream>().Where(IsDrawing).ToLookup(s => s.Data.Length);
        return byLength.Count > 0 && usage.Drawn.OfType<PdfStream>().Where(s => IsDrawing(s) && !removed.Contains(s))
            .Any(s => byLength[s.Data.Length].Any(r => r.Data.AsSpan().SequenceEqual(s.Data)));
    }

    private static bool IsDrawing(PdfStream stream) => stream.Data.Length > 0 && stream["Subtype"] is PdfName { Value: "Image" or "Form" };
}
