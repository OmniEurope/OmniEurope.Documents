// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Excel.Formulas;

/// <summary>The order in which Excel compares two values, shared by the operators and the functions.</summary>
internal static class FormulaOrder
{
    /// <summary>
    /// Orders two values as Excel compares them: numbers before text before booleans, text without regard to case;
    /// a blank is 0, empty text or FALSE, whichever it is compared with.
    /// </summary>
    public static int Compare(FormulaValue a, FormulaValue b)
    {
        if (a.Kind == ValueKind.Blank)
        {
            a = Empty(b);
        }

        if (b.Kind == ValueKind.Blank)
        {
            b = Empty(a);
        }

        var rank = Rank(a).CompareTo(Rank(b));
        if (rank != 0)
        {
            return rank;
        }

        return a.Kind == ValueKind.Text
            ? string.Compare(a.Text, b.Text, StringComparison.OrdinalIgnoreCase)
            : a.Number.CompareTo(b.Number);
    }

    private static FormulaValue Empty(FormulaValue other) => other.Kind switch
    {
        ValueKind.Text => FormulaValue.Of(string.Empty),
        ValueKind.Boolean => FormulaValue.False,
        _ => FormulaValue.Of(0),
    };

    private static int Rank(FormulaValue value) => value.Kind switch
    {
        ValueKind.Number => 0,
        ValueKind.Text => 1,
        _ => 2,
    };
}
