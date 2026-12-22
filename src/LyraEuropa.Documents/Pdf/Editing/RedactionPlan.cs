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
    private readonly RedactionContext _context;
    private readonly IReadOnlyDictionary<int, List<PdfRectangle>> _areas;
    private readonly RedactionAnnotations _annotations;
    private readonly RedactionUsage _usage;
    private readonly Dictionary<PdfPage, PageCopy> _pages = [];
    private readonly Dictionary<PdfStream, byte[]?> _pixels = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfObject, int> _keptParts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfObject, int> _changedParts = new(ReferenceEqualityComparer.Instance);

    /// <exception cref="PdfRedactionException">Text of a page with areas is shown with a font that cannot be resolved.</exception>
    public RedactionPlan(PdfDocument document, IReadOnlyDictionary<int, List<PdfRectangle>> areas, RedactionContext context)
    {
        (_context, _areas) = (context, areas);
        _usage = Usage();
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
        var (content, parts, _, whole) = page.ReadContents();
        foreach (var (stream, _) in parts)
        {
            _keptParts.TryAdd(stream, page.Number);
        }

        return new PageCopy(null, page.Resources, content, whole);
    }

    private PageCopy Rewrite(PdfPage page, List<PdfRectangle> areas)
    {
        _context.Start(page.Number, page.CropBox, areas);
        var (content, parts, _, whole) = page.ReadContents();
        if (!whole)
        {
            _context.Report(RedactGapCodes.RedactUnreadableContentLeftOut);
        }

        var rewritten = RedactionRewriter.Rewrite(_context, Text.ContentStreamReader.Read(content), page.Resources, Text.Matrix.Identity, 0);
        TraceParts(parts);
        var body = rewritten?.Content ?? content;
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
                _keptParts.TryAdd(stream, _context.Page);
            }
            else
            {
                _changedParts.TryAdd(stream, _context.Page);
                _context.Traces.RemovedPart(stream, string.Join('\n', edits));
            }

            start = end;
        }
    }

    /// <summary>The areas of a page.</summary>
    public IReadOnlyList<PdfRectangle> Areas(PdfPage page) => _areas.GetValueOrDefault(page.Number) ?? [];

    /// <summary>Whether a form shows text, and whether it does with the font in force where it is drawn.</summary>
    public (bool Shows, bool Borrows) TextOf(PdfStream form) => _usage.Shows(form) ? (true, _usage.Borrows(form)) : default;

    /// <summary>The annotations of a page that stay.</summary>
    public IEnumerable<PdfDictionary> Shown(PdfPage page) => _annotations.Shown(page);

    /// <summary>The page's own drawing inside q/Q (whatever it leaves in the graphics state), then the areas filled.</summary>
    public static byte[] Painted(byte[] content, IReadOnlyList<PdfRectangle> areas, PdfColor fill)
    {
        if (areas.Count == 0)
        {
            return content;
        }

        var rgb = FormattableString.Invariant($"{fill.R / 255.0:0.###} {fill.G / 255.0:0.###} {fill.B / 255.0:0.###} rg\n");
        var rectangles = string.Concat(areas.Select(a => FormattableString.Invariant($"{a.Left:0.###} {a.Bottom:0.###} {a.Width:0.###} {a.Height:0.###} re\n")));
        return [.. "q\n"u8, .. content, .. "\nQ\nq\n"u8, .. System.Text.Encoding.ASCII.GetBytes(rgb + rectangles + "f\nQ\n")];
    }

    private RedactionUsage Usage() => new(Store, _context.Traces.Copies, _context.Font);

    /// <summary>Tells the copier what leaves, and records the gaps of what stays; <paramref name="readsPages"/> looks
    /// for the text asked for in the text of the pages too, <paramref name="keepsHidden"/> for what the pages still show of what an area removed and what the content holds without showing it.</summary>
    public void Prepare(PdfObjectCopier copier, bool readsPages, bool keepsHidden)
    {
        var usage = _usage;
        foreach (var (page, copy) in _pages)
        {
            usage.CurrentPage = page.Number;
            usage.Page(copy.Content, copy.Complete, copy.Resources, readsPages || keepsHidden ? RedactionReading.Page : RedactionReading.None);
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
        copier.Purge(removed.Concat(usage.Named).Where(o => !usage.Drawn.Contains(o) && !_keptParts.ContainsKey(o)));
        ReportRemains(usage, removed, keepsHidden);
    }

    // Everything the redaction removed something from: what it rewrote, and what it removed whole with all that draws.
    private HashSet<PdfObject> RemovedObjects()
    {
        var removed = new HashSet<PdfObject>(_context.Traces.Sources, ReferenceEqualityComparer.Instance);
        var whole = Usage();
        foreach (var (drawing, (page, resources)) in _context.Traces.Whole)
        {
            whole.CurrentPage = page;
            whole.Drawing(drawing, resources);
            Learn(drawing, resources, page);
        }

        foreach (var (annotation, page) in _annotations.Gone)
        {
            whole.CurrentPage = page;
            foreach (var form in whole.Appearances(annotation).ToList())
            {
                whole.Drawing(form, null);
                Learn(form, null, page);
            }

            removed.UnionWith(_annotations.Touched.Contains(annotation) ? whole.AttachedFile(annotation) : []);
        }

        foreach (var page in whole.Unread.Concat(whole.Unreadable).Concat(whole.WithoutFont))
        {
            _context.Gaps.Add(RedactGapCodes.RedactRemovedTextUnreadable, page);
        }

        foreach (var line in whole.HiddenText.SelectMany(t => t.Text.Split('\n')).Where(line => line.Trim().Length > 1))
        {
            _context.Removed.Add(line);
        }

        // The letters of a Type 3 font are shapes, like those of any font: they are not what was removed.
        removed.UnionWith(whole.Drawn.OfType<PdfStream>().Where(o => !whole.Glyphs.Contains(o)));
        removed.UnionWith(whole.Alternates.Select(a => a.Image));
        return removed;
    }

    // The text a drawing showed, in the lines and words it was seen in, and the texts it held to stand for it.
    private void Learn(PdfStream drawing, PdfDictionary? resources, int page)
    {
        if (Store.Get(drawing, "Subtype") is PdfName { Value: "Image" } || Store.ReadBytes(drawing, out _) is not { } content)
        {
            return;
        }

        var (letters, complete) = Text.TextExtractor.Extract(Store, drawing, resources);
        if (!complete)
        {
            _context.Gaps.Add(RedactGapCodes.RedactRemovedTextUnreadable, page);
        }

        _context.Removed.EndPage();
        foreach (var letter in letters)
        {
            var (sin, cos) = Math.SinCos(letter.Rotation * Math.PI / 180);
            _context.Removed.AddGlyph(letter.Value, (letter.X, letter.Y), (letter.X + (cos * letter.Width), letter.Y + (sin * letter.Width)), letter.FontSize);
        }

        foreach (var held in RedactionHeldText.Read(content).Texts.SelectMany(RedactionTextForms.Of))
        {
            _context.Removed.AddHint(held);
        }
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

    /// <summary>The first page that draws each object written, by its number; what no content draws has none.</summary>
    public Dictionary<int, int> PagesOf(PdfObjectCopier copier)
    {
        var pages = new Dictionary<int, int>();
        foreach (var (source, number) in copier.Copied)
        {
            if (_usage.PageOf(source) is var page and > 0)
            {
                pages[number] = page;
            }
        }

        return pages;
    }

    private void ReportRemains(RedactionUsage usage, HashSet<PdfObject> removed, bool keepsHidden)
    {
        var copies = _context.Traces.Copies;
        PdfObject Written(PdfObject value) => copies.TryGetValue(value, out var copy) ? copy : value;
        bool Kept(PdfObject value) => _keptParts.ContainsKey(value) || usage.Drawn.Contains(Written(value));
        int PageOf(PdfObject value) => _keptParts.TryGetValue(value, out var page) || _changedParts.TryGetValue(value, out page) ? page : usage.PageOf(Written(value));
        foreach (var kept in removed.SelectMany(o => _context.Traces.Remaining(o, Kept)))
        {
            _context.Gaps.Add(RedactGapCodes.RedactContentStillDrawnElsewhere, PageOf(kept));
        }

        foreach (var twin in Twins(usage, removed))
        {
            _context.Gaps.Add(RedactGapCodes.RedactContentStillDrawnElsewhere, usage.PageOf(twin));
        }

        foreach (var (page, text) in usage.PageText)
        {
            _context.CheckPage(text, page);
            _context.CheckShown(text, page);
        }

        foreach (var (page, text) in usage.HiddenText.Concat(_context.UnseenText))
        {
            _context.Check(text, page);
        }

        foreach (var (page, copy) in _pages.Where(_ => keepsHidden && !_context.Removed.IsEmpty))
        {
            _context.Check(RedactionHeldText.Read(copy.Content), page.Number);
        }

        foreach (var page in usage.Unreadable)
        {
            _context.Gaps.Add(RedactGapCodes.RedactUnreadableContentKept, page);
        }

        // What is left out of a new file made of what the pages display is known when they are written.
        foreach (var page in keepsHidden ? usage.Unread.Concat(usage.WithoutFont) : usage.Unread)
        {
            _context.Gaps.Add(RedactGapCodes.RedactTextUnreadable, page);
        }
    }

    // A drawing still used may be another object with the very bytes of a removed one.
    private IEnumerable<PdfStream> Twins(RedactionUsage usage, HashSet<PdfObject> removed)
    {
        var byLength = removed.OfType<PdfStream>().Where(IsDrawing).ToLookup(s => s.Data.Length);
        return byLength.Count == 0 ? [] : usage.Drawn.OfType<PdfStream>().Where(s => IsDrawing(s) && !removed.Contains(s))
            .Where(s => byLength[s.Data.Length].Any(r => r.Data.AsSpan().SequenceEqual(s.Data)) || (IsImage(s) && removed.OfType<PdfStream>().Any(r => IsImage(r) && HasSamePixels(r, s))));
    }

    private static bool IsImage(PdfStream stream) => stream["Subtype"] is PdfName { Value: "Image" };

    // The same picture may be stored twice in two ways: only those of one size are decoded and compared.
    private bool HasSamePixels(PdfStream removed, PdfStream kept) =>
        new[] { "Width", "Height" }.All(key => Store.Number(removed, key) == Store.Number(kept, key)) && Pixels(removed) is { } pixels && Pixels(kept) is { } others && pixels.AsSpan().SequenceEqual(others);

    private byte[]? Pixels(PdfStream image)
    {
        if (!_pixels.TryGetValue(image, out var hash))
        {
            _pixels[image] = hash = Text.PdfImageDecoder.TryDecode(Store, image, null, null) is { } decoded ? System.Security.Cryptography.SHA256.HashData(Colors(decoded)) : null;
        }

        return hash;
    }

    // Grey is written as the colour it is; what is transparent stays compared by its colour.
    private static byte[] Colors(Imaging.RasterImage image)
    {
        if (image.ColorType == Imaging.ImageColorType.Cmyk)
        {
            return image.Pixels;
        }

        var isGray = image.ColorType is Imaging.ImageColorType.Gray or Imaging.ImageColorType.GrayAlpha;
        var colors = new byte[image.Width * image.Height * 3];
        for (int from = 0, to = 0; to < colors.Length; from += image.Components, to += 3)
        {
            (colors[to], colors[to + 1], colors[to + 2]) = (image.Pixels[from], image.Pixels[from + (isGray ? 0 : 1)], image.Pixels[from + (isGray ? 0 : 2)]);
        }

        return colors;
    }

    private static bool IsDrawing(PdfStream stream) => stream.Data.Length > 0 && stream["Subtype"] is PdfName { Value: "Image" or "Form" };
}
