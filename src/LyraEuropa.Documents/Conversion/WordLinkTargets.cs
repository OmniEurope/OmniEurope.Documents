// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Markdown;

namespace LyraEuropa.Documents.Conversion;

/// <summary>The external addresses the HTML and Markdown conversions of a Word document keep for a hyperlink.</summary>
internal static class WordLinkTargets
{
    private static readonly string[] SafeSchemes = ["http", "https", "mailto"];

    /// <summary>The normalized address when <paramref name="target"/> is an http, https or mailto address (spaces and control characters ignored when reading the scheme), else null.</summary>
    public static string? Safe(string target)
    {
        var compact = new string(target.Where(c => !char.IsControl(c) && !char.IsWhiteSpace(c)).ToArray());
        return MarkdownUrl.SchemeOf(compact) is { } scheme && SafeSchemes.Contains(scheme, StringComparer.OrdinalIgnoreCase)
            ? MarkdownUrl.Normalize(compact)
            : null;
    }
}
