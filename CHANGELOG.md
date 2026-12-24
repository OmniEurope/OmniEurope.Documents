# Changelog

Notable changes to this project are documented here, following the Keep a Changelog format.

## [Unreleased]

### Security

- An operator of a page given one operand too many (`(x) 1 0 0 1 72 700 Tm`, `9 72 700 Td`, `/Other /Drawing Do`) was read with its first operands, while viewers take the last ones.
  `PdfRedactor` then looked for the text or the drawing in the wrong place and left it under the area, only covered, without a gap. Text extraction and rendering were wrong in the same
  way. Every operator now takes its last operands, wherever the content is read. Redact such files again, from the original.
- `PdfRedactor` refuses (`PdfRedactionException`) a page with areas that keeps an inline image without a filter whose data holds the letters `EI` between spaces: viewers do not agree on
  where such an image ends. What followed it, a text under an area included, could be left without a gap.
- `PdfEditor.ExtractPages`, `RemovePages`, `Split` and `SplitByRanges` left in the new file, unseen, content of the pages left out. **Make again, from the original, the files these methods
  made with an earlier version when the pages left out were confidential**: a file already made keeps what it holds.
  - The form fields of the pages left out, with their names, values and appearances, came along as soon as a page kept had a field of the same tree. A field now keeps only its widgets
    on the pages kept, and a field with none there leaves. A field shown on several pages keeps its name and value on those kept.
  - A link, an action, a note or a signature of a page kept could bring back a note or a field of another page, the structure tree, an article thread, the document parts, or the whole
    catalog with its attached files and outline. The private data that applications store in pages and forms no longer comes along either.
  - When pages share their resources, the images, forms, patterns, fonts, colour spaces and Type 3 drawings used only by the pages left out came along. The new file now holds only what its
    pages use, so it is smaller too. Some things stay whole: a font a page kept uses (it tells which letters the document uses, not its texts), and all the resources, its own and those
    of what draws it, of a content that cannot be read with certainty: damaged data, a string, an array, a dictionary or an inline image whose end is missing or doubtful, or more than 200
    levels of nesting. A name that the resources of a form, a pattern, a soft mask, an appearance or a Type 3 glyph lack is kept in those of everything that draws it, the page included,
    where viewers look it up.

### Changed

- The fields shown on the pages kept by `PdfEditor.ExtractPages`, `RemovePages`, `Split` and `SplitByRanges` are again part of a form: they can be read and filled, and a field shown
  several times, which some viewers did not draw at all in these files, is drawn. The order in which the values of the fields are calculated (`/CO`)
  and what the form says of its signatures (`/SigFlags`) are not kept, as before.
- The work of one call of `PdfEditor.ExtractPages`, `RemovePages`, `Split` or `SplitByRanges`, all its new files together, is limited, so that a small file made on purpose cannot take
  minutes or all the memory: `InvalidDataException` beyond twenty million steps, and sixteen more for each byte of the document. Everything gone through is counted, copied or not, the
  first time too: an item of an array or an entry of a dictionary is a step, and so are a name of a content for each part that uses it, eight bytes given by each filter of a stream
  read, eight words of a content, eight references followed, and 64 bytes of strings and streams copied; an object of a new file is eight steps. The limit grows when the caller asks for the same pages in
  several files, not several times in the same one. The message says whether the cause is what the pages share, and that fewer pages at a time can work, or pages asked for too many times.
- The new files of one such call are limited to 512 MiB together, and four bytes more for each byte of the document (`InvalidDataException` beyond): they are all returned in memory,
  and a document of 350 KB whose 5,000 pages show the same image made 1.5 GB of files. A 300 KB logo on every page of a document of 1,000 pages is still split page by page. **A document
  that earlier versions split page by page can now be refused**: with 3 MB of fonts that all its pages share, when it has more than about 180 pages. Split it with more pages in each file
  (`PdfEditor.Split(document, 10)`), or copy some of its pages at a time (`PdfEditor.ExtractPages`, `SplitByRanges`) and save each result before the next call. The message says so, or, when
  most of the size comes from a page asked for several times in one file, to ask for it fewer times or to open the document again for each copy.
- What pages asked for several times in one file (`1-,1-`) copy again may take 384 MiB of memory, whatever the size of the document (`InvalidDataException` beyond): the steps
  allowed grow with it, and a document of 1 MB asked for twice could end in `OutOfMemoryException`. This limit is for each new file: `PdfEditor.SplitByRanges` makes its files one
  after the other, and nothing of these copies is kept once a file is written.
- `PdfEditor.Merge` given the same document several times limits in the same way the work and the memory (384 MiB) of what it copies again, and the size of the new file (`InvalidDataException` beyond). Without such a repetition
  it has no limit, as before: opened again for each copy, a document is another one, and what its pages share is written once for each. The message says so, and the README gives an example.
- One new file is also limited to two million lookups of the names of contents in the resources of others (`InvalidDataException` beyond). It takes thousands of pages, each with
  resources of its own, that draw the same contents naming hundreds of resources: 20,000 pages that show the 200 drawings of a Type 3 font without `/Resources`, all naming one image of
  the page, are copied; when these drawings name 200 different images, more than about 9,900 pages are refused.
- A content that pages join to one of their own (`/Contents [shared own]`), such as a letterhead, is read once for all of them when it ends after an operator and holds no inline image.

### Fixed

- Several threads that used one `PdfDocument` at the same time could get wrong pages, texts or files without any error: an object one of them was loading was missing for the others. They
  now get what each would get alone, and this is documented.
- Asking `PdfEditor.ExtractPages` or `Merge` for thousands of pages more than once (`1-,1-`) took memory for each copy of a page in proportion to all the pages: a document of 10,000 empty
  pages, 111 KB, asked for twice ended in `OutOfMemoryException`. A copy now takes memory for itself only.
- A page extracted twice from a document with a form no longer adds hidden copies of the fields and widgets of the other pages: each copy has its own fields, with its own widgets,
  and an action that names a field of another page (`ResetForm`, `Hide`) leads to the field of the first copy of that page.
- A page extracted twice, with a link to another page, no longer adds hidden copies of that other page: both copies of the link lead to the page extracted.
- Reading the letters of a font whose `ToUnicode` map has a range that ends at the last code of four bytes never ended and took all the memory. Such a range is
  now read as any other, and one whose ends are inverted maps nothing.
- Reading the letters of a font took memory for every code of the ranges of its `ToUnicode` map: a file of 3 KB whose map has 400 ranges of 65,536 codes ended in
  `OutOfMemoryException`. A range now takes the memory of one line, whatever the number of its codes. The words that the maps kept by `PdfRedactor` give to codes are searched
  for the text removed up to eight million letters in a document; beyond, the pages are reported with the gap `RedactUncheckedContent`.
- An inline image without a filter whose data holds the letters `EI` between spaces was cut there, and what followed it on the page could be misread. Its data now has the length its size
  gives, when `EI` follows it.

### Changed

- The passwords of encrypted PDF files are prepared in the browser with the compatibility characters of Unicode 16 and 17 too (outlined letters
  and digits, U+A7F1), as a platform that has these versions does. The package now carries the licence of its Unicode data.

## [1.1.0] - 2026-12-23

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

  - Comparing what a document keeps with the removed text cannot recognise every way of writing it again. By default the new
    file is now made only of what the pages display (see Added).
  - Removed letters spaced wider than their size, drawn letter by letter, from the end, in a column or twice for a bold
    effect were not put together again, and the notes that repeat them were not reported.
  - Letters that a font does not identify (glyph names without a meaning, a `ToUnicode` map to spaces or private characters,
    or to a part of the letters only) were passed over in silence by `RedactText`. The encoding that a Type 1 or CFF font
    program carries is now read, and what stays unknown is reported.
  - Text shown with a font that the document does not give stayed without a word: it is reported (`RedactTextUnreadable`).
  - A number an area removed and that a page still shows (in a sentence, beside other numbers, with a plus or minus sign, or with
    its digits set apart otherwise) was not reported. Numbers of one to three digits, years, and numbers of four digits beside others still are not: they
    are on most pages. The README lists the other numbers that are not reported.
  - Text stored after the end of a compact (CFF) font, between its parts or as the name of a glyph that no page draws stayed without a
    word. It is cleared.
  - The name of a glyph that stays could spell the removed text without a word, as it is or letter by letter (`Z_u_r_k`,
    `uni005A00750072006B`, `Zu_rk`). The names kept in compact (CFF), Type 1 and TrueType fonts and in encodings are now compared with
    the removed text and reported; a Type 3 font loses such a name. A Type 1 font is read in all its segments, and is
    reported (`RedactUnreadableContentKept`) when its list of glyphs cannot be read to its end or when something that may give other glyphs
    follows it; the usual ends of fonts are not reported, and the names they hold are compared too.
  - The comments and strings in the encrypted part of a Type 1 font could repeat the removed text without a word. They are compared with it and
    reported. Those of its clear text are cleared in every segment, up to the encrypted part, which stays as it is even when the word `eexec`
    before it is cut in two or missing.

### Fixed

- An accented letter that a compact (CFF) font makes of two others (`endchar` with four operands) is drawn: the page showed nothing in its place.
- A glyph of a compact (CFF) or Type 1 font whose subroutines call one another without end no longer keeps the renderer busy for minutes: past a
  million steps it draws nothing, and the page says so in its gaps.
- A Type 1 font cut in several encrypted segments, whose lengths in the document are wrong, or that has its own word for reading a glyph is drawn
  whole: letters were left out without a word. When a font that is not cut in segments has the word `eexec` earlier in its clear text, the length the
  document gives must be right; otherwise the font is drawn with a look-alike and reported. A letter missing from a font that cannot be read to its
  end is reported, and a font without a glyph that can be read is drawn with a bundled look-alike and reported. A number too large in such a font no
  longer stops the rendering.
- The text of a page is read with the whole encoding of its Type 1 font, even when the length the document gives for the clear text is wrong, with the
  same exception.

### Added

- `PdfRedactionOptions.KeepOnlyDisplayedContent`, true by default: a redaction writes only what the pages display. Document
  information, bookmarks, links, notes, form fields, signatures, accessibility tags, attached files, scripts, page labels,
  layers, invisible text and image descriptions are left out, each with a gap whose code ends in `Removed`. Set it to false to keep
  what 1.0.0 kept.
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

- `PdfRedactor.Redact` and `RedactText` no longer keep notes, links, form fields and document information unless
  `KeepOnlyDisplayedContent` is false.
- Unless `KeepOnlyDisplayedContent` is false, the letters that no page uses any more lose their shape in compact (CFF) and composite
  TrueType fonts. A font keeps every shape when the file does not tell for certain which one each letter still shown has, as with a
  predefined character map other than `Identity-H` and `Identity-V`; the README lists these fonts. The glyphs that a letter shown draws in turn
  (an accented letter made of two) keep their shape too.
- Character maps that complete another one of the file (`UseCMap`) or give undefined codes a glyph (`notdefrange`) are followed, and a
  Type 3 font may name its drawings by its base encoding, when text is read, drawn or redacted.
- `RedactVectorsPaintedOver` is reported only when a line or a shape meets an area, or when the page has a gradient; a line
  elsewhere on the page no longer counts.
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
