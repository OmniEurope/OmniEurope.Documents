// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Rendering.Fonts;

/// <summary>
/// A Type 1 font program: the clear-text part (font matrix, encoding) and the eexec-encrypted private part
/// (subroutines and charstrings, each encrypted again), decrypted and read into glyph programs by name.
/// </summary>
internal sealed class Type1Font
{
    private const ushort CharStringKey = 4330;
    private const int MaxSubroutine = 0xFFFF;
    private const string GlyphList = "/CharStrings";
    private const string SubroutineList = "/Subrs";

    // A font program is untrusted input: the patterns match in linear time and give up after a fixed delay.
    private static readonly TimeSpan MatchTimeout = Internal.RegexLimits.MatchTimeout;
    private static readonly Regex MatrixPattern = Pattern(@"/FontMatrix\s*\[([^\]]*)\]");

    // A font may give any name to the operator that reads a subroutine or a charstring ("RD" or "-|" for most).
    private static readonly Regex SubroutinePattern = Pattern(@"dup\s+(\d+)\s+(\d+)\s+[^\s/\[\]{}()<>%]+\s");
    private static readonly Regex CharStringPattern = Pattern(@"/([^\s/\[\]{}()<>%]+)\s+(\d+)\s+[^\s/\[\]{}()<>%]+\s");

    private Type1Font(Matrix matrix, Dictionary<int, string> encoding, List<byte[]> subrs, Dictionary<string, byte[]> charStrings, bool isWhole)
    {
        FontMatrix = matrix;
        Encoding = encoding;
        Subrs = subrs;
        CharStrings = charStrings;
        IsWhole = isWhole;
    }

    public Matrix FontMatrix { get; }

    /// <summary>The font's own encoding (code to glyph name), empty for StandardEncoding.</summary>
    public Dictionary<int, string> Encoding { get; }

    public List<byte[]> Subrs { get; }

    public Dictionary<string, byte[]> CharStrings { get; }

    /// <summary>Whether the list of glyphs was read to its end; when it was not, the font may have others.</summary>
    public bool IsWhole { get; }

    /// <summary>Whether the program of a glyph asked for was given up before its end.</summary>
    public bool HasUnfinishedGlyph { get; private set; }

    /// <exception cref="InvalidDataException">A pattern ran past its time limit on a hostile program (the timeout is the inner exception).</exception>
    public static Type1Font Parse(byte[] program, int length1) =>
        Internal.RegexLimits.ReadBounded(() => Read(program, length1), "A Type 1 font program");

    private static Type1Font Read(byte[] program, int length1)
    {
        var parts = Type1Program.Read(program, length1);
        var header = System.Text.Encoding.Latin1.GetString(parts.Clear);
        var matrix = MatrixPattern.Match(header) is { Success: true } m && Numbers(m.Groups[1].Value) is { Length: 6 } v
            ? new Matrix(v[0], v[1], v[2], v[3], v[4], v[5])
            : new Matrix(0.001, 0, 0, 0.001, 0, 0);
        var encoding = new Dictionary<int, string>();
        foreach (Match match in Type1Encoding.Pattern.Matches(header))
        {
            if (int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var code))
            {
                encoding[code] = match.Groups[2].Value;
            }
        }

        var (subrs, charStrings, isWhole) = ReadPrivate(parts);
        return new Type1Font(matrix, encoding, subrs, charStrings, isWhole);
    }

    /// <summary>What a program says beside the drawing of its glyphs.</summary>
    /// <param name="Names">The names of its glyphs and of its encoding, and those that follow the list of glyphs.</param>
    /// <param name="Outside">The text of its private part that stands outside the glyphs and the subroutines.</param>
    /// <param name="IsWhole">Whether the list of glyphs was read to its end, with nothing after it that could give others.</param>
    public sealed record Contents(IReadOnlyCollection<string> Names, string Outside, bool IsWhole)
    {
        public static readonly Contents Unread = new([], string.Empty, false);
    }

    /// <summary>What a program says, whether its glyphs can be drawn or not; nothing when it has no list of glyphs or cannot be read. Its
    /// parts are found by what they hold: nothing outside says where they are.</summary>
    public static Contents ReadContents(byte[] program)
    {
        try
        {
            var parts = Type1Program.Read(program, 0);
            var text = System.Text.Encoding.Latin1.GetString(parts.Private);
            var start = text.IndexOf(GlyphList, StringComparison.Ordinal);
            if (start < 0)
            {
                return Contents.Unread;
            }

            // Also what looks like a name inside the glyphs, in case their lengths are wrong.
            var glyphs = CharStringPattern.Matches(text, start + GlyphList.Length).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
            if (glyphs.Count == 0)
            {
                return Contents.Unread;
            }

            glyphs.UnionWith(Type1Encoding.Pattern.Matches(System.Text.Encoding.Latin1.GetString(parts.Clear)).Select(m => m.Groups[2].Value));
            var isWhole = ReadGlyphs(parts, text, start, (_, _) => { }, glyphs, out var outside);
            return new Contents(glyphs, BeforeGlyphs(parts, text, start) + "\n" + outside, isWhole);
        }
        catch (RegexMatchTimeoutException)
        {
            return Contents.Unread;
        }
    }

    private static int LenIV(byte[] plain)
    {
        var text = System.Text.Encoding.Latin1.GetString(plain, 0, Math.Min(plain.Length, 4096));
        var at = text.IndexOf("/lenIV", StringComparison.Ordinal);
        return at >= 0 && int.TryParse(new string(text[(at + 6)..].SkipWhile(char.IsWhiteSpace).TakeWhile(c => char.IsAsciiDigit(c) || c == '-').ToArray()), out var value) ? value : 4;
    }

    // "dup i n RD <n bytes> NP" subroutines and "/name n RD <n bytes> ND" charstrings.
    private static (List<byte[]> Subrs, Dictionary<string, byte[]> CharStrings, bool IsWhole) ReadPrivate(Type1Program parts)
    {
        var plain = parts.Private;
        var lenIV = LenIV(plain);
        var subrs = new List<byte[]>();
        var charStrings = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var text = System.Text.Encoding.Latin1.GetString(plain);
        var charStart = text.IndexOf(GlyphList, StringComparison.Ordinal);
        var subrStart = text.IndexOf(SubroutineList, StringComparison.Ordinal);
        if (subrStart >= 0)
        {
            ReadBinaries(plain, text, subrStart, charStart < 0 ? text.Length : charStart, SubroutinePattern, (key, data) =>
            {
                // Subroutine numbers past 65,535 are not real programs: such an entry would grow the table by
                // billions of slots, so it is skipped.
                if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index > MaxSubroutine)
                {
                    return;
                }

                while (subrs.Count <= index)
                {
                    subrs.Add([]);
                }

                subrs[index] = Charstring(data, lenIV);
            });
        }

        var isWhole = charStart >= 0 && ReadGlyphs(parts, text, charStart, (key, data) => charStrings[key] = Charstring(data, lenIV), [], out _);
        return (subrs, charStrings, isWhole);
    }

    private static Regex Pattern(string pattern) => new(pattern, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, MatchTimeout);

    // Whether every glyph of the list was read, and nothing that gives another stands between them and after the last one.
    private static bool ReadGlyphs(Type1Program parts, string text, int list, Action<string, byte[]> add, ICollection<string> names, out string outside)
    {
        var (end, isWhole, between) = ReadBinaries(parts.Private, text, list + GlyphList.Length, text.Length, CharStringPattern, add);
        isWhole &= Type1Ending.Read(parts, text, end, names, out var stop);
        outside = between + text[end..stop];
        return isWhole;
    }

    // What stands before the list of glyphs, without the subroutines.
    private static string BeforeGlyphs(Type1Program parts, string text, int list)
    {
        var start = text.IndexOf(SubroutineList, 0, list, StringComparison.Ordinal);
        if (start < 0)
        {
            return text[..list];
        }

        var (end, _, between) = ReadBinaries(parts.Private, text, start, list, SubroutinePattern, (_, _) => { });
        return text[..start] + between + text[Math.Min(end, list)..list];
    }

    // Where the last entry stops, whether they follow one another, and what stands between them.
    private static (int End, bool IsWhole, string Between) ReadBinaries(byte[] plain, string text, int start, int end, Regex regex, Action<string, byte[]> add)
    {
        var (position, isWhole, between) = (start, true, new System.Text.StringBuilder());
        while (position < end && regex.Match(text, position) is { Success: true } match && match.Index < end)
        {
            var dataStart = match.Index + match.Length;
            if (!int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var length) || length > plain.Length - dataStart)
            {
                return (position, false, between.ToString());
            }

            isWhole &= IsBetweenEntries(plain.AsSpan(position..match.Index));
            between.Append(text, position, match.Index - position).Append('\n');
            add(match.Groups[1].Value, plain[dataStart..(dataStart + length)]);
            position = dataStart + length;
        }

        return (position, isWhole, between.ToString());
    }

    private static bool IsBetweenEntries(ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
        {
            if (value == '/' || !Type1Program.IsText(value))
            {
                return false;
            }
        }

        return true;
    }

    private static byte[] Charstring(byte[] data, int lenIV) => lenIV < 0 ? data : Type1Program.Decrypt(data, CharStringKey, lenIV);

    private static double[] Numbers(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(t => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN).Where(double.IsFinite).ToArray();

    /// <summary>The outline of a glyph by name, in font units.</summary>
    public GlyphShape? Outline(string name)
    {
        if (!CharStrings.TryGetValue(name, out var program))
        {
            return null;
        }

        var interpreter = new Type1CharString(Subrs, CharStrings);
        var commands = interpreter.Run(program);
        HasUnfinishedGlyph |= interpreter.IsUnfinished;
        return new GlyphShape(commands).Transform(FontMatrix);
    }
}
