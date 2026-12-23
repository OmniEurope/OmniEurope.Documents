// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;
using System.Text;
using LyraEuropa.Documents.Imaging.Jbig2;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>Takes out of pictures in a format of their own what is no pixel: comments, camera data, thumbnails, and what
/// follows the picture; what is taken out goes to <c>dropped</c>. The pixels are not decoded, nor changed. Null when the
/// format cannot be followed.</summary>
internal static class DisplayedPictures
{
    /// <summary>The picture without its descriptions, for the filter it is stored with.</summary>
    public static byte[]? Of(string filter, byte[] data, Stream dropped) => filter switch
    {
        "DCTDecode" or "DCT" => Jpeg(data, dropped),
        "JPXDecode" => Jpeg2000(data, dropped),
        "JBIG2Decode" => WithoutExtensions(data, dropped),
        _ => null,
    };

    /// <summary>Whether data under this filter is a picture in a format of its own, or a fax.</summary>
    public static bool IsPicture(string filter) => filter is "DCTDecode" or "DCT" or "JPXDecode" or "JBIG2Decode" or "CCITTFaxDecode" or "CCF";

    /// <summary>A JPEG picture with the segments decoding needs.</summary>
    public static byte[]? Jpeg(byte[] data, Stream dropped)
    {
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8)
        {
            return null;
        }

        using var output = new MemoryStream(data.Length);
        output.Write(data, 0, 2);
        var at = 2;
        while (at + 1 < data.Length)
        {
            if (data[at] != 0xFF)
            {
                return null;
            }

            if (data[at + 1] == 0xFF)
            {
                at++;
                continue;
            }

            var marker = data[at + 1];
            if (marker == 0xD9)
            {
                Drop(data.AsSpan(at + 2), dropped);
                output.Write(data, at, 2);
                return output.ToArray();
            }

            var end = at + 4 <= data.Length ? at + 2 + BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at + 2)) : int.MaxValue;
            if (end > data.Length || end < at + 4)
            {
                return null;
            }

            Segment(data.AsSpan(at..end), marker, output, dropped);
            at = end;
            if (marker == 0xDA)
            {
                at = EndOfScan(data, end);
                output.Write(data, end, at - end);
            }
        }

        // A picture cut before its end is still drawn.
        return at >= data.Length ? output.ToArray() : null;
    }

    // What follows a picture; zeros and line ends say nothing.
    private static void Drop(ReadOnlySpan<byte> rest, Stream dropped)
    {
        if (rest.IndexOfAnyExcept((byte)0, (byte)'\r', (byte)'\n') >= 0)
        {
            dropped.Write(rest);
        }
    }

    // Writes a segment, or the part of it that decoding needs.
    private static void Segment(ReadOnlySpan<byte> segment, byte marker, MemoryStream output, Stream dropped)
    {
        if (marker is (>= 0xC0 and <= 0xCF) or (>= 0xDA and <= 0xDD))
        {
            var length = Math.Min(Needed(segment, marker), segment.Length);
            output.Write([0xFF, marker, (byte)((length - 2) >> 8), (byte)(length - 2)]);
            output.Write(segment[4..length]);
            Drop(segment[length..], dropped);
            return;
        }

        var rest = segment[4..];
        var isJfif = marker == 0xE0 && rest.StartsWith("JFIF\0"u8);
        if (segment.Length >= 16 && (isJfif || (marker == 0xEE && rest.StartsWith("Adobe"u8))))
        {
            Shorten(segment, isJfif ? 2 : 0, output, dropped);
        }
        else if (marker != 0xE2 || !rest.StartsWith("ICC_PROFILE\0"u8))
        {
            // The colour profile of the image is the one the document gives: that of the picture is no loss to name.
            dropped.Write(rest);
        }
    }

    // The length a segment has by what it holds, its marker included: tables, the sizes of the picture, a number.
    private static int Needed(ReadOnlySpan<byte> segment, byte marker) => marker switch
    {
        0xC4 or 0xDB => Tables(segment, marker == 0xC4),
        0xDC or 0xDD => 6,
        0xDA when segment.Length > 4 => 8 + (2 * segment[4]),
        0xC8 or 0xCC or 0xDA => segment.Length,
        _ => segment.Length > 9 ? 10 + (3 * segment[9]) : segment.Length,
    };

    // The tables that follow one another in a segment: codes (sixteen counts, then as many values), or 64 numbers of one or two bytes.
    private static int Tables(ReadOnlySpan<byte> segment, bool hasCodes)
    {
        var at = 4;
        while (at < segment.Length && segment[at] >> 4 <= 1 && (segment[at] & 15) <= 3 && (!hasCodes || at + 17 <= segment.Length))
        {
            var size = 64 * (1 + (segment[at] >> 4));
            if (hasCodes)
            {
                size = 16;
                foreach (var count in segment.Slice(at + 1, 16))
                {
                    size += count;
                }
            }

            at += 1 + size;
        }

        // Nothing that looks like a table: the segment stays as it is.
        return at == 4 ? segment.Length : at;
    }

    // The twelve bytes that say how to read the colours, then the size of a thumbnail that is not there any more.
    private static void Shorten(ReadOnlySpan<byte> segment, int thumbnail, MemoryStream output, Stream dropped)
    {
        output.Write([0xFF, segment[1], 0, (byte)(14 + thumbnail)]);
        output.Write(segment[4..16]);
        output.Write(new byte[thumbnail]);
        dropped.Write(segment[Math.Min(16 + thumbnail, segment.Length)..]);
    }

    // Compressed data runs to the next marker that is neither a stuffed byte nor a restart.
    private static int EndOfScan(byte[] data, int at)
    {
        for (; at + 1 < data.Length; at++)
        {
            if (data[at] == 0xFF && data[at + 1] is not (0 or 0xFF or (>= 0xD0 and <= 0xD7)))
            {
                return at;
            }
        }

        return data.Length;
    }

    /// <summary>JBIG2 data without its comments.</summary>
    public static byte[]? WithoutExtensions(byte[] data, Stream dropped)
    {
        List<Jbig2Segment> segments;
        try
        {
            segments = Jbig2Segments.Read(data);
        }
        catch (Exception exception) when (exception is InvalidDataException or IndexOutOfRangeException)
        {
            return null;
        }

        using var output = new MemoryStream(data.Length);
        var start = 0;
        foreach (var segment in segments)
        {
            var isComment = segment.Type is > Jbig2Segments.Tables or 52;
            (isComment ? dropped : output).Write(data, start, segment.DataEnd - start);
            start = segment.DataEnd;
        }

        Drop(data.AsSpan(start), dropped);
        return output.ToArray();
    }

    /// <summary>A JPEG 2000 picture: the boxes that say how to read the pixels, and the pixels without comments.</summary>
    public static byte[]? Jpeg2000(byte[] data, Stream dropped)
    {
        if (data.Length > 2 && data[0] == 0xFF && data[1] == 0x4F)
        {
            return Codestream(data, dropped);
        }

        using var output = new MemoryStream(data.Length);
        return Boxes(data, output, dropped, "jP  ", "ftyp", "jp2h", "jp2c") ? output.ToArray() : null;
    }

    private static bool Boxes(ReadOnlySpan<byte> data, MemoryStream output, Stream dropped, params ReadOnlySpan<string> kept)
    {
        Span<byte> head = stackalloc byte[8];
        while (data.Length >= 8)
        {
            long length = BinaryPrimitives.ReadUInt32BigEndian(data);
            var type = Encoding.Latin1.GetString(data[4..8]);
            var header = length == 1 ? 16 : 8;
            length = length == 0 ? data.Length : length == 1 && data.Length >= 16 ? BinaryPrimitives.ReadInt64BigEndian(data[8..]) : length;
            if (length < header || length > data.Length)
            {
                return false;
            }

            var content = data[header..(int)length];
            data = data[(int)length..];
            if (!kept.Contains(type))
            {
                dropped.Write(content);
                continue;
            }

            if (Box(type, content, dropped) is not { } clean)
            {
                return false;
            }

            BinaryPrimitives.WriteUInt32BigEndian(head, (uint)(clean.Length + 8));
            Encoding.Latin1.GetBytes(type, head[4..]);
            output.Write(head);
            output.Write(clean);
        }

        Drop(data, dropped);
        return output.Length > 0;
    }

    private static byte[]? Box(string type, ReadOnlySpan<byte> content, Stream dropped)
    {
        if (type == "jp2c")
        {
            return Codestream(content.ToArray(), dropped);
        }

        if (type == "jp2h")
        {
            using var inner = new MemoryStream();
            return Boxes(content, inner, dropped, "ihdr", "bpcc", "colr", "pclr", "cmap", "cdef", "res ") ? inner.ToArray() : null;
        }

        var bytes = content.ToArray();
        return type == "colr" && bytes.Length > 3 && bytes[0] == 2 && DisplayedPrograms.WithoutTexts(bytes[3..]) is { } profile ? [.. bytes[..3], .. profile] : bytes;
    }

    // The main header, then each part of a tile: a header whose length the part says, and its data.
    private static byte[]? Codestream(byte[] data, Stream dropped)
    {
        using var output = new MemoryStream(data.Length);
        output.Write(data, 0, 2);
        Span<byte> size = stackalloc byte[4];
        var at = Header(data, 2, 0x90, output, dropped);
        while (at >= 0 && at + 12 <= data.Length && data[at] == 0xFF && data[at + 1] == 0x90)
        {
            long length = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at + 6));
            var end = length == 0 ? (data is [.., 0xFF, 0xD9] ? data.Length - 2 : data.Length) : (int)Math.Min(at + length, data.Length);
            using var part = new MemoryStream();
            var pixels = Header(data, at + 12, 0x93, part, dropped);
            if (pixels < 0 || pixels > end)
            {
                return null;
            }

            output.Write(data, at, 6);
            BinaryPrimitives.WriteUInt32BigEndian(size, length == 0 ? 0 : (uint)(12 + part.Length + end - pixels));
            output.Write(size);
            output.Write(data, at + 10, 2);
            part.WriteTo(output);
            output.Write(data, pixels, end - pixels);
            at = end;
        }

        return at < 0 ? null : Ended(data, at, output, dropped);
    }

    // The marker that ends the picture; what follows it is not a part of it.
    private static byte[] Ended(byte[] data, int at, MemoryStream output, Stream dropped)
    {
        var end = at + 2 <= data.Length && data[at] == 0xFF && data[at + 1] == 0xD9 ? at + 2 : at;
        output.Write(data, at, end - at);
        Drop(data.AsSpan(end), dropped);
        return output.ToArray();
    }

    // Copies the segments of a header but its comments and the lengths of tiles (they change, and are optional): where
    // the marker that ends it stands, or -1.
    private static int Header(byte[] data, int at, byte last, MemoryStream output, Stream dropped)
    {
        while (at + 4 <= data.Length && data[at] == 0xFF)
        {
            if (data[at + 1] == last)
            {
                return at;
            }

            var length = 2 + BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at + 2));
            if (at + length > data.Length)
            {
                return -1;
            }

            if (data[at + 1] == 0x64)
            {
                dropped.Write(data, at + 4, length - 4);
            }
            else if (data[at + 1] != 0x55)
            {
                output.Write(data, at, length);
            }

            at += length;
        }

        return -1;
    }
}
