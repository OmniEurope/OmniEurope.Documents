// SPDX-License-Identifier: EUPL-1.2

namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>
/// Follows the programs that draw the glyphs of a compact (CFF) font, to know which glyphs draw others: a program that ends with
/// four operands draws an accented letter from two glyphs, given by their codes in the standard encoding. Only what
/// certainly leads there is followed; anything else (a calculation, an operator of another format, a subroutine that is not
/// there) makes the answer unknown.
/// </summary>
internal sealed class CompactParts(byte[] font, CompactLayout layout, CompactGlyphs glyphs)
{
    private const int DeepestCall = 10;
    private const int MostOperands = 48;
    private const int MostSteps = 20_000_000;

    // The operators that declare stems, and those that move and draw.
    private static readonly byte[] Stems = [1, 3, 18, 23];
    private static readonly byte[] Lines = [4, 5, 6, 7, 8, 21, 22, 24, 25, 26, 27, 30, 31];

    private readonly Lazy<ILookup<string, int>> _named = new(() => Enumerable.Range(0, layout.Outlines.Count).ToLookup(glyphs.Name));
    private readonly List<double> _operands = [];
    private int _steps;
    private int _stems;
    private bool _isWidthRead;

    /// <summary>How a program goes on after an operator.</summary>
    private enum Next
    {
        Continue,
        Return,
        End,
        Unknown,
    }

    /// <summary>The glyphs with all those they draw, and the first one, which stands for any missing one; null when one of their programs
    /// cannot be followed for certain.</summary>
    public HashSet<int>? With(IEnumerable<int> drawn)
    {
        var (all, pending) = (new HashSet<int>(), new Stack<int>(drawn.Append(0)));
        while (pending.TryPop(out var glyph))
        {
            if (glyph < 0 || glyph >= layout.Outlines.Count || !all.Add(glyph))
            {
                continue;
            }

            if (Drawn(glyph) is not { } parts)
            {
                return null;
            }

            parts.ForEach(pending.Push);
        }

        return all;
    }

    // The glyphs one glyph draws: none for most.
    private List<int>? Drawn(int glyph)
    {
        _operands.Clear();
        (_stems, _isWidthRead) = (0, false);
        var (start, end) = layout.Outlines[glyph];

        // A program without an end stops there all the same.
        var next = layout.IsForeign ? Next.Unknown : Follow(start, end, layout.Own(glyph), 0);
        if (next is Next.Unknown or Next.Return)
        {
            return null;
        }

        // The width may come first, when nothing before took it.
        return _operands.Count switch
        {
            < 4 => [],
            4 => Accented(),
            5 when !_isWidthRead => Accented(),
            _ => null,
        };
    }

    // The two glyphs of an accented letter. Fonts whose glyphs have no names have no such letters; some viewers draw them all the same.
    private List<int>? Accented()
    {
        var (letter, accent) = (Named(_operands[^2]), Named(_operands[^1]));
        return letter.Count == 0 || accent.Count == 0 ? null : [.. letter, .. accent];
    }

    private List<int> Named(double code) => layout.IsKeyed || CffStandardStrings.OfCode(code) is not { } name ? [] : [.. _named.Value[name]];

    private Next Follow(int start, int end, IReadOnlyList<(int Start, int End)> own, int depth)
    {
        var at = start;
        while (at < end)
        {
            if (++_steps > MostSteps || _operands.Count > MostOperands)
            {
                return Next.Unknown;
            }

            var code = font[at++];
            if (code is 28 or >= 32)
            {
                _operands.Add(Number(code, ref at));
                continue;
            }

            var next = code switch
            {
                10 or 29 => Call(code == 10 ? own : layout.Shared, own, depth),
                12 => Escaped(font[at++]),
                19 or 20 => Masked(ref at),
                _ => Plain(code),
            };
            if (next != Next.Continue)
            {
                return next;
            }
        }

        // An operator cut by the end of its program.
        return at > end ? Next.Unknown : Next.Continue;
    }

    private double Number(byte first, ref int at)
    {
        switch (first)
        {
            case 28:
                at += 2;
                return (short)((font[at - 2] << 8) | font[at - 1]);
            case <= 246:
                return first - 139;
            case <= 250:
                return ((first - 247) * 256) + font[at++] + 108;
            case <= 254:
                return (-(first - 251) * 256) - font[at++] - 108;
            default:
                at += 4;
                return ((font[at - 4] << 24) | (font[at - 3] << 16) | (font[at - 2] << 8) | font[at - 1]) / 65536.0;
        }
    }

    private Next Plain(byte code)
    {
        switch (code)
        {
            case 11:
                return Next.Return;
            case 14:
                return Next.End;
            default:
                _stems += Array.IndexOf(Stems, code) < 0 ? 0 : _operands.Count / 2;
                return Array.IndexOf(Stems, code) < 0 && Array.IndexOf(Lines, code) < 0 ? Next.Unknown : Drew();
        }
    }

    // The flexes, and an old hint that draws nothing. The others calculate.
    private Next Escaped(byte code) => code is 0 or 34 or 35 or 36 or 37 ? Drew() : Next.Unknown;

    private Next Drew()
    {
        _operands.Clear();
        _isWidthRead = true;
        return Next.Continue;
    }

    // One bit for each stem follows; those still among the operands count.
    private Next Masked(ref int at)
    {
        _stems += _operands.Count / 2;
        at += (_stems + 7) / 8;
        return Drew();
    }

    private Next Call(IReadOnlyList<(int Start, int End)> subroutines, IReadOnlyList<(int Start, int End)> own, int depth)
    {
        if (_operands.Count == 0 || depth >= DeepestCall)
        {
            return Next.Unknown;
        }

        var number = _operands[^1] + (subroutines.Count < 1240 ? 107 : subroutines.Count < 33900 ? 1131 : 32768);
        _operands.RemoveAt(_operands.Count - 1);
        if (number != Math.Floor(number) || number < 0 || number >= subroutines.Count)
        {
            return Next.Unknown;
        }

        var (start, end) = subroutines[(int)number];
        var next = Follow(start, end, own, depth + 1);
        return next == Next.Return ? Next.Continue : next;
    }
}
