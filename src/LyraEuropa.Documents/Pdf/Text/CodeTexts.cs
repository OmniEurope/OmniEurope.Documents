// SPDX-License-Identifier: EUPL-1.2
using System.Collections.Concurrent;
using System.Text;

namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>
/// The texts a CMap gives to codes. A range of codes stays a range, whatever the number of its codes: a line of thirty bytes gives a
/// text to 65,536 of them. The last text given to a code replaces those before it. Once <see cref="Settle"/> has been called, nothing
/// changes what it says, so that several threads can read it at once.
/// </summary>
internal sealed class CodeTexts
{
    private const int FirstRoom = 1024;

    // In the order of the file until settled; then in the order of the codes, none in two ranges.
    private List<CodeRange> _ranges = [];
    private int _room = FirstRoom;

    // The texts made for the codes of ranges asked for, each once: the text of a code can be long, and shown thousands of times.
    private readonly ConcurrentDictionary<uint, string> _made = new();

    /// <summary>Gives the codes from <paramref name="first"/>, written with <paramref name="length"/> bytes, a text each: the
    /// UTF-16 <paramref name="target"/> for the first, and one more for each of the next ones.</summary>
    public void Add(uint first, uint count, byte[] target, int length)
    {
        _ranges.Add(count == 1 ? new CodeRange(first, first, length, [], 0, Utf16(target)) : new CodeRange(first, first + (count - 1), length, target, 0, null));
        if (_ranges.Count >= _room)
        {
            // What is replaced is not kept: a file may give the same code millions of texts.
            Settle();
        }
    }

    /// <summary>Adds the texts of <paramref name="other"/> for the codes that have none here.</summary>
    public void Complete(CodeTexts other)
    {
        _ranges.InsertRange(0, other._ranges);
        Settle();
    }

    /// <summary>Puts the ranges in the order of the codes, each code in the last range that gave it a text.</summary>
    public void Settle()
    {
        var starts = Enumerable.Range(0, _ranges.Count).OrderBy(i => _ranges[i].First).ToArray();
        var settled = new List<CodeRange>(_ranges.Count);
        var open = new PriorityQueue<int, int>();
        var (next, last, code) = (0, -1, 0L);
        while (true)
        {
            while (next < starts.Length && _ranges[starts[next]].First <= code)
            {
                open.Enqueue(starts[next], -starts[next]);
                next++;
            }

            while (open.TryPeek(out var ended, out _) && _ranges[ended].Last < code)
            {
                open.Dequeue();
            }

            var following = next < starts.Length ? _ranges[starts[next]].First : (long)uint.MaxValue + 1;
            if (!open.TryPeek(out var top, out _))
            {
                if (next == starts.Length)
                {
                    break;
                }

                code = following;
                continue;
            }

            var end = Math.Min(_ranges[top].Last, following - 1);
            if (last == top && settled[^1].Last == code - 1)
            {
                settled[^1] = settled[^1] with { Last = (uint)end };
            }
            else
            {
                settled.Add(_ranges[top].From((uint)code) with { Last = (uint)end });
            }

            (last, code) = (top, end + 1);
        }

        _ranges = settled;
        _made.Clear();
        _room = Math.Max(FirstRoom, 2 * settled.Count);
    }

    /// <summary>The text of a code, null when it has none.</summary>
    public string? Of(uint code) => Find(code) is not { } range ? null : range.Text ?? _made.GetOrAdd(code, static (c, r) => r.TextOf(c), range);

    /// <summary>How many bytes a code is written with where it is given its text, 0 when it has none.</summary>
    public int LengthOf(uint code) => Find(code)?.Length ?? 0;

    /// <summary>The text of every code that has one.</summary>
    public IEnumerable<string> All => _ranges.SelectMany(r => r.Texts());

    /// <summary>The texts of more than one character. A small file can give one to billions of codes.</summary>
    public IEnumerable<string> Words => _ranges.Where(r => r.Characters > 1).SelectMany(r => r.Texts());

    /// <summary>How many codes stand for a space, without going through them.</summary>
    public long Spaces => _ranges.Sum(r => r.Spaces());

    private CodeRange? Find(uint code)
    {
        var (low, high) = (0, _ranges.Count - 1);
        while (low <= high)
        {
            var middle = (low + high) / 2;
            var range = _ranges[middle];
            if (code < range.First)
            {
                high = middle - 1;
            }
            else if (code > range.Last)
            {
                low = middle + 1;
            }
            else
            {
                return range;
            }
        }

        return null;
    }

    private static string Utf16(byte[] bytes) =>
        bytes.Length == 1 ? ((char)bytes[0]).ToString() : Encoding.BigEndianUnicode.GetString(bytes, 0, bytes.Length & ~1);

    /// <summary>Codes that follow each other: the text of a single one, or the target the texts of several are counted from, with how
    /// far from it the first of them is.</summary>
    private readonly record struct CodeRange(uint First, uint Last, int Length, byte[] Target, uint Offset, string? Text)
    {
        public int Characters => Text?.Length ?? Math.Max(1, Target.Length / 2);

        public CodeRange From(uint code) => this with { First = code, Offset = Offset + (code - First) };

        public string TextOf(uint code) => Text ?? Utf16(Increment(Target, Offset + (code - First)));

        public IEnumerable<string> Texts()
        {
            for (long code = First; code <= Last; code++)
            {
                yield return TextOf((uint)code);
            }
        }

        public long Spaces()
        {
            if (Text is not null)
            {
                return Text == " " ? 1 : 0;
            }

            if (Target.Length > 3)
            {
                return 0;
            }

            // The target is a number that starts again from 0 after its last value; the third byte is no part of the text.
            var (target, values) = (Target.Aggregate(0L, (value, b) => (value << 8) | b), 1L << (8 * Target.Length));
            var (space, width) = Target.Length == 3 ? (0x2000, 0x100) : (0x20, 1);
            long Before(long end) => (end / values * width) + Math.Clamp((end % values) - space, 0, width);
            var from = target + Offset;
            return Before(from + (Last - First) + 1) - Before(from);
        }

        // The bytes plus the offset, carried big-endian.
        private static byte[] Increment(byte[] start, uint add)
        {
            var value = (byte[])start.Clone();
            for (var k = value.Length - 1; k >= 0 && add > 0; k--)
            {
                var sum = value[k] + (add & 0xFF);
                value[k] = (byte)sum;
                add = (add >> 8) + (sum >> 8);
            }

            return value;
        }
    }
}
