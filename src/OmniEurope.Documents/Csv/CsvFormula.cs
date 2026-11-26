// SPDX-License-Identifier: EUPL-1.2
using System.Buffers;
using System.Globalization;

namespace OmniEurope.Documents.Csv;

/// <summary>
/// Protection against formula injection (CSV injection): a spreadsheet opening a CSV runs a cell that
/// starts with <c>=</c>, <c>+</c>, <c>-</c> or <c>@</c> as a formula, also after leading white space or a
/// control character. Such a value is prefixed with an apostrophe so it stays text. A plain number
/// (<c>-12.5</c>) is left alone: it cannot run anything.
/// </summary>
public static class CsvFormula
{
    private static readonly SearchValues<char> CellBreaks = SearchValues.Create([(char)9, (char)10, (char)13]);

    private static readonly SearchValues<char> FormulaSigns = SearchValues.Create("=+-@");

    /// <summary>True when a spreadsheet would read <paramref name="value"/> as a formula.</summary>
    public static bool IsDangerous(ReadOnlySpan<char> value) => IsDangerous(value, numberCulture: null);

    // With numberCulture, the value is a number written by a number format in that culture: a leading + or - is
    // its sign when the rest reads as a number (-1 234,50 €, -25%, -1,23E+05). The format comes from the file, so a
    // format that displays anything else after the sign (-2+3+cmd|...) is checked like text.
    internal static bool IsDangerous(ReadOnlySpan<char> value, CultureInfo? numberCulture)
    {
        if (value.IsEmpty)
        {
            return false;
        }

        // A tab or line break first can start a new cell or row in a spreadsheet.
        if (CellBreaks.Contains(value[0]))
        {
            return true;
        }

        var start = 0;
        while (start < value.Length && (char.IsWhiteSpace(value[start]) || char.IsControl(value[start])))
        {
            start++;
        }

        // A formula sign, unless the whole value is a plain number such as -12.5 or +3.
        return start < value.Length && FormulaSigns.Contains(value[start])
            && !(numberCulture is not null && value[start] is '+' or '-' && IsSignedNumber(value[(start + 1)..], numberCulture.NumberFormat))
            && !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
    }

    // After the sign: digits, spaces, the culture's separators, percent and currency signs, an exponent whose own
    // sign follows its E, and once a digit is written a unit in letters (-5 kg). Anything else (an operator, a
    // parenthesis, a pipe, a letter before any digit) makes the value text.
    private static bool IsSignedNumber(ReadOnlySpan<char> rest, NumberFormatInfo format)
    {
        var symbols = string.Concat(format.NumberDecimalSeparator, format.NumberGroupSeparator, format.CurrencyDecimalSeparator,
            format.CurrencyGroupSeparator, format.PercentSymbol, format.PerMilleSymbol, format.CurrencySymbol, ".,'");
        var digit = false;
        for (var i = 0; i < rest.Length; i++)
        {
            var c = rest[i];
            digit |= char.IsAsciiDigit(c);
            var exponentSign = c is '+' or '-' && i > 0 && rest[i - 1] is 'E' or 'e';
            var unit = digit && char.IsLetter(c);
            if (!(char.IsAsciiDigit(c) || char.IsWhiteSpace(c) || unit || exponentSign
                || symbols.Contains(c) || char.GetUnicodeCategory(c) == UnicodeCategory.CurrencySymbol))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns <paramref name="value"/> prefixed with an apostrophe when it is dangerous.</summary>
    public static string Neutralize(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return IsDangerous(value) ? "'" + value : value;
    }
}
