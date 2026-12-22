// SPDX-License-Identifier: EUPL-1.2
using System.Text.RegularExpressions;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>The text a redaction was asked to remove: a string or a pattern. Both are looked for in a text as it is
/// written, then with its ligatures, accents and spaces in one form.</summary>
internal abstract class RedactionTarget
{
    public static RedactionTarget Of(string text, bool ignoreCase) => new Literal(text, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    public static RedactionTarget Of(Regex pattern) => new Pattern(pattern);

    /// <summary>The matches in a text of a page line, taken as it is or, when <paramref name="folded"/>, already folded.</summary>
    public abstract IEnumerable<(int Start, int Length)> Matches(string text, bool folded);

    /// <summary>Whether a line contains the text only once its spaces are taken off: its letters are drawn too far
    /// apart to make the words asked for. Only a string is looked for that way.</summary>
    public virtual bool IsSpacedOut(string folded) => false;

    /// <summary>Whether the text a page shows, one line for each string drawn, contains the text. The strings of two
    /// cells may follow each other there: a pattern is not looked for across them.</summary>
    public virtual bool IsInPage(string text) => IsIn(text);

    /// <summary>Whether a text holds something close to the text asked for that is not it: another case, other accents
    /// (<c>Straße</c> for <c>Strasse</c>), letters drawn apart, or a match cut over several strings.</summary>
    public abstract bool Resembles(string text);

    /// <summary>Whether a value read outside the page lines contains the text, over line ends too.</summary>
    public abstract bool IsIn(string value);

    /// <summary>Whether a folded page line has to be searched even when it is the line itself.</summary>
    public abstract bool Folds { get; }

    private sealed class Literal(string text, StringComparison comparison) : RedactionTarget
    {
        // Without its spaces, a shorter text would be found across the words of any other.
        private const int MinimumJoined = 4;
        private const int MinimumAcrossWords = 8;

        private readonly string _folded = RedactionTextForms.Fold(text);
        private readonly SpacedText _joined = SpacedText.Of(RedactionTextForms.Fold(text), c => !char.IsWhiteSpace(c));
        private readonly TextNeedles _needle = Needle(SpacedText.Of(RedactionTextForms.Fold(text), c => !char.IsWhiteSpace(c)));

        private readonly string _plain = RedactionTextForms.WithoutAccents(RedactionTextForms.Fold(text)).ToLowerInvariant();
        private readonly TextNeedles _plainNeedle = Needle(SpacedText.Of(RedactionTextForms.WithoutAccents(RedactionTextForms.Fold(text)), c => !char.IsWhiteSpace(c)));
        private readonly string? _reversed = RedactionTextForms.Reversed(RedactionTextForms.WithoutSpaces(RedactionTextForms.Fold(text)));

        private static TextNeedles Needle(SpacedText joined)
        {
            var needle = new TextNeedles();
            needle.Add(joined.Text, MinimumJoined);
            return needle;
        }

        public override bool Folds => _folded != text;

        public override IEnumerable<(int Start, int Length)> Matches(string line, bool folded)
        {
            var sought = folded ? _folded : text;
            for (var index = Next(line, sought, 0); index >= 0; index = Next(line, sought, index + sought.Length))
            {
                yield return (index, sought.Length);
            }
        }

        private int Next(string line, string sought, int start) => sought.Length == 0 ? -1 : line.IndexOf(sought, start, comparison);

        public override bool IsIn(string value)
        {
            var folded = RedactionTextForms.Fold(value);
            return value.Contains(text, comparison) || (_folded.Length > 0 && folded.Contains(_folded, comparison)) || JoinedIn(folded) || (folded.Contains('\n') && JoinedIn(RedactionTextForms.Unhyphenated(folded)));
        }

        public override bool IsSpacedOut(string folded) => !Matches(folded, folded: true).Any() && (JoinedIn(folded) || ApartIn(folded) || ReversedIn(folded));

        // A name of two or three letters is looked for in letters that stand alone only.
        private bool ApartIn(string folded) => _joined.Text.Length > 1 && RedactionTextForms.LettersApart(folded.Split(' ')).Any(w => w.Contains(RedactionTextForms.WithoutSpaces(_folded), comparison));

        private bool ReversedIn(string folded) => _reversed is not null && RedactionTextForms.WithoutSpaces(folded).Contains(_reversed, comparison);

        public override bool Resembles(string text)
        {
            if (_plain.Length < 2)
            {
                return false;
            }

            var plain = RedactionTextForms.WithoutAccents(RedactionTextForms.Fold(text)).ToLowerInvariant();
            return plain.Contains(_plain, StringComparison.Ordinal) || SpacedText.Of(plain, c => !char.IsWhiteSpace(c)).Has(_plainNeedle, MinimumAcrossWords);
        }

        // Whatever the spaces and line ends. The case is compared apart: the needles are in lower case.
        private bool JoinedIn(string folded) =>
            _joined.Text.Length >= MinimumJoined && SpacedText.Of(folded, c => !char.IsWhiteSpace(c)).Has(_needle, MinimumAcrossWords)
            && (comparison == StringComparison.OrdinalIgnoreCase || RedactionTextForms.WithoutSpaces(folded).Contains(RedactionTextForms.WithoutSpaces(_folded), comparison));
    }

    private sealed class Pattern(Regex pattern) : RedactionTarget
    {
        private readonly Regex _folded = Folded(pattern);

        // A pattern written with decomposed accents or ligatures would not match a folded text.
        private static Regex Folded(Regex pattern)
        {
            var text = pattern.ToString();
            var folded = RedactionTextForms.FoldLetters(text);
            return text == folded ? pattern : new Regex(folded, pattern.Options, pattern.MatchTimeout);
        }

        public override bool Folds => !ReferenceEquals(_folded, pattern);

        public override IEnumerable<(int Start, int Length)> Matches(string line, bool folded) =>
            (folded ? _folded : pattern).Matches(line).Where(m => m.Length > 0).Select(m => (m.Index, m.Length));

        public override bool IsInPage(string text) => Matches(text, folded: false).Any() || Matches(RedactionTextForms.Fold(text), folded: true).Any();

        // The strings of a line are drawn one by one: a match may be cut at any of them.
        public override bool Resembles(string text)
        {
            var folded = RedactionTextForms.Fold(text);
            return folded.Contains('\n') && (Matches(folded.Replace("\n", string.Empty, StringComparison.Ordinal), folded: true).Any() || Matches(folded.Replace('\n', ' '), folded: true).Any());
        }

        public override bool IsIn(string value)
        {
            if (Matches(value, folded: false).Any())
            {
                return true;
            }

            var folded = RedactionTextForms.Fold(value);
            var joined = RedactionTextForms.Unhyphenated(folded);
            return new[] { folded, RedactionTextForms.SingleSpaced(folded), joined, folded.Replace("\n", string.Empty, StringComparison.Ordinal) }
                .Where(v => v != value).Distinct(StringComparer.Ordinal).Any(v => Matches(v, folded: true).Any());
        }
    }
}
