// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using System.Text;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Forms;

/// <summary>
/// Reads and writes a field's format: the format (<c>/AA /F</c>) and keystroke (<c>/AA /K</c>) JavaScript actions
/// calling the standard format functions of the PDF format. Only a script that is a single call of one of those
/// functions with arguments of the expected types is understood; anything else reads as no format.
/// </summary>
internal static class FieldFormatScript
{
    // The patterns of AFDate_Format(n) and AFTime_Format(n), by index.
    private static readonly string[] DatePatterns =
    [
        "m/d", "m/d/yy", "mm/dd/yy", "mm/yy", "d-mmm", "d-mmm-yy", "dd-mmm-yy", "yy-mm-dd", "mmm-yy", "mmmm-yy", "mmm d, yyyy", "mmmm d, yyyy",
        "m/d/yy h:MM tt", "m/d/yy HH:MM",
    ];

    private static readonly string[] TimePatterns = ["HH:MM", "h:MM tt", "HH:MM:ss", "h:MM:ss tt"];

    private static readonly Dictionary<string, Func<List<Argument>, PdfFieldFormat?>> Functions = new(StringComparer.Ordinal)
    {
        ["AFNumber_Format"] = Number,
        ["AFNumber_Keystroke"] = Number,
        ["AFPercent_Format"] = Percent,
        ["AFPercent_Keystroke"] = Percent,
        ["AFDate_FormatEx"] = a => Pattern(a, PdfFieldFormat.Date),
        ["AFDate_KeystrokeEx"] = a => Pattern(a, PdfFieldFormat.Date),
        ["AFDate_Format"] = a => Indexed(a, DatePatterns, PdfFieldFormat.Date),
        ["AFDate_Keystroke"] = a => Indexed(a, DatePatterns, PdfFieldFormat.Date),
        ["AFTime_FormatEx"] = a => Pattern(a, PdfFieldFormat.Time),
        ["AFTime_KeystrokeEx"] = a => Pattern(a, PdfFieldFormat.Time),
        ["AFTime_Format"] = a => Indexed(a, TimePatterns, PdfFieldFormat.Time),
        ["AFTime_Keystroke"] = a => Indexed(a, TimePatterns, PdfFieldFormat.Time),
        ["AFSpecial_Format"] = Special,
        ["AFSpecial_Keystroke"] = Special,
    };

    /// <summary>One argument of the call: its text, unquoted when it was a string literal.</summary>
    private sealed record Argument(string Text, bool Quoted);

    /// <summary>The format of a text or combo box field; none for other kinds.</summary>
    public static PdfFieldFormat Read(PdfObjectStore store, FormFieldNode field) =>
        field.Kind is PdfFieldKind.Text or PdfFieldKind.ComboBox ? Read(store, field.Dictionary) : PdfFieldFormat.None;

    /// <summary>The format of a field: its format action, else its keystroke action, else none.</summary>
    public static PdfFieldFormat Read(PdfObjectStore store, PdfDictionary field)
    {
        var actions = store.Get<PdfDictionary>(field, "AA");
        return Parse(Script(store, actions, "F")) ?? Parse(Script(store, actions, "K")) ?? PdfFieldFormat.None;
    }

    /// <summary>The format and keystroke scripts of a format, or null for none.</summary>
    public static (string Format, string Keystroke)? Scripts(PdfFieldFormat format) => format.Kind switch
    {
        PdfFieldFormatKind.Number => Pair("AFNumber", string.Create(CultureInfo.InvariantCulture,
            $"{format.Decimals}, {(int)format.Separator}, {(int)format.Negative}, 0, {Quote(format.Currency ?? string.Empty)}, {(format.CurrencyPrepended ? "true" : "false")}")),
        PdfFieldFormatKind.Percent => Pair("AFPercent", string.Create(CultureInfo.InvariantCulture, $"{format.Decimals}, {(int)format.Separator}")),
        PdfFieldFormatKind.Date => ($"AFDate_FormatEx({Quote(format.Pattern!)});", $"AFDate_KeystrokeEx({Quote(format.Pattern!)});"),
        PdfFieldFormatKind.Time => ($"AFTime_FormatEx({Quote(format.Pattern!)});", $"AFTime_KeystrokeEx({Quote(format.Pattern!)});"),
        PdfFieldFormatKind.Special => Pair("AFSpecial", ((int)format.SpecialFormat).ToString(CultureInfo.InvariantCulture)),
        _ => null,
    };

    /// <summary>The format of one script, or null when it is not a single call of a standard format function.</summary>
    public static PdfFieldFormat? Parse(string? script)
    {
        var call = script?.Trim().TrimEnd(';').TrimEnd();
        var open = call?.IndexOf('(', StringComparison.Ordinal) ?? -1;
        if (call is null || open <= 0 || call[^1] != ')' || !Functions.TryGetValue(call[..open].Trim(), out var function))
        {
            return null;
        }

        return Arguments(call[(open + 1)..^1]) is { } arguments ? function(arguments) : null;
    }

    private static (string, string) Pair(string function, string arguments) => ($"{function}_Format({arguments});", $"{function}_Keystroke({arguments});");

    private static string? Script(PdfObjectStore store, PdfDictionary? actions, string key)
    {
        if (store.Get<PdfDictionary>(actions, key) is not { } action || (store.Get(action, "S") as PdfName)?.Value != "JavaScript")
        {
            return null;
        }

        try
        {
            return store.Get(action, "JS") switch
            {
                PdfStream stream => PdfTextEncoding.Decode(store.DecodeBytes(stream)),
                PdfString text => text.ToText(),
                _ => null,
            };
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException)
        {
            return null;
        }
    }

    // The comma separated arguments; string literals in single or double quotes with backslash escapes.
    private static List<Argument>? Arguments(string text)
    {
        var arguments = new List<Argument>();
        var index = 0;
        while (index < text.Length)
        {
            var argument = NextArgument(text, ref index);
            if (argument is null)
            {
                return null;
            }

            arguments.Add(argument);
        }

        return arguments;
    }

    private static Argument? NextArgument(string text, ref int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        var argument = index < text.Length && text[index] is '"' or '\'' ? Literal(text, ref index) : Bare(text, ref index);
        while (index < text.Length && char.IsWhiteSpace(text[index]))
        {
            index++;
        }

        if (index < text.Length && text[index] != ',')
        {
            return null;
        }

        index++;
        return argument;
    }

    private static Argument? Literal(string text, ref int index)
    {
        var quote = text[index++];
        var value = new StringBuilder();
        while (index < text.Length && text[index] != quote)
        {
            if (text[index] == '\\' && index + 1 < text.Length)
            {
                index++;
            }

            value.Append(text[index++]);
        }

        if (index >= text.Length)
        {
            return null;
        }

        index++;
        return new Argument(value.ToString(), true);
    }

    private static Argument Bare(string text, ref int index)
    {
        var start = index;
        while (index < text.Length && text[index] != ',')
        {
            index++;
        }

        return new Argument(text[start..index].Trim(), false);
    }

    private static PdfFieldFormat? Number(List<Argument> a)
    {
        if (a.Count < 2 || Integer(a[0]) is not { } decimals || Integer(a[1]) is not { } separator || decimals > PdfFieldFormat.MaxDecimals
            || !Enum.IsDefined((PdfNumberSeparatorStyle)separator))
        {
            return null;
        }

        var negative = a.Count > 2 ? Integer(a[2]) : 0;
        var currency = a.Count > 4 ? a[4] : new Argument(string.Empty, true);
        var prepend = a.Count > 5 ? Boolean(a[5]) : true;
        if (negative is null || !Enum.IsDefined((PdfNegativeStyle)negative) || !currency.Quoted || prepend is null)
        {
            return null;
        }

        return PdfFieldFormat.Number(decimals, (PdfNumberSeparatorStyle)separator, (PdfNegativeStyle)negative, currency.Text, prepend.Value);
    }

    private static PdfFieldFormat? Percent(List<Argument> a) =>
        a.Count >= 2 && Integer(a[0]) is { } decimals && decimals <= PdfFieldFormat.MaxDecimals && Integer(a[1]) is { } separator
            && Enum.IsDefined((PdfNumberSeparatorStyle)separator)
            ? PdfFieldFormat.Percent(decimals, (PdfNumberSeparatorStyle)separator)
            : null;

    private static PdfFieldFormat? Special(List<Argument> a) =>
        a.Count == 1 && Integer(a[0]) is { } special && Enum.IsDefined((PdfSpecialFormat)special) ? PdfFieldFormat.Special((PdfSpecialFormat)special) : null;

    private static PdfFieldFormat? Pattern(List<Argument> a, Func<string, PdfFieldFormat> create) =>
        a.Count == 1 && a[0] is { Quoted: true } pattern && !string.IsNullOrWhiteSpace(pattern.Text) ? create(pattern.Text) : null;

    private static PdfFieldFormat? Indexed(List<Argument> a, string[] patterns, Func<string, PdfFieldFormat> create) =>
        a.Count == 1 && Integer(a[0]) is { } index && index < patterns.Length ? create(patterns[index]) : null;

    private static int? Integer(Argument argument) =>
        !argument.Quoted && int.TryParse(argument.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static bool? Boolean(Argument argument) => argument switch
    {
        { Quoted: false, Text: "true" or "1" } => true,
        { Quoted: false, Text: "false" or "0" } => false,
        _ => null,
    };

    private static string Quote(string text) => "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
