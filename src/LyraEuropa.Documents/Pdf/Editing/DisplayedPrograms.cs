// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using LyraEuropa.Documents.Pdf.Text;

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

    /// <summary>The comments and the strings of a PostScript program, each on its line.</summary>
    public static string CommentsAndStrings(byte[] program)
    {
        var texts = new StringBuilder();
        for (var at = 0; at < program.Length;)
        {
            var start = at;
            at = program[at] switch { (byte)'%' => EndOfComment(program, at), (byte)'(' => EndOfString(program, at), _ => at + 1 };
            if (at - start > 1)
            {
                texts.Append(Encoding.Latin1.GetString(program, start, at - start)).Append('\n');
            }
        }

        return texts.ToString();
    }

    // The words of a calculation.
    private static readonly HashSet<string> Operators = new(StringComparer.Ordinal)
    {
        "abs", "add", "and", "atan", "bitshift", "ceiling", "copy", "cos", "cvi", "cvr", "div", "dup", "eq", "exch", "exp", "false", "floor", "ge", "gt", "idiv", "if", "ifelse", "index", "le", "ln", "log", "lt", "mod", "mul",
        "ne", "neg", "not", "or", "pop", "roll", "round", "sin", "sqrt", "sub", "true", "truncate", "xor",
    };

    /// <summary>The calculation of a function: from its first brace to the one that closes it, without comments; null when it
    /// has a word that computes nothing.</summary>
    public static byte[]? Calculation(byte[] program)
    {
        var clean = Braced(WithoutComments(program));
        var words = Encoding.Latin1.GetString(clean).Split(['{', '}', ' ', '\t', '\r', '\n', '\f', '\0'], StringSplitOptions.RemoveEmptyEntries);
        return Array.TrueForAll(words, w => Operators.Contains(w) || double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) ? clean : null;
    }

    private static byte[] Braced(byte[] clean)
    {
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

    /// <summary>A TrueType or OpenType font with the tables that draw; null when it is none. With the numbers of the
    /// glyphs <paramref name="used"/>, the others are empty and nothing names them: the font is used by those numbers.</summary>
    public static byte[]? Font(byte[] font, HashSet<int>? used, Func<byte[], byte[]?> compact)
    {
        if (font.Length < 12)
        {
            return null;
        }

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4));
        for (var i = 0; i < count; i++)
        {
            if (12 + (16 * (i + 1)) > font.Length)
            {
                return null;
            }

            var (tag, data) = Table(font, i);
            if (data is not null && FontTables.Contains(tag))
            {
                tables[tag] = tag == "CFF " ? compact(data) ?? data : data;
            }
        }

        if (tables.Count == 0 || (tables.TryGetValue("head", out var head) && head.Length < 12))
        {
            return null;
        }

        if (used is not null && tables.ContainsKey("glyf"))
        {
            DisplayedGlyphs.Empty(tables, used);
            tables.Remove("cmap");
            tables.Remove("post");
        }

        var written = Fonts.FontFileWriter.Write(tables);
        font.AsSpan(0, 4).CopyTo(written);
        return written;
    }

    /// <summary>A table of a TrueType or OpenType font by its name; null when it has none.</summary>
    /// <exception cref="ArgumentException">The list of the tables is cut.</exception>
    public static byte[]? Table(byte[] font, string name) =>
        Enumerable.Range(0, BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4, 2))).Select(i => Table(font, i)).FirstOrDefault(t => t.Tag == name).Data;

    private static (string Tag, byte[]? Data) Table(byte[] font, int index)
    {
        var record = font.AsSpan(12 + (16 * index), 16);
        var (offset, length) = (BinaryPrimitives.ReadUInt32BigEndian(record[8..]), BinaryPrimitives.ReadUInt32BigEndian(record[12..]));
        return (Encoding.Latin1.GetString(record[..4]), offset > font.Length ? null : font[(int)offset..(int)Math.Min(font.Length, (long)offset + length)]);
    }

    /// <summary>A compact (CFF) font whose name is blank, with nothing between its parts nor after the last one; null when it cannot be
    /// read. Its other texts are those of <see cref="DrawnGlyphs"/> to clear.</summary>
    public static byte[]? Compact(byte[] font)
    {
        try
        {
            var layout = new CompactLayout(font);
            var clean = layout.Cleaned((byte[])font.Clone());
            foreach (var (start, end) in layout.Names)
            {
                clean.AsSpan(start, end - start).Fill((byte)'X');
            }

            return clean;
        }
        catch (Exception exception) when (exception is IndexOutOfRangeException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>A Type 1 font whose readable part has no comments and no texts: its notices are blank, its name says nothing,
    /// and nothing follows the end of the program.</summary>
    public static byte[] Type1(byte[] font)
    {
        // A comment, a text or a name may go on in the next segment.
        var segments = Type1Program.ClearSegments(font, out var hasPrivate);
        var text = Type1Program.Join(font, segments);
        var limit = hasPrivate ? text.AsSpan().IndexOf("eexec"u8) : text.Length;
        limit = limit < 0 ? text.Length : limit;
        BlankTexts(text, limit);

        var (clean, written, end) = ((byte[])font.Clone(), 0, 0);
        foreach (var (_, start, stop) in segments)
        {
            text.AsSpan(written, stop - start).CopyTo(clean.AsSpan(start));
            end = written < limit ? start + Math.Min(limit - written, stop - start) : end;
            written += stop - start;
        }

        var mark = font.AsSpan().LastIndexOf("cleartomark"u8);
        if (mark > end)
        {
            clean.AsSpan(mark + "cleartomark".Length).Fill((byte)'\n');
        }

        return clean;
    }

    // Before the limit: the first line, the comments, the texts and the name of the font.
    private static void BlankTexts(byte[] text, int limit)
    {
        var heading = EndOfComment(text, 0);
        for (var at = heading; at < limit;)
        {
            var start = at;
            at = text[at] switch { (byte)'%' => EndOfComment(text, at), (byte)'(' => EndOfString(text, at), _ => at + 1 };
            if (at - start > 1 && at <= limit)
            {
                var isString = text[start] == '(';
                text.AsSpan(start, at - start).Fill((byte)' ');
                if (isString)
                {
                    (text[start], text[at - 1]) = ((byte)'(', (byte)')');
                }
            }
        }

        BlankHeading(text.AsSpan(0, Math.Min(heading, limit)));
        BlankName(text, limit);
    }

    // "%!PS-AdobeFont-1.0: Foo 001.002": what comes after the kind of the file.
    private static void BlankHeading(Span<byte> line)
    {
        var kind = line.IndexOfAny(": "u8);
        foreach (ref var c in line[(kind < 0 ? line.Length : kind + 1)..])
        {
            c = c == ' ' ? c : (byte)'X';
        }
    }

    // "/FontName /Foo def": the document gives the name viewers use.
    private static void BlankName(byte[] font, int limit)
    {
        var at = font.AsSpan(0, limit).IndexOf("/FontName"u8);
        var name = at < 0 ? -1 : font.AsSpan(at + 9, limit - at - 9).IndexOfAnyExcept(" \t\r\n"u8);
        if (name >= 0 && font[at + 9 + name] == '/')
        {
            var rest = font.AsSpan((at + 10 + name)..limit);
            var length = rest.IndexOfAny(" \t\r\n/()<>[]{}%"u8);
            rest[..(length < 0 ? rest.Length : length)].Fill((byte)'X');
        }
    }
}
