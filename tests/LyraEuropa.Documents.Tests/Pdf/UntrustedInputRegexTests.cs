// SPDX-License-Identifier: EUPL-1.2
using System.Reflection;
using System.Text.RegularExpressions;
using LyraEuropa.Documents.Excel.Formulas;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Rendering.Fonts;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>Document content is untrusted: every pattern of the package must stop on its own.</summary>
public sealed class UntrustedInputRegexTests
{
    [Fact]
    public void Every_static_pattern_of_the_package_has_a_match_timeout()
    {
        var assemblies = new[] { typeof(PdfXref).Assembly, typeof(LyraEuropa.Documents.Fonts.DocumentFonts).Assembly };
        var fields = assemblies.SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(f => !f.IsLiteral && HoldsRegex(f.FieldType))
            .ToList();

        Assert.True(fields.Count >= 10, "the patterns of the package are expected as static fields");
        Assert.True(fields.Any(f => f.FieldType.IsArray), "arrays of patterns (tuples included) must be covered");
        foreach (var field in fields)
        {
            var patterns = Patterns(field.GetValue(null)).ToList();
            Assert.NotEmpty(patterns);
            Assert.All(patterns, p => Assert.NotEqual(Regex.InfiniteMatchTimeout, p.MatchTimeout));
        }
    }

    [Fact]
    public void The_pattern_walk_finds_a_pattern_inside_an_array_of_tuples()
    {
        var unbounded = new Regex("a");
        object value = new (Regex Pattern, int Index)[] { (unbounded, 1) };
        Assert.True(HoldsRegex(value.GetType()));
        Assert.Same(unbounded, Assert.Single(Patterns(value)));
    }

    // A field type holds a pattern when it is one, or an array, collection or tuple whose element types do.
    private static bool HoldsRegex(Type type) =>
        type == typeof(Regex)
        || (type.IsArray && HoldsRegex(type.GetElementType()!))
        || (type.IsGenericType && type.GetGenericArguments().Any(HoldsRegex));

    private static IEnumerable<Regex> Patterns(object? value)
    {
        switch (value)
        {
            case Regex regex:
                yield return regex;
                break;
            case System.Collections.IEnumerable items and not string:
                foreach (var item in items)
                {
                    foreach (var inner in Patterns(item))
                    {
                        yield return inner;
                    }
                }

                break;
            case System.Runtime.CompilerServices.ITuple tuple:
                for (var i = 0; i < tuple.Length; i++)
                {
                    foreach (var inner in Patterns(tuple[i]))
                    {
                        yield return inner;
                    }
                }

                break;
        }
    }
    [Fact]
    public void The_type1_encoding_pattern_is_bounded_and_non_backtracking()
    {
        Assert.NotEqual(Regex.InfiniteMatchTimeout, Type1Encoding.Pattern.MatchTimeout);
        Assert.True(Type1Encoding.Pattern.Options.HasFlag(RegexOptions.NonBacktracking));
        var matches = Type1Encoding.Pattern.Matches("dup 65 /A put\ndup 66 /B put noise dup x /C put");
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
