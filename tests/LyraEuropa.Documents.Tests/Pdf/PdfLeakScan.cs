// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>Looks for a text in everything a PDF file stores, whatever reaches it or not: the raw bytes, every string
/// (Latin-1 and UTF-16), every decoded stream, the strings of the content streams joined as they are shown, and the
/// samples of the images (the red ones alone for RGB, which a redrawn grey image becomes).</summary>
internal static class PdfLeakScan
{
    /// <summary>Where <paramref name="secret"/> is found, empty when nowhere.</summary>
    public static IReadOnlyList<string> Find(byte[] pdf, string secret)
    {
        var found = new List<string>();
        void Look(string where, string text)
        {
            if (text.Contains(secret, StringComparison.OrdinalIgnoreCase))
            {
                found.Add(where);
            }
        }

        Look("raw bytes", Encoding.Latin1.GetString(pdf));
        var store = PdfDocument.Open(pdf).Store;
        foreach (var number in store.ObjectNumbers)
        {
            Walk(store, store.Resolve(new PdfReference(number, 0)), "object " + number, Look, 0);
        }

        return found;
    }

    private static void Walk(PdfObjectStore store, PdfObject? value, string where, Action<string, string> look, int depth)
    {
        switch (value)
        {
            case PdfString text:
                look(where + " (string)", Encoding.Latin1.GetString(text.Bytes));
                look(where + " (text string)", text.ToText());
                break;
            case PdfArray array when depth < 16:
                foreach (var item in array.Items)
                {
                    Walk(store, item, where, look, depth + 1);
                }

                break;
            case PdfDictionary dictionary when depth < 16:
                if (dictionary is PdfStream stream)
                {
                    Stream(store, stream, where, look);
                }

                foreach (var (key, item) in dictionary.Entries)
                {
                    Walk(store, item, where + " /" + key, look, depth + 1);
                }

                break;
        }
    }

    private static void Stream(PdfObjectStore store, PdfStream stream, string where, Action<string, string> look)
    {
        var data = store.DecodeBytes(stream);
        look(where + " (stream)", Encoding.Latin1.GetString(data));
        look(where + " (UTF-16 stream)", Encoding.BigEndianUnicode.GetString(data));
        if (stream["Subtype"] is PdfName { Value: "Image" })
        {
            look(where + " (red samples)", Encoding.Latin1.GetString(data.Where((_, i) => i % 3 == 0).ToArray()));
            return;
        }

        var shown = new StringBuilder();
        var everyOperand = new StringBuilder();
        foreach (var operation in ContentStreamReader.Read(data))
        {
            foreach (var operand in operation.Operands)
            {
                Append(operand, shown);
            }

            // The operands no operator takes are stored all the same.
            var lexer = new PdfLexer(data, operation.Start);
            while (operation.InlineData is null && lexer.Position < operation.End && lexer.Next() is { Kind: not PdfTokenKind.End } token)
            {
                everyOperand.Append(token.Value is PdfString text ? Encoding.Latin1.GetString(text.Bytes) : string.Empty);
            }
        }

        look(where + " (content strings)", shown.ToString());
        look(where + " (strings before every operator)", everyOperand.ToString());
    }

    private static void Append(PdfObject operand, StringBuilder shown)
    {
        switch (operand)
        {
            case PdfString text:
                shown.Append(Encoding.Latin1.GetString(text.Bytes));
                break;
            case PdfArray array:
                array.Items.ForEach(i => Append(i, shown));
                break;
            case PdfDictionary dictionary:
                foreach (var entry in dictionary.Entries)
                {
                    Append(entry.Value, shown);
                }

                break;
        }
    }
}

/// <summary>Edits of the text of a small hand-written PDF (a changed length makes the reader look its objects up again).</summary>
internal static class RawPdfEdits
{
    public static byte[] Replacing(this byte[] pdf, string text, string replacement)
    {
        var source = Encoding.Latin1.GetString(pdf);
        Assert.Contains(text, source, StringComparison.Ordinal);
        return Encoding.Latin1.GetBytes(source.Replace(text, replacement, StringComparison.Ordinal));
    }
}
