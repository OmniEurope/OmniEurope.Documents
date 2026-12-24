// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Word;

namespace LyraEuropa.Documents.Conversion;

/// <summary>Writes the inline content of a paragraph in a text format: what is text for every format is told apart here from what
/// each format writes its own way.</summary>
internal abstract class WordInlineWriter
{
    /// <summary>Writes one inline.</summary>
    protected void Inline(WordInline inline)
    {
        switch (inline)
        {
            case WordText text:
                Text(text.Value, inline, null);
                break;
            case WordTab:
                NoteTab();
                Text("\t", inline, null);
                break;
            case WordSymbol symbol:
                Text(symbol.Character.ToString(), inline, symbol.Font);
                break;
            case WordBreak lineBreak:
                Break(lineBreak);
                break;
            default:
                Complex(inline);
                break;
        }
    }

    /// <summary>Writes a text with the formatting of <paramref name="inline"/>; <paramref name="symbolFont"/> is the font of a symbol.</summary>
    protected abstract void Text(string text, WordInline inline, string? symbolFont);

    /// <summary>Reports that the format has no tab stops.</summary>
    protected abstract void NoteTab();

    protected abstract void Break(WordBreak lineBreak);

    /// <summary>Writes what is neither text nor a break: fields, links, notes, pictures, text boxes.</summary>
    protected abstract void Complex(WordInline inline);
}
