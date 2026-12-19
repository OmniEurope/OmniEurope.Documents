// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Internal;

/// <summary>The longest a pattern may run on one input: document content is untrusted, so no pattern is left unbounded.</summary>
internal static class RegexLimits
{
    public static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Runs a read of untrusted content; a pattern that hits <see cref="MatchTimeout"/> is reported as damaged data, the timeout kept as inner exception.</summary>
    public static T ReadBounded<T>(Func<T> read, string what)
    {
        try
        {
            return read();
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException exception)
        {
            throw new InvalidDataException($"{what} took too long to read.", exception);
        }
    }
}
