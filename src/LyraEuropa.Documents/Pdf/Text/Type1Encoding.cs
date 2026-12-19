// SPDX-License-Identifier: EUPL-1.2
using System.Text.RegularExpressions;

namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>The built-in encoding of a Type 1 font program (<c>dup code /name put</c> entries), read both to decode
/// text and to draw glyphs.</summary>
internal static class Type1Encoding
{
    // A font program is untrusted input: the pattern matches in linear time and gives up after a fixed delay.
    public static readonly Regex Pattern = new(@"dup\s+(\d+)\s*/([^\s/\[\]{}()<>%]+)\s+put",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, Internal.RegexLimits.MatchTimeout);
}
