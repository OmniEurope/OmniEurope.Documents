// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using OmniEurope.Documents.Fonts;
using OmniEurope.Documents.Pdf.Objects;
using OmniEurope.Documents.Pdf.Writing;

namespace OmniEurope.Documents.Pdf.Editing;

/// <summary>Where <see cref="PdfStamper.StampText"/> places its line.</summary>
public enum PdfStampPosition
{
    /// <summary>Bottom of the page.</summary>
    Bottom,

    /// <summary>Top of the page.</summary>
    Top,
}

/// <summary>Options of <see cref="PdfStamper.StampText"/>.</summary>
public sealed record PdfStampOptions
{
    /// <summary>Font. Default Liberation Sans.</summary>
    public PdfFont Font { get; init; } = PdfFont.Sans;

    /// <summary>Size in points. Default 7.</summary>
    public double Size { get; init; } = 7;

    /// <summary>Colour. Default gray.</summary>
    public PdfColor Color { get; init; } = PdfColor.Gray;

    /// <summary>Opacity from 0 to 1. Default 1.</summary>
    public double Opacity { get; init; } = 1;

    /// <summary>Top or bottom.</summary>
    public PdfStampPosition Position { get; init; } = PdfStampPosition.Bottom;

    /// <summary>Horizontal alignment.</summary>
    public PdfTextAlignment Alignment { get; init; } = PdfTextAlignment.Left;

    /// <summary>Distance from the page edges in points. Default 14 vertically, 36 horizontally.</summary>
    public (double Horizontal, double Vertical) Margin { get; init; } = (36, 14);

    /// <summary>
    /// True (default) appends the stamp as an incremental update: the original bytes stay in front, so signatures stay
    /// valid, but cutting the file after its first end-of-file marker gives the unstamped document back. False rewrites
    /// the whole file without its earlier revisions (as <see cref="PdfCompressor.Compress"/> does, losslessly): the
    /// unstamped pages can no longer be recovered by cutting the file, and any signature is no longer valid.
    /// </summary>
    public bool Incremental { get; init; } = true;
}

/// <summary>
/// Draws over the pages of an existing PDF without rewriting it: the original bytes are kept and an
/// incremental update appends the drawing (signatures and other revisions stay intact), unless
/// <see cref="PdfStampOptions.Incremental"/> asks <see cref="StampText"/> for a rewritten file. Coordinates are
/// those of a <see cref="PdfCanvas"/> on the page's crop box, before page rotation. Encrypted and damaged
/// files are refused with <see cref="NotSupportedException"/>: the caller decides what to do with them.
/// </summary>
public static class PdfStamper
{
    private const string Prefix = "OEStamp";

    /// <summary>Calls <paramref name="draw"/> for each selected page and appends what it drew.</summary>
    public static byte[] Stamp(byte[] original, Action<PdfCanvas, PdfPage> draw, Func<PdfPage, bool>? pages = null, FontLibrary? fonts = null) =>
        Stamp(original, draw, pages, fonts, behind: false);

    // With behind, the drawing goes under the page's own content instead of over it.
    private static byte[] Stamp(byte[] original, Action<PdfCanvas, PdfPage> draw, Func<PdfPage, bool>? pages, FontLibrary? fonts, bool behind)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(draw);
        var document = PdfDocument.Open(original);
        var store = document.Store;
        if (store.IsEncrypted)
        {
            throw new NotSupportedException("Encrypted PDFs cannot be stamped.");
        }

        if (store.Repaired || store.StartXref <= 0)
        {
            throw new NotSupportedException("The PDF's cross-reference information is damaged; it cannot be updated incrementally.");
        }

        // Resource names unique to this update, so stamping a stamped file never overwrites earlier stamps.
        var builder = new PdfDocumentBuilder(store.NextObjectNumber, Prefix + store.NextObjectNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) + "_") { Fonts = fonts ?? FontLibrary.Default };
        var drawn = new List<(PdfPage Page, PdfCanvas Canvas)>();
        foreach (var page in document.Pages.Where(p => pages?.Invoke(p) ?? true))
        {
            if (page.Reference is null)
            {
                throw new NotSupportedException("A page is a direct object; the PDF cannot be updated incrementally.");
            }

            var canvas = builder.CreateDetachedCanvas(page.CropBox.Width, page.CropBox.Height);
            draw(canvas, page);
            drawn.Add((page, canvas));
        }

        builder.WriteFonts();
        var table = builder.Table;
        var updates = new List<(int, int, PdfObject)>();
        foreach (var (page, canvas) in drawn)
        {
            updates.Add((page.Reference!.Number, store.GenerationOf(page.Reference.Number), UpdatedPage(page, canvas, table, behind)));
        }

        var objects = table.Objects.Select(o => (o.Number, 0, o.Value)).Concat(updates).ToList();
        return PdfIncrementalWriter.Append(original, store, objects);
    }

    /// <summary>Writes one line of text at the top or bottom of every page (a footer, a watermark notice), as an
    /// incremental update or, with <see cref="PdfStampOptions.Incremental"/> false, in a rewritten file.</summary>
    public static byte[] StampText(byte[] original, string text, PdfStampOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        options ??= new PdfStampOptions();
        var stamped = Stamp(original, (canvas, _) =>
        {
            var metrics = canvas.Metrics(options.Font, options.Size);
            var baseline = options.Position == PdfStampPosition.Top
                ? options.Margin.Vertical + metrics.Ascent
                : canvas.Height - options.Margin.Vertical;
            var width = canvas.MeasureText(text, options.Font, options.Size);
            var available = canvas.Width - (2 * options.Margin.Horizontal);
            var x = options.Alignment switch
            {
                PdfTextAlignment.Center => options.Margin.Horizontal + ((available - width) / 2),
                PdfTextAlignment.Right => canvas.Width - options.Margin.Horizontal - width,
                _ => options.Margin.Horizontal,
            };
            canvas.DrawText(text, x, baseline, options.Font, options.Size, options.Color, opacity: options.Opacity);
        });
        return options.Incremental ? stamped : PdfCompressor.Compress(PdfDocument.Open(stamped));
    }

    /// <summary>Writes one line of <paramref name="text"/> with the start of its baseline at (<paramref name="x"/>,
    /// <paramref name="baseline"/>), in points from the top left corner of each selected page's crop box, turned by
    /// <see cref="PdfTextOverlayOptions.Rotation"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A selected page does not exist.</exception>
    /// <exception cref="NotSupportedException">The file is encrypted, or damaged with an incremental update.</exception>
    public static byte[] AddText(byte[] original, string text, double x, double baseline, PdfTextOverlayOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        options ??= new PdfTextOverlayOptions();
        return Overlay(original, options, (canvas, _) =>
        {
            canvas.SaveState();
            canvas.SetOpacity(options.Opacity);
            canvas.DrawRotatedText(text, x, baseline, options.Rotation, options.Font, options.Size, options.Color);
            canvas.RestoreState();
        });
    }

    /// <summary>Draws an image file (PNG, JPEG, GIF, BMP, TIFF) on each selected page, at the position and size of
    /// <paramref name="options"/>. The image is stored once, whatever the number of pages.</summary>
    /// <exception cref="ArgumentException">The image format is not recognised.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A selected page does not exist.</exception>
    /// <exception cref="NotSupportedException">The file is encrypted, or damaged with an incremental update.</exception>
    public static byte[] StampImage(byte[] original, byte[] image, PdfImageStampOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        options ??= new PdfImageStampOptions();
        return Overlay(original, options, (canvas, _) =>
        {
            var embedded = canvas.AddImage(image);
            var (width, height) = ImageSize(embedded, options);
            var (left, top) = options is { X: { } x, Y: { } y } ? (x, y) : Anchored(canvas, options.Anchor, options.Margin, width, height);
            canvas.SaveState();
            canvas.SetOpacity(options.Opacity);
            canvas.DrawImage(embedded, left, top, width, height);
            canvas.RestoreState();
        });
    }

    /// <summary>Writes <paramref name="text"/> large and turned (45 degrees by default), centred on each selected page,
    /// translucent, over or under the page's content.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A selected page does not exist.</exception>
    /// <exception cref="NotSupportedException">The file is encrypted, or damaged with an incremental update.</exception>
    public static byte[] Watermark(byte[] original, string text, PdfWatermarkOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        options ??= new PdfWatermarkOptions();
        return Overlay(original, options, (canvas, _) => DrawWatermark(canvas, text, options), options.Behind);
    }

    private static void DrawWatermark(PdfCanvas canvas, string text, PdfWatermarkOptions options)
    {
        var radians = options.Angle * Math.PI / 180;
        var (cos, sin) = (Math.Cos(radians), Math.Sin(radians));
        var size = options.Size ?? FittedSize(canvas, text, options.Font, cos, sin);
        var width = canvas.MeasureText(text, options.Font, size);
        var half = canvas.Metrics(options.Font, size).CapHeight / 2;
        // The canvas's y grows downwards: along the text is (cos, -sin), up from its baseline is (-sin, -cos).
        var x = (canvas.Width / 2) - (width / 2 * cos) + (half * sin);
        var baseline = (canvas.Height / 2) + (width / 2 * sin) + (half * cos);
        canvas.SaveState();
        canvas.SetOpacity(options.Opacity);
        canvas.DrawRotatedText(text, x, baseline, options.Angle, options.Font, size, options.Color);
        canvas.RestoreState();
    }

    // The size at which the text spans 80 % of the line through the page's centre at its angle.
    private static double FittedSize(PdfCanvas canvas, string text, PdfFont font, double cos, double sin)
    {
        var across = Math.Min(Math.Abs(cos) < 1e-9 ? double.MaxValue : canvas.Width / Math.Abs(cos), Math.Abs(sin) < 1e-9 ? double.MaxValue : canvas.Height / Math.Abs(sin));
        var unit = canvas.MeasureText(text, font, 1);
        return unit > 0 ? Math.Max(1, across * 0.8 / unit) : 12;
    }

    private static (double Width, double Height) ImageSize(PdfImage image, PdfImageStampOptions options)
    {
        var natural = image.NaturalSize;
        return (options.Width, options.Height) switch
        {
            ({ } w, { } h) => (w, h),
            ({ } w, null) => (w, w * natural.Height / natural.Width),
            (null, { } h) => (h * natural.Width / natural.Height, h),
            _ => natural,
        };
    }

    private static (double Left, double Top) Anchored(PdfCanvas canvas, PdfPageAnchor anchor, double margin, double width, double height)
    {
        var column = (int)anchor % 3;
        var row = (int)anchor / 3;
        var left = column switch { 0 => margin, 1 => (canvas.Width - width) / 2, _ => canvas.Width - margin - width };
        var top = row switch { 0 => margin, 1 => (canvas.Height - height) / 2, _ => canvas.Height - margin - height };
        return (left, top);
    }

    // Draws on the selected pages, as an incremental update or into a rewritten file.
    private static byte[] Overlay(byte[] original, PdfOverlayOptions options, Action<PdfCanvas, PdfPage> draw, bool behind = false)
    {
        ArgumentNullException.ThrowIfNull(original);
        var source = PdfDocument.Open(original);
        var selected = options.Pages?.ToHashSet();
        if (selected?.FirstOrDefault(n => n < 1 || n > source.PageCount, 0) is { } wrong and not 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), $"Page {wrong} is not between 1 and {source.PageCount}.");
        }

        Func<PdfPage, bool>? pages = selected is null ? null : p => selected.Contains(p.Number);
        if (options.Incremental)
        {
            return Stamp(original, draw, pages, options.Fonts, behind);
        }

        if (source.IsEncrypted)
        {
            throw new NotSupportedException("Encrypted PDFs cannot be stamped.");
        }

        // Rewritten before (a damaged file gets a sound cross-reference table) and after (only the stamped revision stays).
        var stamped = Stamp(PdfEditor.ExtractPages(source, Enumerable.Range(1, source.PageCount)), draw, pages, options.Fonts, behind);
        return PdfEditor.ExtractPages(PdfDocument.Open(stamped), Enumerable.Range(1, source.PageCount));
    }

    private static PdfDictionary UpdatedPage(PdfPage page, PdfCanvas canvas, PdfObjectTable table, bool behind)
    {
        var store = page.Store;
        var box = page.CropBox;
        byte[] placed = [.. Encoding.ASCII.GetBytes($"q 1 0 0 1 {PdfFormat.Real(box.Left)} {PdfFormat.Real(box.Bottom)} cm\n"), .. canvas.FinishContent(), .. "\nQ\n"u8];
        // Over the content, the page's own drawing is enclosed in q/Q so the state it leaves cannot move the stamp;
        // under it, the stamp is enclosed and the page starts from the default state as before.
        var before = table.Add(behind ? EmbeddedFont.Stream(placed) : new PdfStream("q\n"u8.ToArray()));
        var after = table.Add(behind ? new PdfStream("\n"u8.ToArray()) : EmbeddedFont.Stream([.. "Q\n"u8, .. placed]));
        // Contents may refer to an array of streams: its streams are listed, not the reference to the array.
        var contents = page.Dictionary["Contents"];
        var original = store.Resolve(contents) switch
        {
            PdfArray array => array.Items,
            null => new List<PdfObject>(),
            _ => [contents!],
        };
        var updated = new PdfDictionary();
        foreach (var (key, value) in page.Dictionary.Entries)
        {
            updated.Set(key, value);
        }

        updated.Set("Contents", new PdfArray([before, .. original, after]));
        updated.Set("Resources", MergeResources(store, page.Resources, canvas.BuildResources()));
        if (canvas.Annotations.Count > 0)
        {
            var annotations = store.Get<PdfArray>(page.Dictionary, "Annots")?.Items ?? [];
            updated.Set("Annots", new PdfArray([.. annotations, .. canvas.Annotations.Select(a => (PdfObject)table.Add(a))]));
        }

        return updated;
    }

    internal static PdfDictionary MergeResources(Reading.PdfObjectStore store, PdfDictionary? original, PdfDictionary added)
    {
        var merged = new PdfDictionary();
        foreach (var (key, value) in original?.Entries ?? [])
        {
            merged.Set(key, value);
        }

        foreach (var (category, entries) in added.Entries)
        {
            var combined = new PdfDictionary();
            if (store.Get<PdfDictionary>(original, category) is { } existing)
            {
                foreach (var (name, value) in existing.Entries)
                {
                    combined.Set(name, value);
                }
            }

            foreach (var (name, value) in ((PdfDictionary)entries).Entries)
            {
                combined.Set(name, value);
            }

            merged.Set(category, combined);
        }

        return merged;
    }
}
