// SPDX-License-Identifier: EUPL-1.2
// Writes src/LyraEuropa.Documents/Resources/CompatibilityDecompositions.bin (format in Internal/UnicodeCompatibility.cs)
// from the normalization of the machine it runs on: every scalar value whose NFKD differs from its NFD. Run it where the
// runtime normalizes with the newest Unicode version; it refuses to write a table that lacks a mapping of the current one.
//   dotnet run .github/scripts/unicode-compatibility.cs -- <current table> <new table>
#:property PublishAot=false
using System.IO.Compression;
using System.Text;

if (args.Length != 2)
{
    Console.Error.WriteLine("usage: dotnet run .github/scripts/unicode-compatibility.cs -- <current table> <new table>");
    return 2;
}

var current = Read(File.ReadAllBytes(args[0]));
var table = new SortedDictionary<int, int[]>();
for (var codePoint = 0; codePoint <= 0x10FFFF; codePoint++)
{
    if (codePoint is (>= 0xD800 and <= 0xDFFF) or 0xFFFE)
    {
        continue;
    }

    var text = char.ConvertFromUtf32(codePoint);
    var decomposed = text.Normalize(NormalizationForm.FormKD);
    if (decomposed != text.Normalize(NormalizationForm.FormD))
    {
        table[codePoint] = [.. decomposed.EnumerateRunes().Select(r => r.Value)];
    }
}

var lost = current.Where(e => !table.TryGetValue(e.Key, out var mapping) || !mapping.SequenceEqual(e.Value)).Select(e => $"U+{e.Key:X4}").ToList();
if (lost.Count > 0)
{
    Console.Error.WriteLine($"{lost.Count} mappings of the current table are missing or differ here: {string.Join(' ', lost.Take(20))}");
    return 1;
}

using (var output = new DeflateStream(File.Create(args[1]), CompressionLevel.SmallestSize))
{
    foreach (var (codePoint, mapping) in table)
    {
        Write24(output, codePoint);
        output.WriteByte(checked((byte)mapping.Length));
        Array.ForEach(mapping, value => Write24(output, value));
    }
}

Console.WriteLine($"{table.Count} mappings, {table.Count - current.Count} more: {string.Join(' ', table.Keys.Except(current.Keys).Select(c => $"U+{c:X4}"))}");
return 0;

static void Write24(Stream output, int value) => output.Write([(byte)(value >> 16), (byte)(value >> 8), (byte)value]);

static Dictionary<int, int[]> Read(byte[] file)
{
    using var inflated = new MemoryStream();
    new DeflateStream(new MemoryStream(file), CompressionMode.Decompress).CopyTo(inflated);
    var data = inflated.ToArray();
    var map = new Dictionary<int, int[]>();
    for (var offset = 0; offset < data.Length;)
    {
        var (codePoint, count) = (Read24(data, offset), data[offset + 3]);
        map[codePoint] = [.. Enumerable.Range(0, count).Select(k => Read24(data, offset + 4 + (3 * k)))];
        offset += 4 + (3 * count);
    }

    return map;
}

static int Read24(byte[] data, int offset) => (data[offset] << 16) | (data[offset + 1] << 8) | data[offset + 2];
