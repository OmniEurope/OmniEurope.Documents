// SPDX-License-Identifier: EUPL-1.2
namespace OmniEurope.Documents.Internal;

/// <summary>The longest a pattern may run on one input: document content is untrusted, so no pattern is left unbounded.</summary>
internal static class RegexLimits
{
    public static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(5);
}
