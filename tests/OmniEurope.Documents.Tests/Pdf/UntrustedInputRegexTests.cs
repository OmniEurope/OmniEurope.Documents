// SPDX-License-Identifier: EUPL-1.2
using System.Reflection;
using System.Text.RegularExpressions;
using OmniEurope.Documents.Excel.Formulas;
using OmniEurope.Documents.Pdf.Reading;
using OmniEurope.Documents.Pdf.Rendering.Fonts;

namespace OmniEurope.Documents.Tests.Pdf;

/// <summary>Document content is untrusted: every pattern of the package must stop on its own.</summary>
public sealed class UntrustedInputRegexTests
{
    [Fact]
    public void Every_static_pattern_of_the_package_has_a_match_timeout()
    {
        var fields = typeof(PdfXref).Assembly.GetTypes()
            .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(f => f.FieldType == typeof(Regex) && !f.IsLiteral)
            .ToList();

        Assert.True(fields.Count >= 10, "the patterns of the package are expected as static fields");
        Assert.All(fields, f => Assert.NotEqual(Regex.InfiniteMatchTimeout, ((Regex)f.GetValue(null)!).MatchTimeout));
    }

    [Fact]
    public void The_type1_encoding_pattern_is_bounded_and_non_backtracking()
    {
        Assert.NotEqual(Regex.InfiniteMatchTimeout, Type1Font.EncodingPattern.MatchTimeout);
        Assert.True(Type1Font.EncodingPattern.Options.HasFlag(RegexOptions.NonBacktracking));
        var matches = Type1Font.EncodingPattern.Matches("dup 65 /A put\ndup 66 /B put noise dup x /C put");
        Assert.Equal(["65:A", "66:B"], matches.Select(m => $"{m.Groups[1].Value}:{m.Groups[2].Value}"));
    }

    [Fact]
    public void The_object_header_scan_is_bounded_and_finds_the_same_objects()
    {
        Assert.NotEqual(Regex.InfiniteMatchTimeout, PdfXref.ObjectHeader.MatchTimeout);
        var matches = PdfXref.ObjectHeader.Matches("%PDF-1.4\n1 0 obj\n<<>>\nendobj\n12345 2 obj\n99 0 objx\n7 0 obj");
        Assert.Equal(["1 0", "12345 2", "7 0"], matches.Select(m => $"{m.Groups[1].Value} {m.Groups[2].Value}"));
    }

    [Fact]
    public void The_wildcard_pattern_is_bounded_and_keeps_its_meaning()
    {
        var regex = FormulaFunctions.Wildcard("a*c?", whole: true);
        Assert.NotEqual(Regex.InfiniteMatchTimeout, regex.MatchTimeout);
        Assert.Matches(regex, "ABCD");
        Assert.DoesNotMatch(regex, "ABC");
    }
}
