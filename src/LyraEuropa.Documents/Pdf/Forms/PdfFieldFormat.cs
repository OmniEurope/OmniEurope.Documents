// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Pdf.Forms;

/// <summary>What a field's format action makes of its value.</summary>
public enum PdfFieldFormatKind
{
    /// <summary>No format action, or a script that is not one of the standard format functions.</summary>
    None,

    /// <summary>A number, optionally with a currency (<c>AFNumber_Format</c>).</summary>
    Number,

    /// <summary>A percentage: the value times 100 followed by <c>%</c> (<c>AFPercent_Format</c>).</summary>
    Percent,

    /// <summary>A date written with a pattern (<c>AFDate_FormatEx</c>, <c>AFDate_Format</c>).</summary>
    Date,

    /// <summary>A time written with a pattern (<c>AFTime_FormatEx</c>, <c>AFTime_Format</c>).</summary>
    Time,

    /// <summary>A zip code, phone or social security number (<c>AFSpecial_Format</c>).</summary>
    Special,
}

/// <summary>How a number groups its thousands and writes its decimal mark; the values are the format functions' own.</summary>
public enum PdfNumberSeparatorStyle
{
    /// <summary><c>1,234.56</c>.</summary>
    CommaGroupsDotDecimals = 0,

    /// <summary><c>1234.56</c>.</summary>
    DotDecimals = 1,

    /// <summary><c>1.234,56</c>.</summary>
    DotGroupsCommaDecimals = 2,

    /// <summary><c>1234,56</c>.</summary>
    CommaDecimals = 3,

    /// <summary><c>1'234.56</c>.</summary>
    ApostropheGroupsDotDecimals = 4,
}

/// <summary>How a negative number is shown; the values are the format functions' own.</summary>
public enum PdfNegativeStyle
{
    /// <summary>A leading minus sign.</summary>
    MinusSign = 0,

    /// <summary>In red, without a sign in a viewer.</summary>
    Red = 1,

    /// <summary>Between parentheses.</summary>
    Parentheses = 2,

    /// <summary>Between parentheses, in red.</summary>
    RedParentheses = 3,
}

/// <summary>The special formats of <c>AFSpecial_Format</c>; the values are the function's own.</summary>
public enum PdfSpecialFormat
{
    /// <summary>A 5-digit zip code.</summary>
    ZipCode = 0,

    /// <summary>A zip code followed by 4 digits.</summary>
    ZipCodePlus4 = 1,

    /// <summary>A phone number.</summary>
    PhoneNumber = 2,

    /// <summary>A social security number.</summary>
    SocialSecurityNumber = 3,
}

/// <summary>
/// The format of a text field: what its format (<c>/AA /F</c>) and keystroke (<c>/AA /K</c>) JavaScript actions
/// make of the value with the standard format functions of the PDF format (ISO 32000-1 §12.6.4.17, §12.7.5).
/// Read by <see cref="PdfForm.Read"/>, written by <see cref="PdfForm.SetFormat"/>, applied by
/// <see cref="PdfForm.Fill"/> to dates and numbers given with <see cref="PdfFieldValue.Date(string, DateOnly)"/> or
/// <see cref="PdfFieldValue.Number"/>.
/// </summary>
public sealed record PdfFieldFormat
{
    /// <summary>The largest number of decimals a number or percent format takes.</summary>
    public const int MaxDecimals = 10;

    /// <summary>No format.</summary>
    public static PdfFieldFormat None { get; } = new();

    /// <summary>The kind of format.</summary>
    public PdfFieldFormatKind Kind { get; init; }

    /// <summary>The date or time pattern (for example <c>dd/mm/yyyy</c> or <c>HH:MM</c>): <c>d</c>, <c>dd</c>,
    /// <c>ddd</c>, <c>dddd</c> for the day, <c>m</c> to <c>mmmm</c> for the month, <c>yy</c> and <c>yyyy</c> for the
    /// year, <c>H</c>/<c>HH</c> (24 hours) or <c>h</c>/<c>hh</c> (12 hours), <c>M</c>/<c>MM</c> for minutes,
    /// <c>s</c>/<c>ss</c> for seconds and <c>t</c>/<c>tt</c> for am or pm; null for other kinds.</summary>
    public string? Pattern { get; init; }

    /// <summary>The number of decimals of a number or percent.</summary>
    public int Decimals { get; init; }

    /// <summary>The digit grouping and decimal mark of a number or percent.</summary>
    public PdfNumberSeparatorStyle Separator { get; init; }

    /// <summary>How a negative number is shown.</summary>
    public PdfNegativeStyle Negative { get; init; }

    /// <summary>The currency symbol of a number, written as given (spaces included), or null.</summary>
    public string? Currency { get; init; }

    /// <summary>The currency symbol comes before the number (else after it).</summary>
    public bool CurrencyPrepended { get; init; }

    /// <summary>The special format, for <see cref="PdfFieldFormatKind.Special"/>.</summary>
    public PdfSpecialFormat SpecialFormat { get; init; }

    /// <summary>A date written with a pattern such as <c>dd/mm/yyyy</c>.</summary>
    /// <exception cref="ArgumentException">An empty pattern.</exception>
    public static PdfFieldFormat Date(string pattern) => new() { Kind = PdfFieldFormatKind.Date, Pattern = RequirePattern(pattern) };

    /// <summary>A time written with a pattern such as <c>HH:MM</c>.</summary>
    /// <exception cref="ArgumentException">An empty pattern.</exception>
    public static PdfFieldFormat Time(string pattern) => new() { Kind = PdfFieldFormatKind.Time, Pattern = RequirePattern(pattern) };

    /// <summary>A number with a number of decimals, a separator style, a negative style and an optional currency.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Decimals outside 0 to <see cref="MaxDecimals"/>.</exception>
    public static PdfFieldFormat Number(int decimals, PdfNumberSeparatorStyle separator = PdfNumberSeparatorStyle.CommaGroupsDotDecimals,
        PdfNegativeStyle negative = PdfNegativeStyle.MinusSign, string? currency = null, bool currencyPrepended = true) => new()
        {
            Kind = PdfFieldFormatKind.Number,
            Decimals = RequireDecimals(decimals),
            Separator = separator,
            Negative = negative,
            Currency = string.IsNullOrEmpty(currency) ? null : currency,
            CurrencyPrepended = currencyPrepended,
        };

    /// <summary>A percentage with a number of decimals and a separator style.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Decimals outside 0 to <see cref="MaxDecimals"/>.</exception>
    public static PdfFieldFormat Percent(int decimals, PdfNumberSeparatorStyle separator = PdfNumberSeparatorStyle.CommaGroupsDotDecimals) =>
        new() { Kind = PdfFieldFormatKind.Percent, Decimals = RequireDecimals(decimals), Separator = separator };

    /// <summary>A zip code, phone or social security number.</summary>
    public static PdfFieldFormat Special(PdfSpecialFormat format) => new() { Kind = PdfFieldFormatKind.Special, SpecialFormat = format };

    private static string RequirePattern(string pattern)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        return pattern;
    }

    private static int RequireDecimals(int decimals)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(decimals);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(decimals, MaxDecimals);
        return decimals;
    }
}
