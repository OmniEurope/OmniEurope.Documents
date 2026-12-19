// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Excel.Formulas;

/// <summary>
/// What a worksheet function needs of the evaluator that calls it: the clock, the date system, the formula cell
/// and the evaluation of its arguments. The functions know only this contract, so that they do not depend on the
/// evaluator that dispatches to them.
/// </summary>
internal interface IFormulaContext
{
    /// <summary>The date and time TODAY and NOW give.</summary>
    DateTime Now { get; }

    /// <summary>True when serial numbers count from 1904.</summary>
    bool Date1904 { get; }

    /// <summary>The row and column of the formula being evaluated (ROW and COLUMN without argument).</summary>
    (int Row, int Column) Current { get; }

    /// <summary>Evaluates an argument.</summary>
    FormulaValue Evaluate(FormulaNode node);

    /// <summary>Applies an operation to a value, or to each element of an array.</summary>
    FormulaValue Map(FormulaValue value, Func<FormulaValue, FormulaValue> operation);
}
