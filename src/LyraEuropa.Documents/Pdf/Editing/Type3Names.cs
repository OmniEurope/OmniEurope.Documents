// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>The drawings of a Type 3 font by code. Its encoding is read once for all the parts of a document.</summary>
internal sealed class Type3Names
{
    private readonly PdfDictionary? _drawings;
    private readonly Lazy<PdfFontDecoder> _decoder;
    private readonly Lazy<ILookup<string, string>> _byText;

    public Type3Names(PdfObjectStore store, PdfDictionary font, CopyBudget budget)
    {
        _drawings = store.Get<PdfDictionary>(font, "CharProcs");
        _decoder = new(() =>
        {
            // Thousands of fonts may share them. Such a font has no program, but nothing prevents a file from giving it one.
            var descriptor = store.Get<PdfDictionary>(font, "FontDescriptor");
            budget.Count((_drawings?.Entries.Count ?? 0) + (store.Get<PdfArray>(store.Get(font, "Encoding") as PdfDictionary, "Differences")?.Count ?? 0));
            budget.Read(new[] { "FontFile", "FontFile3" }.Sum(key => store.Get<PdfStream>(descriptor, key)?.Data.LongLength ?? 0));

            // The names of the codes do not depend on the texts they stand for, whose map may be long.
            var named = new PdfDictionary();
            foreach (var (key, value) in font.Entries.Where(e => e.Key != "ToUnicode"))
            {
                named.Set(key, value);
            }

            return new PdfFontDecoder(store, named);
        });
        _byText = new(() => (_drawings?.Entries ?? []).Where(e => GlyphNames.ToUnicode(e.Key) is not null)
            .ToLookup(e => GlyphNames.ToUnicode(e.Key)!, e => e.Key, StringComparer.Ordinal));
    }

    /// <summary>The drawing with a name, or null.</summary>
    public PdfObject? Drawing(string name) => _drawings?[name];

    /// <summary>The names of the drawings a code may show. A code its font does not name stands, for some viewers, for the letter
    /// of a usual encoding.</summary>
    public IEnumerable<string> Of(byte code) => _decoder.Value.GlyphName(code) is { } name
        ? [name]
        : new[] { StandardEncodings.Standard[code], StandardEncodings.WinAnsi[code], StandardEncodings.MacRoman[code] }.OfType<string>().SelectMany(text => _byText.Value[text]);
}
