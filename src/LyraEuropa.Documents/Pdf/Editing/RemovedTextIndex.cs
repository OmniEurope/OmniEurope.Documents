// SPDX-License-Identifier: EUPL-1.2
using System.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>Lines of text and their words, to find them in other texts (see <see cref="RemovedText"/> for the rules).</summary>
internal sealed class RemovedTextIndex
{
    private const int MinimumLength = 4;
    private const int MinimumInside = 5;

    // What two ways of writing a telephone or an account number have in common.
    private const int NumberEnd = 8;

    // A line found without its punctuation, or across the words of a value that starts or ends inside one, is a
    // coincidence when it is short.
    private const int MinimumBare = 6;
    private const int MinimumAcrossWords = 8;

    // Capitalised where they start a sentence, and in nearly every text: not a sign of the removed one.
    private static readonly HashSet<string> Common = new(StringComparer.Ordinal)
    {
        "le", "la", "les", "un", "une", "des", "du", "de", "et", "en", "au", "aux", "ce", "ces", "cet", "il", "ils", "je", "tu", "on", "ou", "où", "sur", "par", "pas",
        "que", "qui", "son", "sa", "ses", "mon", "ma", "mes", "nos", "vos", "est", "a", "à", "ne", "ni", "si", "se", "sans", "mr", "mme", "dr", "me", "st", "ste", "no",
        "the", "an", "of", "to", "in", "at", "by", "for", "and", "or", "is", "are", "was", "it", "its", "he", "she", "we", "you", "our", "his", "her", "as", "be", "not", "but", "ms", "mrs",
        "der", "die", "das", "den", "dem", "ein", "und", "im", "am", "von", "zu", "ist", "mit", "auf", "für", "sie", "er", "es", "wir", "ich", "de", "het", "een", "van", "op", "te",
        "el", "los", "las", "y", "con", "por", "del", "una", "lo", "gli", "di", "da", "per", "che", "non", "pdf", "www", "com", "org", "net", "http", "id", "ref",
        "dans", "avec", "pour", "mais", "elle", "nous", "vous", "tout", "plus", "date", "page", "nom", "rue", "sous", "vers", "chez", "leur", "cette", "this", "that", "with", "from", "name", "your", "have", "will", "they", "been", "eine", "oder", "nach", "voor", "niet", "zijn", "deze", "para", "como", "della", "sono", "file", "form", "text", "note", "total",
    };

    private readonly TextNeedles _lines = new();
    private readonly TextNeedles _bare = new();
    private readonly TextNeedles _inside = new();
    private readonly TextNeedles _plain = new();
    private readonly TextNeedles _numbers = new();
    private readonly RemovedNumbers _shownNumbers = new();
    private readonly HashSet<string> _plainWords = new(StringComparer.Ordinal);
    private readonly HashSet<string> _words = new(StringComparer.Ordinal);
    private readonly HashSet<string> _telling = new(StringComparer.Ordinal);
    private readonly HashSet<string> _short = new(StringComparer.Ordinal);
    private readonly HashSet<string> _whole = new(StringComparer.Ordinal);

    public bool IsEmpty { get; private set; } = true;

    /// <summary>A folded text in the forms it is searched in.</summary>
    public sealed class Value(string folded)
    {
        private readonly Lazy<string> _plain = new(() => Lettered(RedactionTextForms.WithoutAccents(folded)));

        public SpacedText Compact { get; } = SpacedText.Of(folded, c => !char.IsWhiteSpace(c));

        public SpacedText Bare { get; } = SpacedText.Of(folded, char.IsLetterOrDigit);

        public IReadOnlyList<string> Words { get; } = RemovedTextIndex.Words(folded).ToList();

        /// <summary>The text as it was given.</summary>
        public string Folded => folded;

        /// <summary>The digits, whatever is between them.</summary>
        public string Digits { get; } = string.Concat(folded.Where(char.IsAsciiDigit));

        /// <summary>The letters and digits without their accents.</summary>
        public string Plain => _plain.Value;
    }

    /// <summary>Adds a line, not its words.</summary>
    public void AddLine(string line)
    {
        var compact = SpacedText.Of(RedactionTextForms.Fold(line), c => !char.IsWhiteSpace(c)).Text;
        _lines.Add(compact, MinimumLength);
        IsEmpty &= compact.Length < MinimumLength;
    }

    /// <summary>Adds a line and its words.</summary>
    public void Add(string line)
    {
        var folded = RedactionTextForms.Fold(line);
        var compact = SpacedText.Of(folded, c => !char.IsWhiteSpace(c)).Text;
        if (compact.Length == 0)
        {
            return;
        }

        IsEmpty = false;
        if (compact.Length < MinimumLength)
        {
            _whole.Add(compact);
        }

        _lines.Add(compact, MinimumLength);
        _bare.Add(Lettered(folded), MinimumBare);
        AddNumbers(folded);
        _shownNumbers.Add(folded);
        var words = Words(folded).ToList();
        foreach (var word in words)
        {
            var lower = word.ToLowerInvariant();
            if (lower.Length >= MinimumLength)
            {
                _words.Add(lower);
                if (IsTelling(word) && !Common.Contains(lower))
                {
                    _telling.Add(lower);
                }
            }
            else if (lower.Length > 1 && !Common.Contains(lower) && (words.Count == 1 || IsTelling(word)))
            {
                _short.Add(lower);
            }

            _inside.Add(lower, IsTelling(word) && !Common.Contains(lower) ? MinimumLength : MinimumInside);
            var plain = RedactionTextForms.WithoutAccents(lower);
            if (plain.Length >= MinimumLength)
            {
                _plainWords.Add(plain);
            }

            if (!ReferenceEquals(plain, lower))
            {
                _plain.Add(plain, MinimumLength);
            }
        }
    }

    // The ends of the numbers of a line, written with spaces or signs between their digits or not.
    private void AddNumbers(string line)
    {
        var digits = new StringBuilder();
        foreach (var c in line.Append('x'))
        {
            if (char.IsAsciiDigit(c))
            {
                digits.Append(c);
            }
            else if (!char.IsWhiteSpace(c) && c is not ('.' or '-' or '/' or '(' or ')' or '+'))
            {
                if (digits.Length >= NumberEnd)
                {
                    _numbers.Add(digits.ToString(digits.Length - NumberEnd, NumberEnd), NumberEnd);
                }

                digits.Clear();
            }
        }
    }

    // A short word of a longer line is looked for when it can be a name or a number of its own.
    private static bool IsTelling(string word) =>
        word.Any(char.IsUpper) || (word.Length == 3 && word.All(char.IsDigit)) || (word.Any(char.IsDigit) && word.Any(char.IsLetter));

    public RemovedTextMatch Find(Value value)
    {
        if (IsEmpty)
        {
            return RemovedTextMatch.None;
        }

        var parts = value.Words.SelectMany(Parts).ToList();
        if (_whole.Contains(value.Compact.Text) || parts.Exists(_words.Contains) || value.Compact.Has(_lines, MinimumAcrossWords) || value.Bare.Has(_bare, MinimumAcrossWords))
        {
            return RemovedTextMatch.Certain;
        }

        return parts.Exists(_short.Contains) || parts.Exists(p => _plainWords.Contains(RedactionTextForms.WithoutAccents(p))) || _numbers.In(value.Digits) || value.Words.Any(w => _inside.In(w.ToLowerInvariant())) || (!_plain.IsEmpty && _plain.In(value.Plain))
            ? RemovedTextMatch.Similar
            : RemovedTextMatch.None;
    }

    /// <summary>Whether a text shows one of the words of four letters or more that have a capital, or letters and digits, and
    /// are not very common, one of the numbers (<see cref="RemovedNumbers"/> says which count), or a line of eight characters
    /// or more, spaces aside. Lower-case words, words of three letters or less, words inside a longer one or drawn in several pieces, numbers of one to
    /// three digits, years and numbers of four digits beside others are not looked for.</summary>
    public bool IsShownIn(Value value) =>
        value.Words.Any(w => _telling.Contains(w.ToLowerInvariant())) || value.Compact.Has(_lines, MinimumAcrossWords, MinimumAcrossWords) || _shownNumbers.AreIn(value.Folded);

    private static string Lettered(string text) => SpacedText.Of(text, char.IsLetterOrDigit).Text;

    // A word and what it is made of when names are written together: dossierMartin2026.
    private static IEnumerable<string> Parts(string word)
    {
        yield return word.ToLowerInvariant();
        var start = 0;
        for (var i = 1; i < word.Length; i++)
        {
            if ((char.IsLower(word[i - 1]) && char.IsUpper(word[i])) || char.IsDigit(word[i - 1]) != char.IsDigit(word[i]))
            {
                yield return word[start..i].ToLowerInvariant();
                start = i;
            }
        }

        if (start > 0)
        {
            yield return word[start..].ToLowerInvariant();
        }
    }

    private static IEnumerable<string> Words(string text)
    {
        var word = new StringBuilder();
        foreach (var c in text)
        {
            if (char.IsLetterOrDigit(c) || (word.Length > 0 && RedactionTextForms.IsMark(c)))
            {
                word.Append(c);
            }
            else if (word.Length > 0)
            {
                yield return word.ToString();
                word.Clear();
            }
        }

        if (word.Length > 0)
        {
            yield return word.ToString();
        }
    }
}

/// <summary>A text in lower case with only some of its characters, that still knows where words end in it.</summary>
internal sealed class SpacedText
{
    private readonly bool[] _starts;

    private SpacedText(string text, bool[] starts) => (Text, _starts) = (text, starts);

    public string Text { get; }

    public static SpacedText Of(string text, Func<char, bool> keeps)
    {
        var kept = new StringBuilder(text.Length);
        var starts = new List<bool>(text.Length + 1);
        var separated = true;
        foreach (var c in text)
        {
            if (keeps(c))
            {
                kept.Append(char.ToLowerInvariant(c));
                starts.Add(separated || !char.IsLetterOrDigit(c));
                separated = !char.IsLetterOrDigit(c);
            }
            else
            {
                separated = true;
            }
        }

        starts.Add(true);
        return new SpacedText(kept.ToString(), [.. starts]);
    }

    /// <summary>Whether a needle is in the text: in one piece, from the start of a word to the end of one, or, when it
    /// has at least <paramref name="anywhere"/> characters, wherever it starts and ends.</summary>
    public bool Has(TextNeedles needles, int anywhere, int minimum = 0) =>
        needles.In(Text, (start, length) => length >= minimum && (length >= anywhere || (_starts[start] && _starts[start + length]) || !_starts.AsSpan(start + 1, length - 1).Contains(true)));
}

/// <summary>Strings looked for all at once in a text, by their first characters.</summary>
internal sealed class TextNeedles
{
    private const int KeyLength = 4;
    private readonly Dictionary<ulong, HashSet<string>> _byStart = [];

    public bool IsEmpty => _byStart.Count == 0;

    /// <summary>Adds a string of at least <paramref name="minimum"/> characters (four or more); a shorter one is left out.</summary>
    public void Add(string needle, int minimum)
    {
        if (needle.Length >= minimum)
        {
            var key = Key(needle, 0);
            (_byStart.TryGetValue(key, out var needles) ? needles : _byStart[key] = new HashSet<string>(StringComparer.Ordinal)).Add(needle);
        }
    }

    public bool In(string text, Func<int, int, bool>? accepts = null)
    {
        for (var i = 0; _byStart.Count > 0 && i + KeyLength <= text.Length; i++)
        {
            if (_byStart.TryGetValue(Key(text, i), out var needles)
                && needles.Any(n => string.CompareOrdinal(text, i, n, 0, n.Length) == 0 && (accepts is null || accepts(i, n.Length))))
            {
                return true;
            }
        }

        return false;
    }

    private static ulong Key(string text, int start) =>
        ((ulong)text[start] << 48) | ((ulong)text[start + 1] << 32) | ((ulong)text[start + 2] << 16) | text[start + 3];
}
