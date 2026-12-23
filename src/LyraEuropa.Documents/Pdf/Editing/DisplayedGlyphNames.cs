// SPDX-License-Identifier: EUPL-1.2
using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using LyraEuropa.Documents.Pdf.Rendering.Fonts;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>Compares with the removed text the names of the glyphs that stay in the fonts (<see cref="GlyphNameTexts"/>), wherever a font
/// writes them. Viewers find glyphs by those names: they are reported, not changed.</summary>
internal sealed class DisplayedGlyphNames(DisplayedObjects objects)
{
    private const int NamesOfTable = 32;

    /// <summary>Reports a name that repeats removed text.</summary>
    public void Check(string name)
    {
        foreach (var text in Texts(name))
        {
            objects.Context.Check(text.Text, objects.Page, onlyCertain: text.IsLoose);
        }
    }

    /// <summary>Whether a name repeats removed text, or resembles it.</summary>
    public bool Repeats(string name) =>
        Texts(name).Any(t => objects.Context.Find(t.Text, objects.Page) is var match && (match == RemovedTextMatch.Certain || (match == RemovedTextMatch.Similar && !t.IsLoose)));

    /// <summary>The names of the <c>post</c> table of a TrueType or OpenType font, those no glyph uses included.</summary>
    public void CheckTable(byte[]? font)
    {
        if (font is null || DisplayedPrograms.Table(font, "post") is not { Length: > NamesOfTable + 2 } table || BinaryPrimitives.ReadUInt32BigEndian(table) != 0x00020000)
        {
            return;
        }

        // A number for each glyph, then the names, each after its length.
        for (var at = NamesOfTable + 2 + (2 * BinaryPrimitives.ReadUInt16BigEndian(table.AsSpan(NamesOfTable))); at < table.Length; at += table[at] + 1)
        {
            Check(Encoding.Latin1.GetString(table.AsSpan(at + 1, Math.Min(table[at], table.Length - at - 1))));
        }
    }

    /// <summary>The names a Type 1 font gives its glyphs, those of its encoding, and the comments and strings of its private part; it is
    /// reported when it has no name that can be read, or when a part of it that could give others cannot.</summary>
    public void CheckType1(byte[] font)
    {
        if (objects.Context.Removed.IsEmpty)
        {
            return;
        }

        var contents = Type1Font.ReadContents(font);
        if (!contents.IsWhole)
        {
            objects.Context.Gaps.Add(RedactGapCodes.RedactUnreadableContentKept, objects.Page);
        }

        foreach (var name in contents.Names)
        {
            Check(name);
        }

        objects.Context.Check(DisplayedPrograms.CommentsAndStrings(Encoding.Latin1.GetBytes(contents.Outside)), objects.Page);
    }

    private IReadOnlyCollection<GlyphNameText> Texts(string name)
    {
        try
        {
            return objects.Context.Removed.IsEmpty ? [] : GlyphNameTexts.Of(name);
        }
        catch (RegexMatchTimeoutException)
        {
            objects.Context.Gaps.Add(RedactGapCodes.RedactUncheckedContent, objects.Page);
            return [];
        }
    }
}
