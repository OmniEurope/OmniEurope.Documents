// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;
using System.Text;

namespace LyraEuropa.Documents.Pdf.Text;

/// <summary>
/// The two parts of a Type 1 font program: the clear text, and the private part that follows <c>eexec</c>, decrypted. A program may be
/// cut in segments (PFB: 0x80, a kind, a length), several of them encrypted: those are one text, encrypted in one go.
/// </summary>
internal sealed class Type1Program
{
    private const int HeaderLength = 6;
    private const ushort EexecKey = 55665;
    private const int RandomBytes = 4;
    private const byte Marker = 0x80;
    private const byte ClearText = 1;
    private const byte Encrypted = 2;
    private const byte End = 3;

    private Type1Program(Parts parts)
    {
        (Clear, var source, IsAllRead) = parts;
        var isHex = source.Length >= RandomBytes && Array.TrueForAll(source[..RandomBytes], IsHexDigit);
        Private = Decrypt(isHex ? FromHex(source) : source, EexecKey, RandomBytes);

        // Two digits for each byte in the hexadecimal form.
        var closing = Type1Ending.ClosingStart(source);
        Closing = Math.Max(0, (isHex ? source.AsSpan(0, closing).ToArray().Count(IsHexDigit) / 2 : closing) - RandomBytes);
    }

    private sealed record Parts(byte[] Clear, byte[] Source, bool IsAllRead);

    /// <summary>A segment of a program: its kind, and where its bytes start and stop, its header left out.</summary>
    public readonly record struct Segment(byte Kind, int Start, int Stop);

    public byte[] Clear { get; }

    /// <summary>The decrypted part, without its leading random bytes; what follows it in the program is decrypted too, into noise.</summary>
    public byte[] Private { get; }

    /// <summary>Where the noise starts in <see cref="Private"/>: what only closes the program (<see cref="Type1Ending.ClosingStart"/>).</summary>
    public int Closing { get; }

    /// <summary>Whether every segment is in one of the two parts, or only closes the program.</summary>
    public bool IsAllRead { get; }

    /// <param name="program">The bytes of the program.</param>
    /// <param name="length1">The length the document gives for the clear text, trusted only when the text does stop there; 0 for none.</param>
    public static Type1Program Read(byte[] program, int length1) => new(Split(program, length1));

    /// <summary>The clear text alone.</summary>
    public static byte[] ReadClear(byte[] program, int length1) => Split(program, length1).Clear;

    /// <summary>The segments before the first encrypted one; the whole program when it is not cut.</summary>
    /// <param name="program">The bytes of the program.</param>
    /// <param name="hasPrivate">Whether they also hold the private part, after "eexec".</param>
    public static List<Segment> ClearSegments(byte[] program, out bool hasPrivate)
    {
        var segments = Segments(program);
        var first = segments.FindIndex(s => s.Kind == Encrypted);
        hasPrivate = first < 0;
        return segments.Count == 0 ? [new Segment(ClearText, 0, program.Length)] : hasPrivate ? segments : segments[..first];
    }

    /// <summary>The segments a program is cut in, up to the first bytes that are not one; none for a program that is not cut. A segment
    /// longer than what is left stops with the program.</summary>
    private static List<Segment> Segments(byte[] program)
    {
        var segments = new List<Segment>();
        for (var at = 0; at + HeaderLength <= program.Length && program[at] == Marker && program[at + 1] is ClearText or Encrypted; at = segments[^1].Stop)
        {
            var start = at + HeaderLength;
            segments.Add(new Segment(program[at + 1], start, (int)Math.Min(program.Length, start + (long)BinaryPrimitives.ReadUInt32LittleEndian(program.AsSpan(at + 2)))));
        }

        return segments;
    }

    /// <summary>The bytes of segments, one after the other, without their headers.</summary>
    public static byte[] Join(byte[] program, IEnumerable<Segment> segments)
    {
        var joined = new MemoryStream();
        foreach (var segment in segments)
        {
            joined.Write(program, segment.Start, segment.Stop - segment.Start);
        }

        return joined.ToArray();
    }

    /// <summary>Type 1 decryption (eexec and charstring encryption), dropping the first <paramref name="skip"/> bytes.</summary>
    public static byte[] Decrypt(ReadOnlySpan<byte> cipher, ushort key, int skip)
    {
        var r = key;
        var plain = new byte[cipher.Length];
        for (var i = 0; i < cipher.Length; i++)
        {
            plain[i] = (byte)(cipher[i] ^ (r >> 8));
            r = (ushort)(((cipher[i] + r) * 52845) + 22719);
        }

        return skip >= plain.Length ? [] : plain[skip..];
    }

    /// <summary>Where the text that starts at a position of <see cref="Private"/> stops.</summary>
    public int EndOfText(int position)
    {
        while (position < Private.Length && IsText(Private[position]))
        {
            position++;
        }

        return position;
    }

    public static bool IsText(byte value) => value is (>= 0x20 and < 0x7F) or (byte)'\t' or (byte)'\n' or (byte)'\f' or (byte)'\r';

    private static Parts Split(byte[] program, int length1)
    {
        var segments = Segments(program);
        var first = segments.FindIndex(s => s.Kind == Encrypted);
        var isAllRead = segments.Count == 0 || IsEnd(program.AsSpan(segments[^1].Stop));
        if (first >= 0)
        {
            var later = segments[first..];
            return new Parts(Join(program, segments[..first]), Join(program, later.Where(s => s.Kind == Encrypted)),
                isAllRead && IsClosing(Join(program, later.Where(s => s.Kind == ClearText))));
        }

        var text = segments.Count == 0 ? program : Join(program, segments);
        var start = PrivateStart(text, segments.Count == 0 ? length1 : 0);
        return new Parts(text[..start], text[start..], isAllRead);
    }

    // The clear text stops with "eexec" and the white space after it.
    private static int PrivateStart(byte[] text, int length1)
    {
        var isLength = length1 > 0 && length1 < text.Length;
        if (isLength && char.IsWhiteSpace((char)text[length1 - 1]) && text.AsSpan(0, length1).TrimEnd(" \t\r\n"u8).EndsWith("eexec"u8))
        {
            // The length may stop between the two characters that end the line.
            return length1 + (text[length1 - 1] == '\r' && text[length1] == '\n' ? 1 : 0);
        }

        var at = text.AsSpan().IndexOf("eexec"u8);
        if (at < 0)
        {
            return isLength ? length1 : text.Length;
        }

        var after = text.AsSpan(at + "eexec".Length);
        return text.Length - after.TrimStart(" \t\r\n"u8).Length;
    }

    // The mark that ends the segments may be missing.
    private static bool IsEnd(ReadOnlySpan<byte> rest) => IsClosing(rest is [Marker, End, ..] ? rest[2..] : rest);

    private static bool IsClosing(ReadOnlySpan<byte> rest) => Type1Ending.ClosingStart(rest) == 0;

    private static bool IsHexDigit(byte value) => char.IsAsciiHexDigit((char)value);

    private static byte[] FromHex(byte[] data)
    {
        var digits = Encoding.ASCII.GetString(Array.FindAll(data, IsHexDigit));
        return Convert.FromHexString(digits.AsSpan(0, digits.Length & ~1));
    }
}
