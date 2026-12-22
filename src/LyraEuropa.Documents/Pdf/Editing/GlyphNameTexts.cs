// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LyraEuropa.Documents.Internal;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>A text the name of a glyph may stand for.</summary>
/// <param name="Text">The text.</param>
/// <param name="IsLoose">True when the name spells it only without its separators, letters of glyph names included: what merely resembles
/// removed text is then a coincidence.</param>
internal readonly record struct GlyphNameText(string Text, bool IsLoose);

/// <summary>
/// What the name of a glyph says beside the one letter most names stand for: the letters of a ligature (<c>Z_u_r</c>,
/// <c>uni005A00750072</c>, <c>u005A_u0075_u0072</c>, <c>Zu_r</c>, <c>Z.sc_u.sc_r.sc</c>), what follows a dot, and words that are no name of
/// a letter. The name of one letter or sign (<c>A</c>, <c>seven</c>, <c>uni00E9</c>, <c>minute</c>), with or without a usual
/// ending (<c>a.sc</c>), says nothing.
/// </summary>
internal static class GlyphNameTexts
{
    // Names of signs that are words too, and that GlyphNames does not read.
    private static readonly HashSet<string> Signs = new(StringComparer.Ordinal)
    {
        "aleph", "angle", "apple", "block", "circle", "congruent", "dong", "element", "emptyset", "equivalence", "estimated", "existential", "female", "franc", "gradient", "house", "increment", "intersection", "kip", "lira", "litre",
        "male", "micro", "minute", "naira", "ohm", "orthogonal", "overline", "overscore", "perpendicular", "peseta", "peso", "prescription", "proportional", "ruble", "rupee", "schwa", "second", "shade", "sheqel", "similar", "sun", "therefore", "union", "universal", "won",
    };

    // Kinds of letters that a name may end with instead of saying them after a dot: Asmall, oneoldstyle.
    private static readonly string[] Kinds = ["small", "oldstyle", "superior", "inferior"];

    // What fonts write after a dot for another drawing of a letter: a feature of the format, a kind, a number.
    private static readonly Regex Ending = Pattern("^(?:(?:aalt|alt|c2pc|c2sc|calt|cap|caps|case|ccmp|comp|component|cswh|cv|dflt|dlig|dnom|fina|frac|hist|hlig|init|inferior|isol|liga|lf|lnum|locl|medi|num|numr|old|oldstyle|onum|ordn|osf|"
        + "pcap|pnum|rlig|salt|sc|sinf|small|smcp|ss|subs|sup|superior|sups|swsh|tf|titl|tnum|tosf|unic|var|zero)?[0-9]{0,2}|locl[A-Z]{3})$");

    // Letters written by their numbers, wherever they stand in a part.
    private static readonly Regex Numbered = Pattern("uni(?:[0-9A-F]{4})+|u[0-9A-F]{4,6}", RegexOptions.IgnoreCase);
    private static readonly Regex Digits = Pattern("^(?:[0-9A-F]{4})+$|^[0-9A-F]{5,6}$", RegexOptions.IgnoreCase);

    // A program is untrusted input: the patterns match in linear time and give up after a fixed delay.
    private static Regex Pattern(string pattern, RegexOptions options = RegexOptions.None) => new(pattern, options | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, RegexLimits.MatchTimeout);

    /// <summary>The texts of a name, each once; none when it says nothing but one letter.</summary>
    public static IReadOnlyCollection<GlyphNameText> Of(string name)
    {
        if (IsOneLetter(name))
        {
            return [];
        }

        // Fonts write names in bytes: some are UTF-8.
        var names = Ascii.IsValid(name) || name.Any(c => c > '\u00FF') ? [name] : RedactionTextForms.Of(Encoding.Latin1.GetBytes(name)).Prepend(name).Distinct(StringComparer.Ordinal);
        var texts = new Dictionary<string, GlyphNameText>(StringComparer.Ordinal);
        foreach (var text in names.SelectMany(Read).Where(t => t.Text.Length > 1 && t.Text.Any(char.IsLetterOrDigit)))
        {
            // The strict reading of a text comes first.
            texts.TryAdd(text.Text, text);
        }

        return texts.Values;
    }

    private static IEnumerable<GlyphNameText> Read(string name)
    {
        var pieces = name.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var last = pieces.Length;
        while (last > 1 && Ending.IsMatch(pieces[last - 1]))
        {
            last--;
        }

        pieces = pieces[..last];
        if (last == 0 || (last == 1 && IsOneLetter(pieces[0])))
        {
            yield break;
        }

        // The words that are no name of a letter, as they are.
        var parts = pieces.SelectMany(Parts).ToList();
        foreach (var part in parts.Where(p => !IsKnown(p)))
        {
            yield return new GlyphNameText(part, false);
        }

        // Each piece with its separators, for a line or a number that has some, then all of them without.
        foreach (var piece in pieces.Where(p => !IsOneLetter(p)))
        {
            yield return new GlyphNameText(Spelled(piece), false);
            yield return new GlyphNameText(Joined(Parts(piece)), false);
        }

        yield return new GlyphNameText(Joined(parts), false);

        // The parts of a ligature may each have an ending of their own.
        yield return new GlyphNameText(Joined(name.Split('_').SelectMany(p => Parts(p.Split('.')[0]))), false);
        yield return new GlyphNameText(string.Concat(parts), true);
    }

    private static bool IsOneLetter(string name) => name.Length < 2 || Signs.Contains(name) || (!name.Contains('.', StringComparison.Ordinal) && Letters(name) is { } text && new StringInfo(text).LengthInTextElements == 1);

    private static bool IsKnown(string part) => part.Length < 2 || Signs.Contains(part) || Letters(part) is not null;

    // The letters a name stands for; null when it is none of the names known here.
    private static string? Letters(string name) =>
        GlyphNames.ToUnicode(name) ?? (Array.Find(Kinds, k => name.Length > k.Length && name.EndsWith(k, StringComparison.Ordinal)) is { } kind ? GlyphNames.ToUnicode(name[..^kind.Length]) : null);

    private static string Decoded(string part) => Letters(part) ?? Numbered.Replace(part, match => Number(match.Value));

    // The prefix is written in lower case in the names of the format.
    private static string Number(string text) => GlyphNames.ToUnicode(text.StartsWith("uni", StringComparison.OrdinalIgnoreCase) ? "uni" + text[3..] : "u" + text[1..]) ?? text;

    private static IEnumerable<string> Parts(string piece) => piece.Split([.. piece.Where(c => !char.IsLetterOrDigit(c)).Distinct()], StringSplitOptions.RemoveEmptyEntries);

    private static string Spelled(string piece)
    {
        var (text, start) = (new StringBuilder(), 0);
        for (var at = 0; at <= piece.Length; at++)
        {
            if (at == piece.Length || !char.IsLetterOrDigit(piece[at]))
            {
                text.Append(Decoded(piece[start..at])).Append(piece.AsSpan(at, at == piece.Length ? 0 : 1));
                start = at + 1;
            }
        }

        return text.ToString();
    }

    // After a letter written by its number, digits alone are the next one: uni005A_0055.
    private static string Joined(IEnumerable<string> parts)
    {
        var (text, isNumbered) = (new StringBuilder(), false);
        foreach (var part in parts)
        {
            var isNumber = isNumbered && Digits.IsMatch(part);
            text.Append(isNumber ? Number((part.Length % 4 == 0 ? "uni" : "u") + part) : Decoded(part));
            isNumbered = isNumber || Numbered.IsMatch(part);
        }

        return text.ToString();
    }
}
