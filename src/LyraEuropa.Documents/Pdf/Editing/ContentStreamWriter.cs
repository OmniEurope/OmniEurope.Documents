// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Text;
using LyraEuropa.Documents.Pdf.Writing;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>Writes the operations of a content stream back, as <see cref="ContentStreamReader"/> reads them.</summary>
internal static class ContentStreamWriter
{
    /// <summary>The operations as they are written, one byte for each character.</summary>
    public static string ToText(IEnumerable<ContentOperation> operations)
    {
        using var output = new MemoryStream();
        foreach (var operation in operations)
        {
            Write(output, operation, operation.Operands);
        }

        return System.Text.Encoding.Latin1.GetString(output.ToArray());
    }

    /// <summary>Writes an operation with <paramref name="operands"/> for its own (an inline image keeps its own).</summary>
    public static void Write(Stream output, ContentOperation operation, IReadOnlyList<PdfObject> operands)
    {
        if (operation.Operator == "BI")
        {
            WriteInline(output, operation);
            return;
        }

        foreach (var operand in operands)
        {
            PdfSerializer.Write(operand, output);
            output.WriteByte((byte)' ');
        }

        PdfSerializer.Ascii(output, operation.Operator + "\n");
    }

    private static void WriteInline(Stream output, ContentOperation operation)
    {
        PdfSerializer.Ascii(output, "BI\n");
        foreach (var (key, value) in ((PdfDictionary)operation.Operands[0]).Entries)
        {
            PdfSerializer.WriteName(key, output);
            output.WriteByte((byte)' ');
            PdfSerializer.Write(value, output);
            output.WriteByte((byte)'\n');
        }

        PdfSerializer.Ascii(output, "ID ");
        output.Write(operation.InlineData);
        PdfSerializer.Ascii(output, "\nEI\n");
    }
}
