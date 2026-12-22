// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;
using System.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>Takes out of programs, fonts and colour profiles the texts that say who made them or anything else, without
/// moving what a viewer reads in them: a text becomes spaces or zeros of the same length, a table that draws nothing goes.</summary>
internal static class DisplayedPrograms
{
    // The parts of a colour profile that compute colours.
    private static readonly HashSet<string> ProfileParts = new(StringComparer.Ordinal)
    {
        "wtpt", "bkpt", "rXYZ", "gXYZ", "bXYZ", "rTRC", "gTRC", "bTRC", "kTRC", "A2B0", "A2B1", "A2B2", "B2A0", "B2A1", "B2A2", "chad", "gamt", "D2B0", "D2B1", "D2B2", "D2B3", "B2D0", "B2D1", "B2D2", "B2D3",
    };

    private static readonly HashSet<string> ProfileTexts = new(StringComparer.Ordinal) { "cprt", "desc", "dmnd", "dmdd", "vued", "view", "lumi", "meas", "tech", "targ", "calt", "chrm", "clro", "clrt", "pseq", "psid", "resp" };

    // The tables of a TrueType or OpenType font a viewer draws with.
    private static readonly HashSet<string> FontTables = new(StringComparer.Ordinal)
    {
        "glyf", "loca", "head", "hhea", "hmtx", "maxp", "cvt ", "fpgm", "prep", "cmap", "post", "OS/2", "CFF ", "vhea", "vmtx", "VORG", "gasp",
    };

    /// <summary>A PostScript program without its comments; the strings that do not name a character collection are empty.</summary>
    public static byte[] WithoutComments(byte[] program)
    {
        using var output = new MemoryStream(program.Length);
        for (var at = 0; at < program.Length;)
        {
            var start = at;
            switch (program[at])
            {
                case (byte)'%':
                    at = EndOfComment(program, at);
                    output.WriteByte((byte)'\n');
                    break;
                case (byte)'(':
                    at = EndOfString(program, at);
                    var text = Encoding.Latin1.GetString(program, start + 1, Math.Max(0, at - start - 2));
                    output.Write(Encoding.Latin1.GetBytes(DisplayedNames.Collections.Contains(text) ? $"({text})" : "()"));
                    break;
                default:
                    output.WriteByte(program[at++]);
                    break;
            }
        }

        return output.ToArray();
    }

    /// <summary>The calculation of a function: from its first brace to the one that closes it, without comments.</summary>
    public static byte[] Calculation(byte[] program)
    {
        var clean = WithoutComments(program);
        var (start, depth) = (Array.IndexOf(clean, (byte)'{'), 0);
        for (var at = Math.Max(start, 0); start >= 0 && at < clean.Length; at++)
        {
            depth += clean[at] switch { (byte)'{' => 1, (byte)'}' => -1, _ => 0 };
            if (depth == 0)
            {
                return clean[start..(at + 1)];
            }
        }

        return clean;
    }

    private static int EndOfComment(byte[] program, int at)
    {
        var length = program.AsSpan(at).IndexOfAny((byte)'\r', (byte)'\n');
        return length < 0 ? program.Length : at + length;
    }

    private static int EndOfString(byte[] program, int at)
    {
        for (var depth = 0; at < program.Length; at++)
        {
            depth += program[at] switch { (byte)'(' => 1, (byte)')' => -1, _ => 0 };
            if (depth == 0)
            {
                return at + 1;
            }

            at += program[at] == '\\' ? 1 : 0;
        }

        return program.Length;
    }

    /// <summary>A colour profile with zeros for all that is not a part that computes colours; null when it is no profile.</summary>
    public static byte[]? WithoutTexts(byte[] profile)
    {
        if (profile.Length < 132 || Encoding.ASCII.GetString(profile, 36, 4) != "acsp" || BinaryPrimitives.ReadUInt32BigEndian(profile.AsSpan(128)) is var count && count > (profile.Length - 132) / 12)
        {
            return null;
        }

        var size = Math.Clamp((int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(profile), int.MaxValue), 132 + (12 * (int)count), profile.Length);
        var clean = new byte[size];
        profile.AsSpan(0, 84).CopyTo(clean);
        clean.AsSpan(4, 4).Clear();
        clean.AsSpan(48, 8).Clear();
        clean.AsSpan(80, 4).Clear();
        profile.AsSpan(128, 4 + (12 * (int)count)).CopyTo(clean.AsSpan(128));
        for (var i = 0; i < count; i++)
        {
            var entry = profile.AsSpan(132 + (12 * i), 12);
            var (offset, length) = (BinaryPrimitives.ReadUInt32BigEndian(entry[4..]), BinaryPrimitives.ReadUInt32BigEndian(entry[8..]));
            if ((long)offset + length > size)
            {
                return null;
            }

            // A part that is a text keeps its kind, and says nothing; the name of a private one goes too.
            var tag = Encoding.Latin1.GetString(entry[..4]);
            profile.AsSpan((int)offset, (int)(ProfileParts.Contains(tag) ? length : Math.Min(length, 4))).CopyTo(clean.AsSpan((int)offset));
            if (!ProfileParts.Contains(tag) && !ProfileTexts.Contains(tag))
            {
                "cprt"u8.CopyTo(clean.AsSpan(132 + (12 * i)));
            }
        }

        return clean;
    }

    /// <summary>A TrueType or OpenType font with the tables that draw; null when it is none.</summary>
    public static byte[]? Font(byte[] font)
    {
        if (font.Length < 12)
        {
            return null;
        }

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        for (var i = 0; i < count; i++)
        {
            var record = 12 + (16 * i);
            if (record + 16 > font.Length)
            {
                return null;
            }

            var tag = Encoding.Latin1.GetString(font, record, 4);
            var (offset, length) = (BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 8)), BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(record + 12)));
            if (offset <= font.Length && FontTables.Contains(tag))
            {
                var data = font[(int)offset..(int)Math.Min(font.Length, (long)offset + length)];
                tables[tag] = tag == "CFF " ? Compact(data) ?? data : data;
            }
        }

        if (tables.Count == 0 || (tables.TryGetValue("head", out var head) && head.Length < 12))
        {
            return null;
        }

        var written = Fonts.FontFileWriter.Write(tables);
        font.AsSpan(0, 4).CopyTo(written);
        return written;
    }

    /// <summary>A compact (CFF) font whose name and notices are blank; null when it cannot be read.</summary>
    public static byte[]? Compact(byte[] font)
    {
        try
        {
            var clean = (byte[])font.Clone();
            var at = (int)font[2];
            var names = Index(font, ref at);
            var tops = Index(font, ref at);
            var strings = Index(font, ref at);
            foreach (var (start, end) in names)
            {
                clean.AsSpan(start, end - start).Fill((byte)'X');
            }

            foreach (var sid in tops.SelectMany(top => Notices(font, top.Start, top.End)).Where(sid => sid >= 391 && sid - 391 < strings.Count))
            {
                var (start, end) = strings[sid - 391];
                clean.AsSpan(start, end - start).Fill((byte)' ');
            }

            return clean;
        }
        catch (Exception exception) when (exception is IndexOutOfRangeException or ArgumentException)
        {
            return null;
        }
    }

    private static List<(int Start, int End)> Index(byte[] font, ref int at)
    {
        var count = (font[at] << 8) | font[at + 1];
        at += 2;
        if (count == 0)
        {
            return [];
        }

        var size = font[at++];
        var offsets = at;
        int Offset(int index)
        {
            var value = 0;
            for (var k = 0; k < size; k++)
            {
                value = (value << 8) | font[offsets + (index * size) + k];
            }

            return value;
        }

        var data = offsets + ((count + 1) * size) - 1;
        var entries = Enumerable.Range(0, count).Select(i => (data + Offset(i), data + Offset(i + 1))).ToList();
        at = data + Offset(count);
        return entries;
    }

    // The strings of the version, the notices, the names, the program and the base font name of a font.
    private static List<int> Notices(byte[] font, int at, int end)
    {
        var (found, last) = (new List<int>(), 0);
        while (at < end)
        {
            var b = font[at++];
            switch (b)
            {
                case 12:
                    if (font[at++] is 0 or 21 or 22 or 38)
                    {
                        found.Add(last);
                    }

                    break;
                case <= 21:
                    if (b <= 4)
                    {
                        found.Add(last);
                    }

                    break;
                case 28:
                    last = (short)((font[at] << 8) | font[at + 1]);
                    at += 2;
                    break;
                case 29:
                    last = BinaryPrimitives.ReadInt32BigEndian(font.AsSpan(at));
                    at += 4;
                    break;
                case 30:
                    while ((font[at] & 15) != 15 && font[at] >> 4 != 15)
                    {
                        at++;
                    }

                    at++;
                    break;
                case <= 246:
                    last = b - 139;
                    break;
                case <= 250:
                    last = ((b - 247) * 256) + font[at++] + 108;
                    break;
                default:
                    last = (-(b - 251) * 256) - font[at++] - 108;
                    break;
            }
        }

        return found;
    }

    /// <summary>A Type 1 font whose readable part has no comments and no texts: its notices are blank.</summary>
    public static byte[] Type1(byte[] font)
    {
        var clean = (byte[])font.Clone();
        var limit = font.AsSpan().IndexOf("eexec"u8);
        limit = limit < 0 ? font.Length : limit;
        for (var at = EndOfComment(font, 0); at < limit;)
        {
            var start = at;
            at = font[at] switch { (byte)'%' => EndOfComment(font, at), (byte)'(' => EndOfString(font, at), _ => at + 1 };
            if (at - start > 1 && at <= limit)
            {
                clean.AsSpan(start, at - start).Fill((byte)' ');
                if (font[start] == '(')
                {
                    (clean[start], clean[at - 1]) = ((byte)'(', (byte)')');
                }
            }
        }

        return clean;
    }
}
