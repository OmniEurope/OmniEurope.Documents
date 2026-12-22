// SPDX-License-Identifier: EUPL-1.2
using System.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// The numbers of removed lines, to tell whether a page still shows one of them, whatever is between its digits (spaces,
/// points, commas, hyphens, slashes, brackets, a plus sign) and with or without its decimals. A number counts from five
/// digits, or eight when it is made of several numbers set apart by spaces (a telephone, an account); one of four digits
/// counts when it stands alone and is no year from 1900 to 2099. Of a number of more than eight digits the last eight are
/// enough. Numbers of one to three digits, years, and numbers of four digits beside others are on most pages: they are left out.
/// A date with its digits in another order, or a part of a number, is another number.
/// </summary>
internal sealed class RemovedNumbers
{
    private const int LoneLength = 4;
    private const int Shortest = 5;
    private const int ShortestApart = 8;
    private const int LongestApart = 20;
    private const int End = 8;

    // What is between two digits of a number is short: a row of points leads to another one.
    private const int LongestSeparator = 3;

    private readonly HashSet<string> _numbers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ends = new(StringComparer.Ordinal);

    /// <summary>One number as it is written: its digits, those before its decimals when it has some, and whether it is an
    /// ordinary number, with its thousands set apart or not, rather than a date or a reference.</summary>
    private readonly record struct Number(string Digits, string? Whole, bool IsPlain)
    {
        public string? Lone => (IsPlain ? Digits : Whole) is { Length: LoneLength } digits && string.CompareOrdinal(digits, "1900") is var from && (from < 0 || string.CompareOrdinal(digits, "2099") > 0) ? digits : null;
    }

    private readonly record struct Group(string Digits, char Separator);

    /// <summary>Adds the numbers of a line.</summary>
    public void Add(string line)
    {
        foreach (var run in Runs(line))
        {
            if (run is [{ Lone: { } lone }])
            {
                _numbers.Add(lone);
            }

            foreach (var number in Spellings(run))
            {
                _numbers.Add(number);
                if (number.Length > End)
                {
                    _ends.Add(number[^End..]);
                }
            }
        }
    }

    /// <summary>Whether a text shows one of the numbers.</summary>
    public bool AreIn(string text) => _numbers.Count > 0 && Runs(text).Any(run =>
        run.Exists(n => n.Lone is { } lone && _numbers.Contains(lone)) || Spellings(run).Any(n => _numbers.Contains(n) || (n.Length >= End && _ends.Contains(n[^End..]))));

    // The numbers of a run, then those that follow one another taken as one.
    private static IEnumerable<string> Spellings(List<Number> run)
    {
        for (var first = 0; first < run.Count; first++)
        {
            var before = string.Empty;
            for (var last = first; last < run.Count && (last == first || before.Length + run[last].Digits.Length <= LongestApart); last++)
            {
                var minimum = last == first ? Shortest : ShortestApart;
                foreach (var digits in new[] { run[last].Digits, run[last].Whole })
                {
                    if (digits is not null && before.Length + digits.Length >= minimum)
                    {
                        yield return before + digits;
                    }
                }

                before += run[last].Digits;
            }
        }
    }

    // The numbers with nothing but separators between them.
    private static IEnumerable<List<Number>> Runs(string text)
    {
        var run = new List<Number>();
        var number = new List<Group>();
        var end = -1;
        for (var at = 0; at < text.Length;)
        {
            if (!char.IsAsciiDigit(text[at]))
            {
                at++;
                continue;
            }

            var start = at;
            while (at < text.Length && char.IsAsciiDigit(text[at]))
            {
                at++;
            }

            var group = new Group(text[start..at], end < 0 ? '\0' : Separator(text.AsSpan(end, start - end)));
            end = at;
            if (number.Count > 0 && !Continues(number, group))
            {
                run.Add(Read(number));
                number.Clear();
                if (group.Separator == '\0')
                {
                    yield return run;
                    run = [];
                }
            }

            number.Add(group);
        }

        if (number.Count > 0)
        {
            run.Add(Read(number));
            yield return run;
        }
    }

    // The sign between two groups of digits, a space when there is one, nothing when they do not belong together.
    private static char Separator(ReadOnlySpan<char> between)
    {
        var separator = '\0';
        foreach (var c in between)
        {
            if (char.IsWhiteSpace(c))
            {
                separator = ' ';
            }
            else if (c is not ('.' or ',' or '-' or '\u2011' or '\u2013' or '/' or '(' or ')' or '+'))
            {
                return '\0';
            }
            else if (separator != ' ')
            {
                separator = c;
            }
        }

        return between.Length <= LongestSeparator ? separator : '\0';
    }

    private static bool Continues(List<Group> number, Group next) => next.Separator switch
    {
        '\0' => false,
        ' ' => next.Digits.Length == 3 && IsPlain(number) && number.Skip(1).All(g => g.Separator == ' '),
        ',' => next.Digits.Length <= 3,
        _ => true,
    };

    // One group of digits, or thousands set apart: 4250, 4 250, 4.250, 4,250.
    private static bool IsPlain(List<Group> number) =>
        number.Count == 1 || (number[0].Digits.Length <= 3 && number[1].Separator is ' ' or '.' or ',' && number.Skip(1).All(g => g.Digits.Length == 3 && g.Separator == number[1].Separator));

    private static Number Read(List<Group> number)
    {
        var digits = new StringBuilder().AppendJoin(string.Empty, number.Select(g => g.Digits)).ToString();
        var last = number[^1];
        var hasDecimals = number.Count > 1 && last.Separator is ',' or '.' && last.Digits.Length <= 2 && IsPlain(number.GetRange(0, number.Count - 1));
        return new Number(digits, hasDecimals ? digits[..^last.Digits.Length] : null, IsPlain(number));
    }
}
