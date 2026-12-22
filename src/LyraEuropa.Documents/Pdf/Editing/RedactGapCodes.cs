// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>The codes of the gaps the PDF redaction reports; each is a key of
/// <c>Resources/GapMessages.resx</c>.</summary>
internal static class RedactGapCodes
{
    public static readonly GapCode RedactVectorsPaintedOver = new(nameof(RedactVectorsPaintedOver));
    public static readonly GapCode RedactTilingPatternsRemoved = new(nameof(RedactTilingPatternsRemoved));
    public static readonly GapCode RedactGlyphsMayMove = new(nameof(RedactGlyphsMayMove));
    public static readonly GapCode RedactFormsNestedTooDeep = new(nameof(RedactFormsNestedTooDeep));
    public static readonly GapCode RedactUndecodableForms = new(nameof(RedactUndecodableForms));
    public static readonly GapCode RedactContentStillDrawnElsewhere = new(nameof(RedactContentStillDrawnElsewhere));
    public static readonly GapCode RedactTextRemainsElsewhere = new(nameof(RedactTextRemainsElsewhere));
    public static readonly GapCode RedactSimilarTextKept = new(nameof(RedactSimilarTextKept));
    public static readonly GapCode RedactSimilarMetadataKept = new(nameof(RedactSimilarMetadataKept));
    public static readonly GapCode RedactRemovedTextUnreadable = new(nameof(RedactRemovedTextUnreadable));
    public static readonly GapCode RedactTextUnreadable = new(nameof(RedactTextUnreadable));
    public static readonly GapCode RedactTextMayRemainUnderArea = new(nameof(RedactTextMayRemainUnderArea));
    public static readonly GapCode RedactUncheckedContent = new(nameof(RedactUncheckedContent));
    public static readonly GapCode RedactSignatureKept = new(nameof(RedactSignatureKept));
    public static readonly GapCode RedactMetadataRemoved = new(nameof(RedactMetadataRemoved));
    public static readonly GapCode RedactEmbeddedFilesKept = new(nameof(RedactEmbeddedFilesKept));
    public static readonly GapCode RedactUnreadableContentLeftOut = new(nameof(RedactUnreadableContentLeftOut));
    public static readonly GapCode RedactUnreadableContentKept = new(nameof(RedactUnreadableContentKept));
}
