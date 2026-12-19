// SPDX-License-Identifier: EUPL-1.2
using System.Text.RegularExpressions;
using LyraEuropa.Documents.Excel.Formulas;

namespace LyraEuropa.Documents.Tests.Excel.Formulas;

/// <summary>A wildcard match that runs past its time limit is reported as a formula error, never as a raw exception.</summary>
public sealed class FormulaWildcardTimeoutTests
{
    [Fact]
    public void A_match_timeout_inside_a_function_gives_the_value_error()
    {
        var result = FormulaFunctions.Guarded(() => throw new RegexMatchTimeoutException("input", "pattern", TimeSpan.FromMilliseconds(1)));

        Assert.Equal(FormulaValue.ValueError, result);
    }

    [Fact]
    public void A_function_that_does_not_time_out_keeps_its_result()
    {
        Assert.Equal(FormulaValue.True, FormulaFunctions.Guarded(() => FormulaValue.True));
    }
}
