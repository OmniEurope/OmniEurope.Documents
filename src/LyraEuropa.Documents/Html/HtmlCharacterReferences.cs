// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using System.Net;
using System.Text;

namespace LyraEuropa.Documents.Html;

/// <summary>
/// Decodes character references as the HTML standard reads them: besides the full <c>&amp;name;</c> and
/// numeric forms, the legacy Latin-1 names (<c>&amp;amp</c>, <c>&amp;nbsp</c>, <c>&amp;eacute</c>…) and numeric
/// references are also read without their semicolon, and the upper-case legacy spellings (<c>&amp;AMP;</c>,
/// <c>&amp;COPY</c>) as their lower-case names. In an attribute value, a legacy name without its semicolon that
/// is followed by a letter, a digit or <c>=</c> stays as written (so a query string keeps <c>&amp;copy=1</c>).
/// </summary>
internal static class HtmlCharacterReferences
{
    private static readonly string[] Legacy = [.. """
        AElig AMP Aacute Acirc Agrave Aring Atilde Auml COPY Ccedil ETH Eacute Ecirc Egrave Euml GT Iacute Icirc
        Igrave Iuml LT Ntilde Oacute Ocirc Ograve Oslash Otilde Ouml QUOT REG THORN Uacute Ucirc Ugrave Uuml Yacute
        aacute acirc acute aelig agrave amp aring atilde auml brvbar ccedil cedil cent copy curren deg divide eacute
        ecirc egrave eth euml frac12 frac14 frac34 gt iacute icirc iexcl igrave iquest iuml laquo lt macr micro
        middot nbsp not ntilde oacute ocirc ograve ordf ordm oslash otilde ouml para plusmn pound quot raquo reg sect
        shy sup1 sup2 sup3 szlig thorn times uacute ucirc ugrave uml uuml yacute yen yuml
        """.Split((char[])[' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).OrderByDescending(n => n.Length)];

    // Names of the HTML standard that start with a legacy name but that the base decoder does not know
    // (&centerdot;, &parallel;): left as written, never cut into the legacy name and stray letters (¢erdot;).
    private static readonly HashSet<string> LongerNames = new("""
        centerdot copysr divideontimes gtcc gtcir gtdot gtlPar gtquest gtrapprox gtrarr gtrdot gtreqless gtreqqless
        gtrless gtrsim ltcc ltcir ltdot lthree ltimes ltlarr ltquest ltrPar ltri ltrie ltrif notinE notindot notinva
        notinvb notinvc notni notniva notnivb notnivc parallel timesb timesbar timesd
        """.Split((char[])[' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);

    private static readonly Dictionary<string, string> UpperCase = new(StringComparer.Ordinal)
    {
        ["AMP"] = "amp", ["COPY"] = "copy", ["GT"] = "gt", ["LT"] = "lt", ["QUOT"] = "quot", ["REG"] = "reg",
    };

    public static string Decode(string text, bool attribute)
    {
        if (!text.Contains('&'))
        {
            return text;
        }

        StringBuilder? prepared = null;
        var copied = 0;
        for (var i = text.IndexOf('&'); i >= 0; i = i + 1 < text.Length ? text.IndexOf('&', i + 1) : -1)
        {
            var (replacement, end) = i + 1 < text.Length && text[i + 1] == '#' ? Numeric(text, i) : Named(text, i, attribute);
            if (replacement is null)
            {
                continue;
            }

            prepared ??= new StringBuilder(text.Length + 8);
            prepared.Append(text, copied, i - copied).Append(replacement);
            copied = end;
        }

        return WebUtility.HtmlDecode(prepared is null ? text : prepared.Append(text, copied, text.Length - copied).ToString());
    }

    // "&#38" or "&#x26" without its semicolon gets one. A value that is no character (zero, a surrogate, past
    // U+10FFFF or too long to read) becomes U+FFFD, with or without its semicolon, as the HTML standard reads it.
    private static (string? Replacement, int End) Numeric(string text, int i)
    {
        var hex = i + 2 < text.Length && text[i + 2] is 'x' or 'X';
        var start = i + (hex ? 3 : 2);
        var end = DigitsEnd(text, start, hex);
        if (end == start)
        {
            return (null, 0);
        }

        var semicolon = end < text.Length && text[end] == ';';
        if (!IsCharacter(text.AsSpan(start, end - start), hex))
        {
            return ("&#xFFFD;", semicolon ? end + 1 : end);
        }

        return semicolon ? (null, 0) : (text[i..end] + ";", end);
    }

    private static int DigitsEnd(string text, int start, bool hex)
    {
        var end = start;
        while (end < text.Length && (hex ? char.IsAsciiHexDigit(text[end]) : char.IsAsciiDigit(text[end])))
        {
            end++;
        }

        return end;
    }

    private static bool IsCharacter(ReadOnlySpan<char> digits, bool hex) =>
        int.TryParse(digits, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out var value)
        && value is > 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF);

    private static (string? Replacement, int End) Named(string text, int i, bool attribute)
    {
        var runEnd = i + 1;
        while (runEnd < text.Length && char.IsAsciiLetterOrDigit(text[runEnd]))
        {
            runEnd++;
        }

        if (runEnd == i + 1 || IsWholeName(text, i, runEnd))
        {
            return (null, 0);
        }

        var name = Array.Find(Legacy, n => n.Length <= runEnd - i - 1 && string.CompareOrdinal(text, i + 1, n, 0, n.Length) == 0);
        if (name is null)
        {
            return (null, 0);
        }

        var after = i + 1 + name.Length;
        var semicolon = after < text.Length && text[after] == ';';
        if (!semicolon && attribute && after < text.Length && (char.IsAsciiLetterOrDigit(text[after]) || text[after] == '='))
        {
            return (null, 0);
        }

        return ($"&{UpperCase.GetValueOrDefault(name, name)};", semicolon ? after + 1 : after);
    }

    // A run of letters and digits closed by a semicolon that is a complete reference, or the start of a longer one.
    private static bool IsWholeName(string text, int i, int runEnd) =>
        runEnd < text.Length && text[runEnd] == ';' && (Known(text[i..(runEnd + 1)]) || LongerNames.Contains(text[(i + 1)..runEnd]));

    private static bool Known(string reference) => WebUtility.HtmlDecode(reference) != reference;
}
