// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>What a content stream uses of the resources it is drawn with, whichever they are: the names, and the codes
/// it shows with each font.</summary>
internal sealed class ContentUse
{
    private readonly HashSet<(string Category, string Name)> _names = [];
    private readonly Dictionary<string, HashSet<byte>> _codes = new(StringComparer.Ordinal);
    private readonly HashSet<byte> _borrowed = [];
    private readonly List<PdfObject> _spaces = [];

    private ContentUse()
    {
    }

    /// <summary>All the codes of a font whose codes are bytes.</summary>
    public static IReadOnlyCollection<byte> AllCodes { get; } = [.. Enumerable.Range(0, 256).Select(c => (byte)c)];

    /// <summary>The use of a content that cannot be read with certainty.</summary>
    public static ContentUse Everything { get; } = new() { ReadsAll = true };

    /// <summary>Whether everything the resources name counts as used.</summary>
    public bool ReadsAll { get; private init; }

    /// <summary>The resources named, with their category.</summary>
    public IReadOnlyCollection<(string Category, string Name)> Names => _names;

    /// <summary>The colour spaces of the inline images.</summary>
    public IReadOnlyList<PdfObject> Spaces => _spaces;

    /// <summary>The codes shown while no font was named: those of the font of whatever draws the content.</summary>
    public IReadOnlyCollection<byte> Borrowed => _borrowed;

    /// <summary>The codes shown with each font, and with each graphics state, which may set one: a state counts for
    /// all the content shows.</summary>
    public IEnumerable<(string Category, string Name, IReadOnlyCollection<byte> Codes)> Shown
    {
        get
        {
            var all = _codes.Values.SelectMany(c => c).Concat(_borrowed).ToHashSet();
            return _codes.Select(c => ("Font", c.Key, (IReadOnlyCollection<byte>)c.Value))
                .Concat(_names.Where(n => n.Category == "ExtGState").Select(n => (n.Category, n.Name, (IReadOnlyCollection<byte>)all)));
        }
    }

    /// <summary>What a decoded content uses: <see cref="Everything"/> when where one of its strings, arrays, dictionaries or
    /// inline images ends is doubtful, or when it is nested too deeply to be read.</summary>
    public static ContentUse Of(byte[] content)
    {
        try
        {
            var isDoubtful = false;
            var use = Read(ContentStreamReader.Read(content, () => isDoubtful = true));
            return isDoubtful ? Everything : use;
        }
        catch (InvalidDataException)
        {
            return Everything;
        }
    }

    private static ContentUse Read(IEnumerable<ContentOperation> operations)
    {
        var use = new ContentUse();
        var saved = new Stack<string?>();
        string? font = null;
        foreach (var operation in operations)
        {
            switch (operation.Operator)
            {
                case "q":
                    saved.Push(font);
                    break;
                case "Q":
                    font = saved.Count > 0 ? saved.Pop() : font;
                    break;
                case "Tf" when operation.Operands is [.., PdfName name, _]:
                    font = name.Value;
                    use._names.Add(("Font", font));
                    break;
                case "Tj" or "TJ" or "'" or "\"" when operation.Operands is [.., var text]:
                    use.Show(font, text);
                    break;
                default:
                    use.Name(operation);
                    break;
            }
        }

        return use;
    }

    private void Name(ContentOperation operation)
    {
        if (operation.Operator == "BI" && operation.Operands is [PdfDictionary image])
        {
            _spaces.AddRange(new[] { image["CS"], image["ColorSpace"] }.OfType<PdfObject>());
        }
        else if (operation.Operands is [.., PdfName name] && CategoryOf(operation.Operator) is { } category)
        {
            _names.Add((category, name.Value));
        }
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

    private void Show(string? font, PdfObject text)
    {
        var codes = font is null ? _borrowed : _codes.TryGetValue(font, out var known) ? known : _codes[font] = [];
        foreach (var shown in (text is PdfArray array ? array.Items : [text]).OfType<PdfString>())
        {
            codes.UnionWith(shown.Bytes);
        }
    }
}
