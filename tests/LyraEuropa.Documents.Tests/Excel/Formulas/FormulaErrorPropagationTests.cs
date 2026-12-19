// SPDX-License-Identifier: EUPL-1.2
using static LyraEuropa.Documents.Tests.Excel.Formulas.FormulaFixture;

namespace LyraEuropa.Documents.Tests.Excel.Formulas;

/// <summary>
/// An error in an argument is the result of the function that reads it (D1 of <see cref="FormulaFixture"/> holds #DIV/0!), and an
/// argument outside the domain of a function gives the error the specification names. Every expected value follows from the
/// function's definition in ECMA-376 part 1, §18.17.7.
/// </summary>
public sealed class FormulaErrorPropagationTests
{
    [Theory]
    [InlineData("CONCAT(D1)", "#DIV/0!")]
    [InlineData("CONCAT(\"a\",D1)", "#DIV/0!")]
    [InlineData("LEFT(D1,2)", "#DIV/0!")]
    [InlineData("LEFT(\"abc\",D1)", "#DIV/0!")]
    [InlineData("RIGHT(D1)", "#DIV/0!")]
    [InlineData("MID(D1,1,2)", "#DIV/0!")]
    [InlineData("MID(\"abc\",D1,2)", "#DIV/0!")]
    [InlineData("MID(\"abc\",1,D1)", "#DIV/0!")]
    [InlineData("REPT(D1,2)", "#DIV/0!")]
    [InlineData("REPT(\"a\",D1)", "#DIV/0!")]
    [InlineData("SUBSTITUTE(D1,\"a\",\"b\")", "#DIV/0!")]
    [InlineData("SUBSTITUTE(\"abc\",\"a\",\"b\",D1)", "#DIV/0!")]
    [InlineData("SUBSTITUTE(\"abc\",\"a\",\"b\",0)", "#VALUE!")]
    [InlineData("REPLACE(D1,1,1,\"x\")", "#DIV/0!")]
    [InlineData("REPLACE(\"abc\",0,1,\"x\")", "#VALUE!")]
    [InlineData("REPLACE(\"abc\",1,-1,\"x\")", "#VALUE!")]
    [InlineData("FIND(D1,\"abc\")", "#DIV/0!")]
    [InlineData("FIND(\"a\",\"abc\",D1)", "#DIV/0!")]
    [InlineData("FIND(\"a\",\"abc\",5)", "#VALUE!")]
    [InlineData("FIND(\"a\",\"abc\",0)", "#VALUE!")]
    [InlineData("SEARCH(\"a*c\",\"xyz\")", "#VALUE!")]
    [InlineData("TEXT(D1,\"0\")", "#DIV/0!")]
    [InlineData("TEXT(1,D1)", "#DIV/0!")]
    public void Text_functions(string formula, string error)
    {
        Assert.Equal(Error(error), Evaluate(formula));
    }

    [Theory]
    [InlineData("SUBSTITUTE(\"abc\",\"\",\"x\")", "abc")]
    [InlineData("SUBSTITUTE(\"abcabc\",\"c\",\"x\",3)", "abcabc")]
    [InlineData("SUBSTITUTE(\"abcabc\",\"c\",\"x\",2)", "abcabx")]
    [InlineData("REPLACE(\"abc\",9,2,\"x\")", "abcx")]
    [InlineData("REPLACE(\"abcdef\",2,99,\"x\")", "ax")]
    public void Text_functions_at_the_edge_of_their_domain(string formula, string expected)
    {
        Assert.Equal(expected, Evaluate(formula));
    }

    [Theory]
    [InlineData("DATE(D1,1,1)", "#DIV/0!")]
    [InlineData("DATE(2026,D1,1)", "#DIV/0!")]
    [InlineData("DATE(10000,1,1)", "#NUM!")]
    [InlineData("DATE(9999,13,1)", "#NUM!")]
    [InlineData("TIME(D1,0,0)", "#DIV/0!")]
    [InlineData("TIME(-1,0,0)", "#NUM!")]
    [InlineData("YEAR(D1)", "#DIV/0!")]
    [InlineData("WEEKDAY(D1)", "#DIV/0!")]
    [InlineData("WEEKDAY(40000,D1)", "#DIV/0!")]
    [InlineData("WEEKDAY(40000,4)", "#NUM!")]
    [InlineData("EDATE(D1,1)", "#DIV/0!")]
    [InlineData("EDATE(40000,D1)", "#DIV/0!")]
    [InlineData("EDATE(40000,120000)", "#NUM!")]
    [InlineData("EDATE(40000,-100000)", "#NUM!")]
    [InlineData("EOMONTH(40000,100000)", "#NUM!")]
    [InlineData("DATEDIF(D1,40000,\"D\")", "#DIV/0!")]
    [InlineData("DATEDIF(40000,D1,\"D\")", "#DIV/0!")]
    [InlineData("DATEDIF(40000,41000,D1)", "#DIV/0!")]
    [InlineData("DATEDIF(41000,40000,\"D\")", "#NUM!")]
    [InlineData("DATEDIF(40000,41000,\"X\")", "#NUM!")]
    public void Date_functions(string formula, string error)
    {
        Assert.Equal(Error(error), Evaluate(formula));
    }

    [Theory]
    [InlineData("VLOOKUP(D1,A1:B5,2,FALSE)", "#DIV/0!")]
    [InlineData("VLOOKUP(1,A1:B5,D1,FALSE)", "#DIV/0!")]
    [InlineData("VLOOKUP(1,A1:B5,0,FALSE)", "#VALUE!")]
    [InlineData("VLOOKUP(1,A1:B5,3,FALSE)", "#REF!")]
    [InlineData("MATCH(D1,A1:A5,0)", "#DIV/0!")]
    [InlineData("MATCH(1,A1:A5,D1)", "#DIV/0!")]
    [InlineData("MATCH(1,A1:C5,0)", "#N/A")]
    [InlineData("MATCH(\"a\",A1:A5,1)", "#N/A")]
    [InlineData("INDEX(A1:A5,D1)", "#DIV/0!")]
    [InlineData("INDEX(A1:A5,1,D1)", "#DIV/0!")]
    [InlineData("INDEX(A1:B5,-1,1)", "#VALUE!")]
    [InlineData("INDEX(A1:B5,9,1)", "#REF!")]
    [InlineData("XLOOKUP(D1,A1:A5,A1:A5)", "#DIV/0!")]
    [InlineData("XLOOKUP(1,A1:A5,A1:A5,\"x\",D1)", "#DIV/0!")]
    [InlineData("XLOOKUP(1,A1:A5,A1:A3)", "#VALUE!")]
    [InlineData("XLOOKUP(\"pomme\",C1:C5,A1:A5,\"absent\",-1)", "absent")]
    [InlineData("XLOOKUP(\"pomme\",C1:C5,A1:A5,\"absent\",1)", 2.0)]
    public void Lookup_functions(string formula, object expected)
    {
        Assert.Equal(expected is string code && code.StartsWith('#') ? Error(code) : expected, Evaluate(formula));
    }

    [Theory]
    [InlineData("MOD(D1,2)", "#DIV/0!")]
    [InlineData("MOD(2,D1)", "#DIV/0!")]
    [InlineData("POWER(D1,2)", "#DIV/0!")]
    [InlineData("POWER(2,D1)", "#DIV/0!")]
    [InlineData("ROUND(D1,1)", "#DIV/0!")]
    [InlineData("ROUND(1,D1)", "#DIV/0!")]
    [InlineData("CEILING(D1,1)", "#DIV/0!")]
    [InlineData("CEILING(4,D1)", "#DIV/0!")]
    [InlineData("CEILING(4,0)", "#DIV/0!")]
    [InlineData("SUMPRODUCT(A1:A3,A1:A2)", "#VALUE!")]
    [InlineData("SUMPRODUCT(D1:D2,A1:A2)", "#DIV/0!")]
    [InlineData("SUMIF(A1:A5,\">0\",D1:D5)", "#DIV/0!")]
    [InlineData("COUNTIFS(A1:A5,\">0\",A1:A2,\">0\")", "#VALUE!")]
    public void Mathematical_functions(string formula, string error)
    {
        Assert.Equal(Error(error), Evaluate(formula));
    }

    [Theory]
    [InlineData("CEILING(0,0)", 0.0)]
    [InlineData("ROUND(1.5,30)", 1.5)]
    [InlineData("ROUND(1E16,2)", 1e16)]
    public void Mathematical_functions_at_the_edge_of_their_domain(string formula, double expected)
    {
        Assert.Equal(expected, (double)Evaluate(formula)!, 12);
    }

    [Theory]
    [InlineData("IF(D1,1,2)", "#DIV/0!")]
    [InlineData("IFS(TRUE,1,FALSE)", "#VALUE!")]
    [InlineData("CHOOSE(D1,\"a\")", "#DIV/0!")]
    [InlineData("SWITCH(D1,1,\"a\")", "#DIV/0!")]
    [InlineData("SWITCH(1,D1,\"a\")", "#DIV/0!")]
    public void Logical_functions(string formula, string error)
    {
        Assert.Equal(Error(error), Evaluate(formula));
    }
}
