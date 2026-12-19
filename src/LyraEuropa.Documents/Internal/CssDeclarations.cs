// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Internal;

/// <summary>The declarations of a CSS style attribute.</summary>
internal static class CssDeclarations
{
    /// <summary>The declarations of a style attribute (<c>width:120pt;height:3cm</c>) by property name, case-insensitive, with <c>!important</c> dropped from the values.</summary>
    public static Dictionary<string, string> Parse(string? style)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var declaration in (style ?? string.Empty).Split(';'))
        {
            var colon = declaration.IndexOf(':');
            if (colon > 0)
            {
                result[declaration[..colon].Trim()] = declaration[(colon + 1)..].Replace("!important", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
            }
        }

        return result;
    }
}
