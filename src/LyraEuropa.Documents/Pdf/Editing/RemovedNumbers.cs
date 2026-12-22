// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// The numbers of removed lines, to tell whether a page still shows one of them. Where a number ends is not decided: digits
/// with a space between them can be one number (142 500) or two cells of a table. A page shows a number when one of its groups
/// of digits, or several that follow one another, make it. Between two groups stand one to three characters: spaces, points,
/// commas, hyphens, apostrophes, slashes, brackets, plus signs; a colon is none of them.
/// <para>A number counts from five digits, its decimals included; cut by spaces, from eight, or from five when three digits
/// follow each space. Of a number of more than eight digits the last eight are enough. One of four digits counts when it is
/// the only number of its row in what was removed, only spaces set it apart from others on the page, and it is no year from
/// 1900 to 2099.</para>
/// <para>In what was removed, every group of five digits or more is a number, and so is what stands between two spaces, with and
/// without its decimals. Two are left out there. The start of a telephone: less than eight digits cut by spaces, without
/// decimals, that start with 0 or follow a plus sign and have another number after them (02 555 in 02 555 12 34, but also 012 345
/// in 012 345 12 and 12 500 in +12 500 3; not 1 250,00 in +1 250,00 3 480,00). The hundreds of an amount: three digits and
/// their decimals after a space and one to three digits (500,00 in 1 500,00, but also 848,53 in 2 848,53, a quantity and a
/// price), unless a sign stands between them (2 -848,53) or the digits before cannot be thousands (0 848,53).</para>
/// <para>A date and the thousands of an amount after it (15/04/2026 11 400,91) make a number only against the same digits written
/// otherwise: lines of a statement share the end of their dates and their thousands (04/2026 11), while a date or an amount shown again is
/// found by itself.</para>
/// <para>Everywhere, three digits after a point, a comma or an apostrophe belong to the one to three digits before it: 1.250,00
/// does not show 250,00.</para>
/// </summary>
internal sealed class RemovedNumbers
{
    private const int LoneLength = 4;
    private const int Shortest = 5;
    private const int End = 8;

    // What is between two digits of a number is short: a row of points leads to another one.
    private const int LongestSeparator = 3;

    private readonly HashSet<string> _numbers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ends = new(StringComparer.Ordinal);

    // The same for those that run from a date into what follows it.
    private readonly HashSet<string> _dated = new(StringComparer.Ordinal);

    /// <summary>Adds the numbers of a line.</summary>
    public void Add(string line)
    {
        foreach (var row in Rows(line))
        {
            foreach (var reading in row.Readings().Where(row.IsRemoved))
            {
                (reading.Digits.Length == End && row.LeavesDate(reading) ? _dated : reading.IsLong ? _ends : _numbers).Add(reading.Digits);
            }
        }
    }

    /// <summary>Whether a text shows one of the numbers.</summary>
    public bool AreIn(string text) => _numbers.Count + _ends.Count + _dated.Count > 0 && Rows(text).Any(row => row.Readings().Any(reading =>
        (reading.Digits.Length == End && (_ends.Contains(reading.Digits) || (_dated.Contains(reading.Digits) && !row.LeavesDate(reading))))
        || (!reading.IsLong && _numbers.Contains(reading.Digits) && row.IsShown(reading))));

    /// <summary>Digits, and the sign before them: a space when there is one, nothing at the start of a row.</summary>
    private readonly record struct Group(string Digits, char Separator, bool IsAfterPlus, bool IsAfterSpaceOnly);

    /// <summary>The groups from one to another taken as one number: its digits, or the last eight when it is longer.</summary>
    private readonly record struct Reading(int First, int Last, string Digits, bool IsLong);

    // The groups of digits with nothing but separators between them.
    private static IEnumerable<Row> Rows(string text)
    {
        var groups = new List<Group>();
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

            var separator = end < 0 ? '\0' : Separator(text.AsSpan(end, start - end));

            // A comma before more than three digits stands between two numbers.
            separator = separator == ',' && at - start > 3 ? ' ' : separator;
            if (separator == '\0' && groups.Count > 0)
            {
                yield return new Row(groups);
                groups = [];
            }

            groups.Add(new Group(text[start..at], separator, start > 0 && text[start - 1] == '+', end >= 0 && text.AsSpan(end, start - end).IsWhiteSpace()));
            end = at;
        }

        if (groups.Count > 0)
        {
            yield return new Row(groups);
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
            else if (c is not ('.' or ',' or '-' or '\u2010' or '\u2011' or '\u2013' or '\'' or '\u2019' or '/' or '(' or ')' or '+'))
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

    /// <summary>Groups of digits that follow one another, and the numbers they can be read as.</summary>
    private sealed class Row(List<Group> groups)
    {
        /// <summary>Every way to take groups that follow one another as one number, those of one to three digits aside. Past
        /// eight digits, more groups before them change nothing.</summary>
        public IEnumerable<Reading> Readings()
        {
            for (var last = 0; last < groups.Count; last++)
            {
                var digits = string.Empty;
                for (var first = last; first >= 0 && digits.Length <= End; first--)
                {
                    digits = groups[first].Digits + digits;
                    if (digits.Length >= LoneLength)
                    {
                        yield return digits.Length > End ? new Reading(first, last, digits[^End..], true) : new Reading(first, last, digits, false);
                    }
                }
            }
        }

        /// <summary>Whether a page that shows these groups shows the number.</summary>
        public bool IsShown(Reading number) => number.Digits.Length switch
        {
            LoneLength => IsPlain(number.First, number.Last) && StartsApart(number.First) && EndsApart(number),
            _ => IsNumber(number),
        };

        /// <summary>Whether the number is one of those that these groups, which were removed, can stand for.</summary>
        public bool IsRemoved(Reading number) => number switch
        {
            { IsLong: true } => EndsApart(number) || number.First == number.Last,
            { Digits.Length: LoneLength } => IsPlain(number.First, number.Last) && IsWhole(number) && !IsYear(number.Digits),
            _ when number.First == number.Last => true,
            _ => StartsApart(number.First) && EndsApart(number) && IsNumber(number) && !IsStartOfTelephone(number) && !IsHundreds(number),
        };

        /// <summary>Whether the number runs from a date into what a space sets apart after it.</summary>
        public bool LeavesDate(Reading number)
        {
            for (var last = number.First; last < number.Last; last++)
            {
                if (groups[last + 1].Separator == ' ' && IsDate(last))
                {
                    return true;
                }
            }

            return false;
        }

        // Whether a group ends a date with its whole year: 15/04/2026, 15.4.2026, 2026-04-15.
        private bool IsDate(int last) =>
            last >= 2 && StartsApart(last - 2) && groups[last].Separator is '/' or '.' or '-' && groups[last - 1].Separator == groups[last].Separator
            && (IsDate(groups[last - 2].Digits, groups[last - 1].Digits, groups[last].Digits) || IsDate(groups[last].Digits, groups[last - 1].Digits, groups[last - 2].Digits));

        private static bool IsDate(string day, string month, string year) =>
            year.Length == 4 && IsYear(year) && IsUpTo(day, 31) && IsUpTo(month, 31) && (IsUpTo(day, 12) || IsUpTo(month, 12));

        private static bool IsUpTo(string digits, int most) => digits.Length <= 2 && int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture) is var value && value > 0 && value <= most;

        private static bool IsYear(string digits) => string.CompareOrdinal(digits, "1900") >= 0 && string.CompareOrdinal(digits, "2099") <= 0;

        private bool IsNumber(Reading number) =>
            number.Digits.Length >= End || (number.Digits.Length >= Shortest && Spaces(number).All(g => g.Digits.Length == 3) && !IsInsideAnother(number));

        // The groups of a number that a space sets apart from the one before.
        private IEnumerable<Group> Spaces(Reading number)
        {
            for (var i = number.First + 1; i <= number.Last; i++)
            {
                if (groups[i].Separator == ' ')
                {
                    yield return groups[i];
                }
            }
        }

        // One group of digits, or thousands set apart: 4250, 4 250, 4.250, 4,250, 4'250.
        private bool IsPlain(int first, int last)
        {
            for (var i = first + 1; i <= last; i++)
            {
                if (groups[i].Digits.Length != 3 || groups[i].Separator != groups[first + 1].Separator || !(groups[i].Separator == ' ' || IsThousandsSign(groups[i].Separator)))
                {
                    return false;
                }
            }

            return first == last || groups[first].Digits.Length <= 3;
        }

        private static bool IsThousandsSign(char c) => c is '.' or ',' or '\'' or '\u2019';

        // 250,00 or 250.000 in 1.250.000,00: no space, so no other number.
        private bool IsInsideAnother(Reading number) =>
            (CanBeThousands(number.First) && IsThousandsSign(groups[number.First].Separator))
            || (!HasDecimals(number) && CanBeThousands(number.Last + 1) && IsThousandsSign(groups[number.Last + 1].Separator));

        // Three digits after one to three others.
        private bool CanBeThousands(int group) => group > 0 && group < groups.Count && groups[group].Digits.Length == 3 && groups[group - 1].Digits.Length <= 3;

        private bool IsDecimals(int group) => groups[group] is { Separator: '.' or ',', Digits.Length: <= 2 };

        private bool HasDecimals(Reading number) => number.Last > number.First && IsDecimals(number.Last);

        private bool StartsApart(int group) => groups[group].Separator is '\0' or ' ';

        private bool IsEnd(int group) => group == groups.Count || groups[group].Separator == ' ';

        private bool EndsApart(Reading number) =>
            IsEnd(number.Last + 1) || (IsDecimals(number.Last + 1) && IsEnd(number.Last + 2) && IsPlain(number.First, number.Last));

        private bool IsWhole(Reading number) =>
            number.First == 0 && (IsEndOfRow(number.Last) || (IsEndOfRow(number.Last + 1) && IsDecimals(number.Last + 1)));

        private bool IsEndOfRow(int group) => group == groups.Count - 1;

        // 02 555 in 02 555 12 34, 32 475 in +32 475 12 34 56. An amount has decimals: 1 250,00 in +1 250,00 3 480,00.
        private bool IsStartOfTelephone(Reading number) =>
            number.Digits.Length < End && !HasDecimals(number) && IsBeforeAnother(number.Last) && Spaces(number).Any() && (groups[number.First].Digits[0] == '0' || groups[number.First].IsAfterPlus);

        private bool IsBeforeAnother(int group) => !IsEndOfRow(group) && groups[group + 1].Separator == ' ';

        // The thousands before it are set apart by a space, like another number would be: 500,00 in 1 500,00. A sign before it
        // tells another number: 500,00 in 1 -500,00.
        private bool IsHundreds(Reading number) =>
            HasDecimals(number) && number.Last == number.First + 1 && CanBeThousands(number.First) && StartsApart(number.First - 1)
            && groups[number.First].IsAfterSpaceOnly && (groups[number.First - 1].Digits[0] != '0' || CanBeThousands(number.First - 1));
    }
}
