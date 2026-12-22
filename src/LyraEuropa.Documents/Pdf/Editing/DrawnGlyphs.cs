// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>A font that draws with an embedded program, and the codes the pages show with it.</summary>
/// <param name="Decoder">What the codes stand for.</param>
/// <param name="Codes">The codes, with how many bytes each takes.</param>
/// <param name="Kind">The kind of the font that owns the program: <c>TrueType</c>, <c>CIDFontType0</c>...</param>
/// <param name="IsExpert">True when the document gives the font the expert encoding, not known here.</param>
/// <param name="HasMap">True when the font says which glyph each identifier draws, be it the one of the same number.</param>
/// <param name="Map">The glyph of each identifier, two bytes each; null when the font lists none.</param>
/// <param name="IsRead">False when that list is damaged.</param>
internal sealed record ProgramUse(PdfFontDecoder Decoder, IReadOnlyCollection<(uint Code, int Length)> Codes, string? Kind, bool IsExpert, bool HasMap, byte[]? Map, bool IsRead)
{
    /// <summary>The identifiers shown; null when the document does not tell one of them for certain.</summary>
    public List<int>? Cids()
    {
        var cids = Codes.Select(c => Decoder.KnownCid(c.Code, c.Length)).Distinct().ToList();
        return cids.Contains(null) ? null : [.. cids.Select(c => c!.Value).Order()];
    }
}

/// <summary>
/// Tells which glyphs of an embedded font the pages draw. A code is not the identifier of a glyph, nor is an identifier its
/// number in the program: each step is followed only when the document tells it, and every method answers null, so that the
/// font keeps all its letters, as soon as one letter shown could be another glyph than the one found.
/// </summary>
internal static class DrawnGlyphs
{
    private const string CompactKind = "CIDFontType0";

    /// <summary>The numbers of the glyphs of a TrueType font; a simple font finds them by the tables of the program, not read here.</summary>
    public static HashSet<int>? TrueType(IReadOnlyCollection<ProgramUse> uses)
    {
        var used = new HashSet<int>();
        foreach (var use in uses)
        {
            if (!use.Decoder.IsComposite || !use.IsRead || (use.Map is not null && use.Kind == CompactKind) || use.Cids() is not { } cids)
            {
                return null;
            }

            used.UnionWith(cids.Select(cid => use.Map is not { } map ? cid : (2 * cid) + 1 < map.Length ? (map[2 * cid] << 8) | map[(2 * cid) + 1] : 0));
        }

        return used;
    }

    /// <summary>A compact (CFF) font whose glyphs that no page draws are empty: the font itself when they cannot be told.</summary>
    public static byte[] Compact(byte[] font, IReadOnlyCollection<ProgramUse> uses)
    {
        try
        {
            var glyphs = new CompactGlyphs(font);
            return Compact(glyphs, uses) is { } kept ? glyphs.Emptied(kept, [.. uses.Where(u => !u.Decoder.IsComposite).SelectMany(u => u.Codes).Select(c => (int)c.Code)]) : font;
        }
        catch (Exception exception) when (exception is IndexOutOfRangeException or ArgumentException)
        {
            return font;
        }
    }

    private static HashSet<int>? Compact(CompactGlyphs glyphs, IReadOnlyCollection<ProgramUse> uses)
    {
        if (!glyphs.IsListed)
        {
            return null;
        }

        var kept = new HashSet<int>();
        var named = glyphs.IsKeyed ? null : new NamedGlyphs(glyphs);
        foreach (var use in uses)
        {
            var found = use.Decoder.IsComposite ? Numbered(glyphs, use) : named?.Drawn(use);
            if (found is null)
            {
                return null;
            }

            kept.UnionWith(found);
        }

        return kept;
    }

    // An identifier is that of a glyph in a font that has them, the number of a glyph in one that has names. A list of glyphs
    // belongs to TrueType: viewers disagree on what it does here.
    private static IEnumerable<int>? Numbered(CompactGlyphs glyphs, ProgramUse use)
    {
        if (use.Map is not null || !use.IsRead || (glyphs.IsKeyed && (use.HasMap || use.Kind != CompactKind)) || use.Cids() is not { } cids)
        {
            return null;
        }

        if (!glyphs.IsKeyed)
        {
            return cids;
        }

        // Some viewers draw the glyph of the same number for an identifier the font does not have.
        var numbers = Enumerable.Range(0, glyphs.Count).ToLookup(glyphs.Cid);
        return cids.SelectMany(cid => numbers.Contains(cid) ? numbers[cid] : [cid]);
    }

    /// <summary>The glyphs of a compact font by the names simple fonts find them with.</summary>
    private sealed class NamedGlyphs(CompactGlyphs glyphs)
    {
        private readonly List<string> _names = [.. Enumerable.Range(0, glyphs.Count).Select(glyphs.Name)];
        private readonly Dictionary<int, string>? _codes = glyphs.Codes;

        /// <summary>The glyphs a font may draw, those of its accents included; null when a code leads to none for certain.</summary>
        public IEnumerable<int>? Drawn(ProgramUse use)
        {
            // A TrueType font finds its glyphs by tables; the expert encodings are not known here.
            if (use.Kind == "TrueType" || use.IsExpert || glyphs.IsExpert)
            {
                return null;
            }

            var (names, texts, isNamed) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal), true);
            foreach (var code in use.Codes.Select(c => c.Code))
            {
                var (given, encoded) = (use.Decoder.GlyphName(code), use.Decoder.Encoded(code));
                isNamed &= use.Decoder.DrawnName(code) is not null;
                Letters(texts, encoded);
                if (given is not null && _names.Contains(given))
                {
                    names.Add(given);
                    continue;
                }

                // Without that name, viewers turn to the codes of the font or to the letter.
                var own = _codes?.GetValueOrDefault((int)code);
                if (given is null ? encoded is null && own is null : GlyphNames.ToUnicode(given) is null)
                {
                    return null;
                }

                names.Add(own ?? string.Empty);
                Letters(texts, use.Decoder.Mapped(code));
            }

            return Enumerable.Range(0, _names.Count).Where(glyph => names.Contains(_names[glyph])
                || (GlyphNames.ToUnicode(_names[glyph]) is var text && (text is null ? !isNamed : texts.Contains(text) || !text.All(char.IsLetterOrDigit))));
        }

        // An accented letter may be drawn with two others (an i without its dot): those and the signs stay.
        private static void Letters(HashSet<string> texts, string? text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            var plain = RedactionTextForms.WithoutAccents(text);
            texts.UnionWith([text, plain, .. text.Select(c => c.ToString())]);
            if (plain != text && plain.Any(c => c is 'i' or 'j'))
            {
                texts.UnionWith(["\u0131", "\u0237"]);
            }
        }
    }
}
