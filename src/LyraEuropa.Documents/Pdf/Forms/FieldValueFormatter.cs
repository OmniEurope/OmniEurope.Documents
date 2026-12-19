// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using System.Text;

namespace LyraEuropa.Documents.Pdf.Forms;

/// <summary>
/// Writes a typed date or number the way a field's format shows it, as the standard format functions do: dates
/// with the pattern's tokens and English month and day names, numbers rounded half away from zero with the
/// separator style, currency and negative style. A red negative style is written with its sign or parentheses; the
/// red colour itself is left to viewers that run the format action.
/// </summary>
internal static class FieldValueFormatter
{
    private static readonly DateTimeFormatInfo Names = CultureInfo.InvariantCulture.DateTimeFormat;

    /// <summary>The text stored in the field (<c>V</c>) and the text its appearance shows.</summary>
    /// <exception cref="ArgumentException">A date for a number field, or a number for a date field.</exception>
    public static (string Stored, string Shown) Texts(string fieldName, PdfFieldFormat format, PdfFieldValue value, string text)
    {
        if (value.DateValue is { } date)
        {
            return format.Kind switch
            {
                PdfFieldFormatKind.Date or PdfFieldFormatKind.Time => Same(Date(date, format.Pattern!)),
                PdfFieldFormatKind.None => Same(text),
                _ => throw new ArgumentException($"Field '{fieldName}' has a {format.Kind} format and takes no date.", nameof(value)),
            };
        }

        if (value.NumberValue is { } number)
        {
            return format.Kind switch
            {
                PdfFieldFormatKind.Number => (text, Number(number, format)),
                PdfFieldFormatKind.Percent => (text, Number(number * 100, format with { Currency = null, Negative = PdfNegativeStyle.MinusSign }) + "%"),
                PdfFieldFormatKind.None => Same(text),
                _ => throw new ArgumentException($"Field '{fieldName}' has a {format.Kind} format and takes no number.", nameof(value)),
            };
        }

        return Same(text);
    }

    /// <summary>A date written with a date or time pattern.</summary>
    public static string Date(DateTime date, string pattern)
    {
        var text = new StringBuilder();
        for (var i = 0; i < pattern.Length;)
        {
            var letter = pattern[i];
            var count = 1;
            while (i + count < pattern.Length && pattern[i + count] == letter)
            {
                count++;
            }

            text.Append(Token(date, letter, count));
            i += count;
        }

        return text.ToString();
    }

    /// <summary>A number with the format's decimals, separators, currency and negative style.</summary>
    public static string Number(decimal value, PdfFieldFormat format)
    {
        var rounded = Math.Round(Math.Abs(value), format.Decimals, MidpointRounding.AwayFromZero);
        var digits = Separate(rounded.ToString("F" + format.Decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture), format.Separator);
        var body = format.Currency is not { } currency ? digits : format.CurrencyPrepended ? currency + digits : digits + currency;
        if (value >= 0 || rounded == 0)
        {
            return body;
        }

        return format.Negative is PdfNegativeStyle.Parentheses or PdfNegativeStyle.RedParentheses ? "(" + body + ")" : "-" + body;
    }

    private static (string, string) Same(string text) => (text, text);

    private static string Token(DateTime date, char letter, int count) => letter switch
    {
        'd' => Named(count, date.Day, Names.AbbreviatedDayNames[(int)date.DayOfWeek], Names.DayNames[(int)date.DayOfWeek]),
        'm' => Named(count, date.Month, Names.AbbreviatedMonthNames[date.Month - 1], Names.MonthNames[date.Month - 1]),
        'y' => Year(date.Year, count),
        'H' => Digits(count, date.Hour),
        'h' => Digits(count, date.Hour % 12 == 0 ? 12 : date.Hour % 12),
        'M' => Digits(count, date.Minute),
        's' => Digits(count, date.Second),
        't' => (date.Hour < 12 ? "am" : "pm")[..Math.Min(count, 2)],
        _ => new string(letter, count),
    };

    private static string Named(int count, int number, string abbreviated, string full) => count switch
    {
        1 or 2 => Digits(count, number),
        3 => abbreviated,
        _ => full,
    };

    private static string Year(int year, int count) => count switch
    {
        2 => (year % 100).ToString("00", CultureInfo.InvariantCulture),
        4 => year.ToString("0000", CultureInfo.InvariantCulture),
        _ => new string('y', count),
    };

    private static string Digits(int count, int number) => number.ToString(count == 1 ? "0" : "00", CultureInfo.InvariantCulture);

    // "1234.50" (invariant) with the style's group separator and decimal mark.
    private static string Separate(string invariant, PdfNumberSeparatorStyle style)
    {
        var (group, mark) = style switch
        {
            PdfNumberSeparatorStyle.DotDecimals => (string.Empty, "."),
            PdfNumberSeparatorStyle.DotGroupsCommaDecimals => (".", ","),
            PdfNumberSeparatorStyle.CommaDecimals => (string.Empty, ","),
            PdfNumberSeparatorStyle.ApostropheGroupsDotDecimals => ("'", "."),
            _ => (",", "."),
        };
        var point = invariant.IndexOf('.', StringComparison.Ordinal);
        var whole = point < 0 ? invariant : invariant[..point];
        var grouped = new StringBuilder();
        for (var i = 0; i < whole.Length; i++)
        {
            if (i > 0 && (whole.Length - i) % 3 == 0)
            {
                grouped.Append(group);
            }

            grouped.Append(whole[i]);
        }

        return point < 0 ? grouped.ToString() : grouped + mark + invariant[(point + 1)..];
    }
}
