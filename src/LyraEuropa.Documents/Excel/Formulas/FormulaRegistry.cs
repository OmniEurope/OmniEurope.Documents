// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Excel.Formulas;

/// <summary>The functions the engine computes, by name, and the call that dispatches a formula node to one of them.</summary>
internal static class FormulaRegistry
{
    private static readonly Dictionary<string, FormulaFunction> Functions = Build();

    public static IEnumerable<string> Names => Functions.Keys;

    public static bool IsKnown(string name) => Functions.ContainsKey(name);

    public static FormulaValue Call(IFormulaContext context, CallNode call) =>
        Functions.TryGetValue(call.Name, out var function)
            ? call.Arguments.Count < function.Min || call.Arguments.Count > function.Max ? FormulaValue.ValueError : FormulaFunctions.Guarded(() => function.Compute(context, call.Arguments))
            : FormulaValue.Name;

    private static Dictionary<string, FormulaFunction> Build()
    {
        var registry = new Dictionary<string, FormulaFunction>(StringComparer.Ordinal);
        MathFunctions.Register(registry);
        LogicalFunctions.Register(registry);
        LookupFunctions.Register(registry);
        TextFunctions.Register(registry);
        DateFunctions.Register(registry);
        return registry;
    }
}
