// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf;

/// <summary>A page of a <see cref="PdfDocument"/>. Its text and images are read through the members of
/// <c>PdfPageText</c> (namespace <c>LyraEuropa.Documents.Pdf.Text</c>).</summary>
public sealed class PdfPage
{
    internal PdfPage(PdfObjectStore store, int number, PdfDictionary dictionary, PdfDictionary? resources, PdfRectangle mediaBox, PdfRectangle cropBox, int rotation, PdfReference? reference)
    {
        Reference = reference;
        Store = store;
        Number = number;
        Dictionary = dictionary;
        Resources = resources;
        MediaBox = mediaBox;
        CropBox = cropBox;
        Rotation = rotation;
    }

    /// <summary>The 1-based page number.</summary>
    public int Number { get; }

    /// <summary>The media box (the physical page) in user space.</summary>
    public PdfRectangle MediaBox { get; }

    /// <summary>The crop box (the visible area), the media box when absent.</summary>
    public PdfRectangle CropBox { get; }

    /// <summary>Clockwise rotation applied when displaying: 0, 90, 180 or 270.</summary>
    public int Rotation { get; }

    /// <summary>The displayed width in points (rotation applied).</summary>
    public double Width => Rotation is 90 or 270 ? CropBox.Height : CropBox.Width;

    /// <summary>The displayed height in points (rotation applied).</summary>
    public double Height => Rotation is 90 or 270 ? CropBox.Width : CropBox.Height;

    internal PdfDictionary Dictionary { get; }

    /// <summary>The indirect reference of the page object (null for a direct page object).</summary>
    internal PdfReference? Reference { get; }

    internal PdfDictionary? Resources { get; }

    /// <summary>The objects of the document the page belongs to.</summary>
    internal PdfObjectStore Store { get; }

    /// <summary>The concatenated, decoded content streams of the page.</summary>
    internal byte[] ContentBytes() => ContentBytes(out _);

    /// <summary>The concatenated, decoded content streams of the page; <paramref name="unreadable"/> counts the
    /// streams that could not be decoded and were left out.</summary>
    internal byte[] ContentBytes(out int unreadable)
    {
        (var content, _, unreadable, _) = ReadContents();
        return content;
    }

    /// <summary>The content of the page as <see cref="ContentBytes(out int)"/> gives it, with the streams it comes from
    /// and where each one ends in it; <c>Whole</c> is false when a stream could not be read to its end.
    /// <paramref name="whenRead"/> is told each stream decoded, with the length of its data.</summary>
    internal (byte[] Content, IReadOnlyList<(PdfStream Stream, long End)> Parts, int Unreadable, bool Whole) ReadContents(Action<PdfStream, long>? whenRead = null)
    {
        var unreadable = 0;
        var whole = true;
        var ends = new List<(PdfStream, long)>();
        using var output = new MemoryStream();
        foreach (var part in ContentStreams())
        {
            // A broken content stream part is skipped, and counted so the renderer reports it; the others still draw.
            var data = Store.ReadBytes(part, out var complete);
            whenRead?.Invoke(part, data?.Length ?? 0);
            output.Write(data ?? []);
            unreadable += data is null ? 1 : 0;
            whole &= complete;
            output.WriteByte((byte)'\n');
            ends.Add((part, output.Position));
        }

        return (output.ToArray(), ends, unreadable, whole);
    }

    /// <summary>The content streams of the page, in order.</summary>
    internal IReadOnlyList<PdfStream> ContentStreams() => Store.Get(Dictionary, "Contents") switch
    {
        PdfStream stream => [stream],
        PdfArray array => array.Items.Select(Store.Resolve).OfType<PdfStream>().ToList(),
        _ => [],
    };
}

/// <summary>Walks the page tree with inherited attributes.</summary>
internal static class PdfPageTree
{
    public static List<PdfPage> Collect(PdfObjectStore store)
    {
        var pages = new List<PdfPage>();
        var root = store.Get<PdfDictionary>(store.Catalog, "Pages");
        if (root is null)
        {
            return pages;
        }

        var visited = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<(PdfDictionary Node, PdfDictionary? Resources, PdfRectangle? Media, PdfRectangle? Crop, int Rotate, int Depth, PdfReference? Reference)>();
        stack.Push((root, null, null, null, 0, 0, store.Catalog["Pages"] as PdfReference));
        while (stack.Count > 0)
        {
            var (node, resources, media, crop, rotate, depth, reference) = stack.Pop();
            if (!visited.Add(node) || depth > 64)
            {
                continue;
            }

            resources = store.Get<PdfDictionary>(node, "Resources") ?? resources;
            media = Box(store, node, "MediaBox") ?? media;
            crop = Box(store, node, "CropBox") ?? crop;
            rotate = store.Get(node, "Rotate") is PdfNumber r ? r.IntValue : rotate;
            var kids = store.Get<PdfArray>(node, "Kids");
            var isPage = node["Type"] is PdfName { Value: "Page" } || kids is null;
            if (isPage)
            {
                var mediaBox = media ?? new PdfRectangle(0, 0, 612, 792);
                var cropBox = Intersect(crop ?? mediaBox, mediaBox);
                var rotation = (((rotate % 360) + 360) % 360) / 90 * 90;
                pages.Add(new PdfPage(store, pages.Count + 1, node, resources, mediaBox, cropBox, rotation, reference));
                continue;
            }

            for (var i = kids!.Count - 1; i >= 0; i--)
            {
                if (store.Resolve(kids[i]) is PdfDictionary kid)
                {
                    stack.Push((kid, resources, media, crop, rotate, depth + 1, kids[i] as PdfReference));
                }
            }
        }

        return pages;
    }

    private static PdfRectangle? Box(PdfObjectStore store, PdfDictionary node, string key)
    {
        if (store.Get<PdfArray>(node, key) is not { Count: 4 } array)
        {
            return null;
        }

        var values = array.Items.Select(i => store.Resolve(i) is PdfNumber n ? n.Value : 0).ToArray();
        return new PdfRectangle(values[0], values[1], values[2], values[3]).Normalize();
    }

    private static PdfRectangle Intersect(PdfRectangle a, PdfRectangle b)
    {
        var result = new PdfRectangle(Math.Max(a.Left, b.Left), Math.Max(a.Bottom, b.Bottom), Math.Min(a.Right, b.Right), Math.Min(a.Top, b.Top));
        return result.Width > 0 && result.Height > 0 ? result : b;
    }
}
