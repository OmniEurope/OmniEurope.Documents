// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using LyraEuropa.Documents.Internal.Crypto;
using LyraEuropa.Documents.Pdf.Objects;

namespace LyraEuropa.Documents.Pdf.Writing;

/// <summary>
/// The indirect objects of a PDF being written, numbered from 1, and the writer of the complete file:
/// header, objects, cross-reference table, trailer. The file identifier is a hash of the body, so equal
/// documents produce equal bytes.
/// </summary>
internal sealed class PdfObjectTable(int firstNumber = 1)
{
    private readonly List<PdfObject?> _objects = [];

    public int FirstNumber => firstNumber;

    /// <summary>Told each object added or reserved; it may throw to stop.</summary>
    public Action? WhenAdded { get; init; }

    /// <summary>The objects added, with their numbers.</summary>
    public IEnumerable<(int Number, PdfObject Value)> Objects => _objects.Select((o, i) => (firstNumber + i, o ?? PdfNull.Instance));

    public int Count => _objects.Count;

    public PdfReference Add(PdfObject value)
    {
        WhenAdded?.Invoke();
        _objects.Add(value);
        return new PdfReference(firstNumber + _objects.Count - 1, 0);
    }

    public PdfReference Reserve()
    {
        WhenAdded?.Invoke();
        _objects.Add(null);
        return new PdfReference(firstNumber + _objects.Count - 1, 0);
    }

    public void Set(PdfReference reference, PdfObject value) => _objects[reference.Number - firstNumber] = value;

    public PdfObject? Get(PdfReference reference) =>
        reference.Number >= firstNumber && reference.Number < firstNumber + _objects.Count ? _objects[reference.Number - firstNumber] : null;

    /// <summary>Writes the file; with an encryptor every object but the encryption dictionary is encrypted and the
    /// file is marked PDF 2.0 (the version of the AES-256 handler).</summary>
    public void Write(Stream output, PdfReference root, PdfReference? info, string version = "1.7", PdfEncryptor? encryptor = null)
    {
        using var body = new MemoryStream();
        WriteBody(body, root, info, version, encryptor);
        body.Position = 0;
        body.CopyTo(output);
    }

    /// <summary>The file, as <see cref="Write"/> writes it, made in <paramref name="buffer"/>, which holds nothing worth keeping: a
    /// call that makes thousands of files gives the same one for all of them. <paramref name="whenWritten"/> is told the length of
    /// the file after each object; it may throw to stop.</summary>
    public byte[] ToArray(MemoryStream buffer, PdfReference root, PdfReference? info, PdfEncryptor? encryptor = null, Action<long>? whenWritten = null)
    {
        buffer.SetLength(0);
        WriteBody(buffer, root, info, "1.7", encryptor, whenWritten);
        return buffer.ToArray();
    }

    private void WriteBody(MemoryStream body, PdfReference root, PdfReference? info, string version, PdfEncryptor? encryptor, Action<long>? whenWritten = null)
    {
        var encrypt = encryptor is null ? null : Add(encryptor.Dictionary);
        version = encryptor is null ? version : "2.0";
        PdfSerializer.Ascii(body, $"%PDF-{version}\n");
        body.Write([(byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n']);
        var offsets = new long[_objects.Count];
        for (var i = 0; i < _objects.Count; i++)
        {
            offsets[i] = body.Position;
            PdfSerializer.Ascii(body, (i + 1).ToString(CultureInfo.InvariantCulture) + " 0 obj\n");
            var value = _objects[i] ?? PdfNull.Instance;
            PdfSerializer.Write(encryptor is null || encrypt!.Number == firstNumber + i ? value : encryptor.Encrypt(value), body);
            PdfSerializer.Ascii(body, "\nendobj\n");
            whenWritten?.Invoke(body.Position);
        }

        var id = DocumentCrypto.Sha256(body.GetBuffer().AsSpan(0, (int)body.Length))[..16];
        var xref = body.Position;
        PdfSerializer.Ascii(body, $"xref\n0 {_objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            PdfSerializer.Ascii(body, offset.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        }

        var trailer = new PdfDictionary()
            .SetNumber("Size", _objects.Count + 1)
            .Set("Root", root)
            .Set("Info", info)
            .Set("Encrypt", encrypt)
            .Set("ID", new PdfArray(new PdfString(id, hex: true), new PdfString(id, hex: true)));
        PdfSerializer.Ascii(body, "trailer\n");
        PdfSerializer.Write(trailer, body);
        PdfSerializer.Ascii(body, $"\nstartxref\n{xref.ToString(CultureInfo.InvariantCulture)}\n%%EOF\n");
    }
}
