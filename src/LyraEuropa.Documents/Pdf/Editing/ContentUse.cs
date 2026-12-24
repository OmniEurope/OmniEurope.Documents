// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>What a content uses of the resources it is drawn with, whichever they are: the names, and the codes
/// it shows with each font. It never changes once read.</summary>
internal sealed class ContentUse
{
    private ContentUse()
    {
    }

    /// <summary>The use of a content that cannot be read with certainty.</summary>
    public static ContentUse Everything { get; } = new() { ReadsAll = true };

    /// <summary>Whether everything the resources name counts as used.</summary>
    public bool ReadsAll { get; private init; }

    /// <summary>The resources named, with their category, each once: the colour spaces of the inline images too, by the name
    /// they are or rest on. A content may hold a hundred thousand images, and be looked up from thousands of pages.</summary>
    public IReadOnlyCollection<(string Category, string Name)> Names { get; private init; } = [];

    /// <summary>The codes shown while no font was named: those of the font of whatever draws the content.</summary>
    public CodeSet Borrowed { get; private init; }

    /// <summary>The codes shown with each font, and with each graphics state, which may set one: a state counts for
    /// all the content shows.</summary>
    public IReadOnlyCollection<(string Category, string Name, CodeSet Codes)> Shown { get; private init; } = [];

    /// <summary>What a decoded content uses: <see cref="Everything"/> when where one of its strings, arrays, dictionaries or
    /// inline images ends is doubtful, or when it is nested too deeply to be read. <paramref name="objects"/> holds the objects
    /// an inline image refers to, and counts what is read.</summary>
    public static ContentUse Of(byte[] content, CountedObjects? objects = null) => ContentPart.Read(content, objects) is { } part ? Of([part], objects) : Everything;

    /// <summary>What contents that make one, read in this order, use.</summary>
    public static ContentUse Of(IReadOnlyList<ContentPart> parts, CountedObjects? objects = null)
    {
        var names = new HashSet<(string Category, string Name)>();
        var codes = new Dictionary<string, CodeSet>(StringComparer.Ordinal);
        var borrowed = default(CodeSet);
        var saved = new Stack<string?>();
        string? font = null;
        void Show(string? with, CodeSet shown)
        {
            if (with is null)
            {
                borrowed |= shown;
            }
            else
            {
                codes[with] = codes.GetValueOrDefault(with) | shown;
            }
        }

        foreach (var part in parts)
        {
            objects?.Budget.Count(part.Names.Count + part.Shown.Count + part.Spans.Count + part.Saved.Count);
            names.UnionWith(part.Names);
            foreach (var (name, shown) in part.Shown)
            {
                Show(name, shown);
            }

            foreach (var span in part.Spans)
            {
                Show(font, span.Borrowed);
                font = span.Font ?? font;
                for (var left = Math.Min(span.Restored, saved.Count); left > 0; left--)
                {
                    font = saved.Pop();
                }
            }

            Show(font, part.Borrowed);
            foreach (var state in part.Saved)
            {
                saved.Push(state ?? font);
            }

            font = part.Font ?? font;
        }

        var all = codes.Values.Aggregate(borrowed, (set, shown) => set | shown);
        return new ContentUse
        {
            Names = [.. names],
            Borrowed = borrowed,
            Shown =
            [
                .. codes.Select(c => ("Font", c.Key, c.Value)),
                .. names.Where(n => n.Category == "ExtGState").Select(n => (n.Category, n.Name, all)),
            ],
        };
    }

    /// <summary>The name a colour space is or rests on, or null: [/Indexed base ...], [/Pattern base],
    /// [/Separation colorant alternate ...], [/DeviceN colorants alternate ...]. No real one is nested more than a few times.</summary>
    public static string? SpaceNamed(PdfObject? space, CountedObjects? objects)
    {
        PdfObject? Resolve(PdfObject value) => objects is null ? value : objects.Resolve(value);
        for (var depth = 0; space is PdfArray { Count: > 0 } array && depth < 8; depth++)
        {
            var based = array.Count == 1 ? 0 : Resolve(array[0]) is PdfName { Value: "Separation" or "DeviceN" } ? 2 : 1;
            space = based < array.Count ? Resolve(array[based]) : null;
        }

        return (space as PdfName)?.Value;
    }
}
