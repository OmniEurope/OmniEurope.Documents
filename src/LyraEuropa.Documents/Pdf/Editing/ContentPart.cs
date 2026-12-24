// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>What one stream of a content names and shows, whatever the streams before it left: the font in force where it
/// starts and the states saved there are told apart, so that a stream thousands of pages join to theirs is read once.</summary>
internal sealed class ContentPart
{
    private readonly HashSet<(string Category, string Name)> _names = [];
    private readonly Dictionary<string, CodeSet> _shown = new(StringComparer.Ordinal);
    private readonly List<Span> _spans = [];
    private readonly Stack<string?> _saved = new();

    private ContentPart()
    {
    }

    /// <summary>The resources named, with their category, each once.</summary>
    public IReadOnlyCollection<(string Category, string Name)> Names => _names;

    /// <summary>The codes shown with each font named.</summary>
    public IReadOnlyCollection<KeyValuePair<string, CodeSet>> Shown => _shown;

    /// <summary>What precedes each restoring of states saved before the part.</summary>
    public IReadOnlyList<Span> Spans => _spans;

    /// <summary>After the spans, the codes shown before any font is named.</summary>
    public CodeSet Borrowed { get; private set; }

    /// <summary>The fonts of the states the part leaves saved, the first saved first; null for the one in force after the spans.</summary>
    public IReadOnlyCollection<string?> Saved { get; private set; } = [];

    /// <summary>The font the part leaves in force, null when it is the one after the spans.</summary>
    public string? Font { get; private set; }

    /// <summary>Whether what follows the part reads the same with or without it: it ends after an operator, and holds no
    /// inline image, whose end is looked for in what follows.</summary>
    public bool IsSeparate { get; private set; }

    /// <summary>Reads a decoded stream; null when where one of its strings, arrays, dictionaries or inline images ends is
    /// doubtful, or when it is nested too deeply to be read.</summary>
    public static ContentPart? Read(byte[] content, CountedObjects? objects)
    {
        try
        {
            var isDoubtful = false;
            var part = new ContentPart();
            part.Read(ContentStreamReader.Read(content, () => isDoubtful = true, objects is null ? null : objects.Budget.Read), content, objects);
            return isDoubtful ? null : part;
        }
        catch (InvalidDataException) when (objects?.Budget.IsExceeded != true)
        {
            return null;
        }
    }

    private void Read(IEnumerable<ContentOperation> operations, byte[] content, CountedObjects? objects)
    {
        var end = 0L;
        var hasImage = false;
        foreach (var operation in operations)
        {
            end = operation.End;
            hasImage |= operation is { Operator: "BI", Operands: [PdfDictionary] };
            if (!ReadState(operation.Operator, objects) && !ReadText(operation, objects))
            {
                ReadResource(operation, objects);
            }
        }

        Saved = [.. _saved.Reverse()];
        IsSeparate = !hasImage && Array.FindIndex(content, (int)end, b => !PdfLexer.IsWhiteSpace(b)) < 0;
    }

    // The operators that save and restore the state; false for the others.
    private bool ReadState(string op, CountedObjects? objects)
    {
        switch (op)
        {
            case "q":
                // Kept, for two bytes of the content.
                objects?.Budget.Count(1);
                _saved.Push(Font);
                return true;
            case "Q":
                Restore(objects);
                return true;
            default:
                return false;
        }
    }

    // The operators that choose a font and show a text; false for the others, and for these without their operands.
    private bool ReadText(ContentOperation operation, CountedObjects? objects)
    {
        switch (operation.Operator)
        {
            case "Tf" when operation.Operands is [.., PdfName name, _]:
                Font = name.Value;
                Name("Font", Font, objects);
                return true;
            case "Tj" or "TJ" or "'" or "\"" when operation.Operands is [.., var text]:
                Show(text);
                return true;
            default:
                return false;
        }
    }

    // The operators that name another resource, and the colour space of an inline image.
    private void ReadResource(ContentOperation operation, CountedObjects? objects)
    {
        if (operation is { Operator: "BI", Operands: [PdfDictionary image] })
        {
            foreach (var space in new[] { image["CS"], image["ColorSpace"] }.Select(space => ContentUse.SpaceNamed(space, objects)).OfType<string>())
            {
                Name("ColorSpace", space, objects);
            }
        }
        else if (operation.Operands is [.., PdfName named] && CategoryOf(operation.Operator) is { } category)
        {
            Name(category, named.Value, objects);
        }
    }

    // A name kept takes much more memory than the bytes it is read from.
    private void Name(string category, string name, CountedObjects? objects)
    {
        if (_names.Add((category, name)))
        {
            objects?.Budget.Count(1);
        }
    }

    // A state saved by the part, or by those before it.
    private void Restore(CountedObjects? objects)
    {
        if (_saved.TryPop(out var font))
        {
            Font = font;
            return;
        }

        if (Borrowed.IsEmpty && Font is null && _spans is [.., var last])
        {
            _spans[^1] = last with { Restored = last.Restored + 1 };
            return;
        }

        objects?.Budget.Count(1);
        _spans.Add(new Span(Borrowed, Font, 1));
        (Borrowed, Font) = (default, null);
    }

    private static string? CategoryOf(string op) => op switch
    {
        "Do" => "XObject",
        "gs" => "ExtGState",
        "scn" or "SCN" => "Pattern",
        "sh" => "Shading",
        "cs" or "CS" => "ColorSpace",
        "BDC" or "DP" => "Properties",
        _ => null,
    };

    private void Show(PdfObject text)
    {
        var codes = default(CodeSet);
        if (text is PdfString alone)
        {
            codes = CodeSet.Of(alone.Bytes);
        }
        else if (text is PdfArray array)
        {
            foreach (var item in array.Items)
            {
                codes |= item is PdfString shown ? CodeSet.Of(shown.Bytes) : default;
            }
        }

        if (Font is null)
        {
            Borrowed |= codes;
        }
        else
        {
            _shown[Font] = _shown.GetValueOrDefault(Font) | codes;
        }
    }

    /// <summary>A stretch of a part that ends by restoring states saved before it.</summary>
    /// <param name="Borrowed">The codes shown before any font is named.</param>
    /// <param name="Font">The font named last, or null.</param>
    /// <param name="Restored">How many states are restored.</param>
    public readonly record struct Span(CodeSet Borrowed, string? Font, int Restored);
}
