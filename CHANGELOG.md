# Changelog

Notable changes to this project are documented here, following the Keep a Changelog format.

## [Unreleased]

### Security

- PDF redaction (`PdfRedactor.Redact`, `RedactText`) could report a success while the new file still stored what it
  had removed. Affected: every version with `PdfRedactor` up to 1.0.0, those of OmniEurope.Documents included. A file redacted
  with one of them can still hold the removed content if its source had one of the shapes below: redact the source
  again.
  - A form or an image redacted on one page stayed in the file when another page shared the resources that name it,
    when the page named it twice, or when it was also reached through a form, a pattern, an alternate image, a soft
    mask or a Type 3 glyph.
  - A removed note stayed, with its text, when its pop-up window or a reply lay outside the area; a removed form field
    kept its value and its other appearances; an action, a signature or a structure destination could bring back a
    removed annotation, the outline, the named destinations or the structure tree.
  - The private data, metadata and associated files of a redacted page or form were kept, and so were the thumbnail
    another page shared, the replacement texts of outlines and inline images under an area, the text of a soft mask
    under an area, a string shown with the wrong operator, and text a form clips away.
  - Removed text was kept without being reported when it was written with escapes in a link or a script (`%20`,
    `\u00e9`), as `ActualText` or `Alt` in a page, form, appearance, pattern, mask or glyph, in a comment, an unused
    operand, a palette, a destination or button state name, rich text cut by tags, a private entry or stream, or an XMP
    packet with character references.
  - Text written from top to bottom (`Identity-V` and the like) was placed as if it ran to the right: letters stayed
    under an area. It is now placed, extracted and drawn along its line; when the place cannot be computed, a gap says so.
  - What an area removed without drawing it letter by letter (a pattern, the appearance, title, subject or rich text of a
    note, the caption of a button, letters no font names) was not looked for in the title and the notes.
  - A damaged form under an area kept the bytes that could not be read; it is now removed whole. The template page a link leads
    to was copied unredacted.
  - A small file that repeats a soft mask or a form thousands of times, or whose forms draw one another without end, took minutes
    and gigabytes to redact or to extract (`page.Letters`, now read up to about 500,000 letters drawn by forms).
  - The new file now stores nothing that only leads to removed content, nor a drawing, pattern, graphics state or glyph
    that no page draws.

### Added

- Redaction gaps for what cannot leave: `RedactContentStillDrawnElsewhere` (the same content is also drawn outside the
  areas), `RedactTextRemainsElsewhere` (notes, links, fields, scripts or other text still say it),
  `RedactEmbeddedFilesKept` (attached files and media are kept unread), `RedactUnreadableContentKept` (content outside
  the areas that cannot be decoded, and so was not searched), `RedactUnreadableContentLeftOut` (a part of a redacted
  page that cannot be decoded is dropped) and `RedactMetadataRemoved` (see below).
- Redaction gaps for what is doubtful or could not be checked: `RedactSimilarTextKept` and `RedactSimilarMetadataKept` (a
  short word, a word inside a longer one, without its accents...), `RedactRemovedTextUnreadable` and `RedactTextUnreadable` (letters
  their font does not identify), `RedactTextMayRemainUnderArea` (text that cannot be placed), `RedactUncheckedContent` (data of an
  unknown kind, or a search given up) and `RedactSignatureKept`.
- `RedactText` and `FindText` match ligatures, decomposed accents and the different spaces, and `RedactText` reports a text that
  runs over two lines or has its letters drawn far apart.

### Changed

- Redaction drops an entry of the document information, or an XMP packet, that carries removed text: a removed line, or
  one of its words of four letters or digits or more. `RedactText` also looks for the text asked for, on the pages and
  outside them. `PdfRedactionOptions.RemoveMetadata` now reaches the metadata of images, forms and fonts too.
- The sentences of the redaction gaps are written for readers who do not know PDF, and most now end with the page numbers
  (`DocumentGap.Arguments`): compare codes, not sentences.
- A drawing redacted the same way on several pages is stored once, and one that a page repeats at the same place counts once in
  `RemovedGlyphs`, `RemovedText` and the image counts.
- `PdfLetter` of a font written from top to bottom: `X` and `Y` are the point the glyph hangs from, `Rotation` is that of the
  line (-90 on an upright page).
- A font set by a graphics state (`gs`) is followed; text of a soft mask shown with a font that cannot be resolved
  refuses the redaction, like that of a form.

## [1.0.0]

Formerly OmniEurope.Documents. The package is renamed LyraEuropa.Documents and its version restarts at 1.0.0.

### Added

- Word (`.docx`): creation, in-place editing (tracked changes accepted or rejected, fields and contents updated),
  reading of text, structure and charts, validation against the ECMA-376 schemas.
- Excel (`.xlsx`): creation, in-place editing without loss, reading of cells, sheets and charts, formula
  recalculation.
- PDF: creation with flow layout, PDF/A-2b and PDF/A-2u, AES-256 encryption (also in Blazor WebAssembly), merge,
  split, compress, reorder, rotate, stamp, watermark, redaction by area or text match, interactive forms (read, fill,
  flatten), PAdES baseline B-B signing and verification, text and image extraction, page rendering to PNG.
- Conversions: Word to PDF, HTML and Markdown; Excel to PDF, CSV and HTML; Markdown to PDF, Word and HTML; CSV to
  Excel; PDF to Word, Markdown and HTML (text layer, with an extension point for text recognition).
- Charts read from Excel and Word and drawn as vector graphics in the PDF of a conversion.
- Markdown, CSV, HTML and diff utilities, image codecs (PNG, JPEG, JBIG2, JPEG 2000), TrueType reading and subsetting
  with bundled OFL 1.1 fonts.
- No dependency: the package uses only the .NET base class library, and targets `net10.0` and `net11.0`.
