// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;
using System.Text;
using LyraEuropa.Documents.Imaging.Jbig2;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>Takes out of pictures in a format of their own what is no pixel: comments, camera data, thumbnails, and what
/// follows the picture. The pixels are not decoded, nor changed. Null when the format cannot be followed.</summary>
internal static class DisplayedPictures
{
    /// <summary>A JPEG picture with the segments decoding needs.</summary>
    public static byte[]? Jpeg(byte[] data, out bool described)
    {
        described = false;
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
                described |= data.AsSpan(at + 2).IndexOfAnyExcept((byte)0, (byte)'\r', (byte)'\n') >= 0;
                output.Write(data, at, 2);
                return output.ToArray();
            }

            var end = at + 4 <= data.Length ? at + 2 + BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at + 2)) : int.MaxValue;
            if (end > data.Length || end < at + 4)
            {
                return null;
            }

            described |= Segment(data.AsSpan(at..end), marker, output);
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

    // Writes a segment when decoding needs it; true when it was a description.
    private static bool Segment(ReadOnlySpan<byte> segment, byte marker, MemoryStream output)
    {
        switch (marker)
        {
            case >= 0xC0 and <= 0xCF or 0xDA or 0xDB or 0xDC or 0xDD:
                output.Write(segment);
                return false;
            case 0xE0 when segment.Length >= 16 && segment[4..].StartsWith("JFIF\0"u8):
                output.Write([0xFF, 0xE0, 0, 16, .. segment[4..16], 0, 0]);
                return segment.Length > 18;
            case 0xEE when segment.Length >= 16 && segment[4..].StartsWith("Adobe"u8):
                output.Write([0xFF, 0xEE, 0, 14, .. segment[4..16]]);
                return segment.Length > 16;
            default:
                // The colour profile is that of the image in the document.
                return !(marker == 0xE2 && segment[4..].StartsWith("ICC_PROFILE\0"u8));
        }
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
    public static byte[]? WithoutExtensions(byte[] data, out bool described)
    {
        described = false;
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
            described |= isComment;
            if (!isComment)
            {
                output.Write(data, start, segment.DataEnd - start);
            }

            start = segment.DataEnd;
        }

        described |= data.AsSpan(start).IndexOfAnyExcept((byte)0, (byte)'\r', (byte)'\n') >= 0;
        return output.ToArray();
    }

    /// <summary>A JPEG 2000 picture: the boxes that say how to read the pixels, and the pixels without comments.</summary>
    public static byte[]? Jpeg2000(byte[] data, out bool described)
    {
        described = false;
        if (data.Length > 2 && data[0] == 0xFF && data[1] == 0x4F)
        {
            return Codestream(data, ref described);
        }

        using var output = new MemoryStream(data.Length);
        return Boxes(data, output, ref described, "jP  ", "ftyp", "jp2h", "jp2c") ? output.ToArray() : null;
    }

    private static bool Boxes(ReadOnlySpan<byte> data, MemoryStream output, ref bool described, params ReadOnlySpan<string> kept)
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
                described = true;
                continue;
            }

            if (Box(type, content, ref described) is not { } clean)
            {
                return false;
            }

            BinaryPrimitives.WriteUInt32BigEndian(head, (uint)(clean.Length + 8));
            Encoding.Latin1.GetBytes(type, head[4..]);
            output.Write(head);
            output.Write(clean);
        }

        described |= data.IndexOfAnyExcept((byte)0, (byte)'\r', (byte)'\n') >= 0;
        return output.Length > 0;
    }

    private static byte[]? Box(string type, ReadOnlySpan<byte> content, ref bool described)
    {
        if (type == "jp2c")
        {
            return Codestream(content.ToArray(), ref described);
        }

        if (type == "jp2h")
        {
            using var inner = new MemoryStream();
            return Boxes(content, inner, ref described, "ihdr", "bpcc", "colr", "pclr", "cmap", "cdef", "res ") ? inner.ToArray() : null;
        }

        var bytes = content.ToArray();
        return type == "colr" && bytes.Length > 3 && bytes[0] == 2 && DisplayedPrograms.WithoutTexts(bytes[3..]) is { } profile ? [.. bytes[..3], .. profile] : bytes;
    }

    // The main header, then each part of a tile: a header whose length the part says, and its data.
    private static byte[]? Codestream(byte[] data, ref bool described)
    {
        using var output = new MemoryStream(data.Length);
        output.Write(data, 0, 2);
        Span<byte> size = stackalloc byte[4];
        var at = Header(data, 2, 0x90, output, ref described);
        while (at >= 0 && at + 12 <= data.Length && data[at] == 0xFF && data[at + 1] == 0x90)
        {
            long length = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at + 6));
            var end = length == 0 ? (data is [.., 0xFF, 0xD9] ? data.Length - 2 : data.Length) : (int)Math.Min(at + length, data.Length);
            using var part = new MemoryStream();
            var pixels = Header(data, at + 12, 0x93, part, ref described);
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

        if (at < 0)
        {
            return null;
        }

        if (at + 2 <= data.Length && data[at] == 0xFF && data[at + 1] == 0xD9)
        {
            output.Write(data, at, 2);
            at += 2;
        }

        described |= data.AsSpan(at).IndexOfAnyExcept((byte)0, (byte)'\r', (byte)'\n') >= 0;
        return output.ToArray();
    }

    // Copies the segments of a header but its comments and the lengths of tiles (they change, and are optional): where
    // the marker that ends it stands, or -1.
    private static int Header(byte[] data, int at, byte last, MemoryStream output, ref bool described)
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

            var isComment = data[at + 1] == 0x64;
            described |= isComment;
            if (!isComment && data[at + 1] != 0x55)
            {
                output.Write(data, at, length);
            }

            at += length;
        }

        return -1;
    }
}
