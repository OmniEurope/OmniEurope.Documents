<!-- SPDX-License-Identifier: EUPL-1.2 -->
```text
██████╗  ██████╗  ██████╗██╗   ██╗███╗   ███╗███████╗███╗   ██╗████████╗███████╗
██╔══██╗██╔═══██╗██╔════╝██║   ██║████╗ ████║██╔════╝████╗  ██║╚══██╔══╝██╔════╝
██║  ██║██║   ██║██║     ██║   ██║██╔████╔██║█████╗  ██╔██╗ ██║   ██║   ███████╗
██║  ██║██║   ██║██║     ██║   ██║██║╚██╔╝██║██╔══╝  ██║╚██╗██║   ██║   ╚════██║
██████╔╝╚██████╔╝╚██████╗╚██████╔╝██║ ╚═╝ ██║███████╗██║ ╚████║   ██║   ███████║
╚═════╝  ╚═════╝  ╚═════╝ ╚═════╝ ╚═╝     ╚═╝╚══════╝╚═╝  ╚═══╝   ╚═╝   ╚══════╝
                  Word  ·  Excel  ·  PDF  ·  Markdown  ·  CSV
```

# LyraEuropa.Documents

A .NET library to **create, edit, convert and read documents**: Word, Excel, PDF, Markdown and CSV. One
NuGet package, no user interface, no dependency, licensed under EUPL-1.2.

```powershell
dotnet add package LyraEuropa.Documents
```

## What the package does

| Format | Create | Edit | Read | Convert |
|---|---|---|---|---|
| Word (`.docx`) | yes | yes, tracked changes accepted or rejected, fields and contents updated | text and structure, charts, schema validation | to PDF, to HTML, to Markdown |
| Excel (`.xlsx`) | yes | yes, in place without loss | cells, sheets and charts | to PDF, to CSV, to HTML |
| PDF | yes, AES-256 encryption, PDF/A-2b and PDF/A-2u | merge, split, compress, reorder, rotate, stamp text and images, watermark, encrypt, redact by area or text match, fill and flatten forms, field formats, signature fields, sign (PAdES B-B) | text, form fields and their formats, signatures verified, **no OCR** | from Word, Excel, Markdown, HTML, images; to PNG; to Word, Markdown and HTML from the text layer |
| Markdown | yes | yes | yes | to PDF, to Word, to HTML |
| CSV | yes | yes | yes | to Excel |

PDF operations: merge several files, split a file (by pages or ranges), compress (images and streams),
extract the text of a PDF that contains text, read the metadata, render a page to a PNG image (`PdfRenderer`:
paths, text, images including JBIG2 and JPEG 2000, shadings, tiling and shading patterns, the sixteen blend modes,
soft masks and transparency groups, composited in RGB). Forms
(`PdfForm`) are read, filled with appearances drawn in embedded fonts and flattened, as incremental updates that
keep the original bytes. `PdfDocumentBuilder.Conformance` and the conversion options write PDF/A-2b or
PDF/A-2u (sRGB output intent with a profile computed in code, XMP identification, no encryption). `PdfSigner`
signs with an application certificate (PAdES baseline B-B, detached CMS written with `System.Formats.Asn1`) and
verifies signatures (byte range, digest, signature, signing certificate; certificate trust is the application's).
PDF writing (`PdfFlowLayout`) flows paragraphs, images and tables (borders per side, header rows repeated) across pages,
reserves header and footer zones (`PdfFlowOptions.HeaderHeight`, `FooterHeight`), and lays out fixed-width aligned
blocks (`AddBlock`) and padded filled boxes (`AddBox`); fonts come in regular, semi-bold (`PdfFont.AsSemiBold`),
bold and italic.

`PdfRedactor.Redact` truly redacts (the text and image pixels under an area are removed from the new file, not covered), and refuses (`PdfRedactionException`, no
document produced) a page whose text is shown with a font it cannot resolve, since it could not tell whether that text
lies under an area. What it cannot rewrite under an area is removed whole and reported in its gaps (forms nested too
deep, repeated without end or undecodable, tiling patterns whose cell shows text or images); lines, shapes and gradients under an area are
painted over, not removed, and the gaps say so. `PdfRedactor.FindText` lists the areas of a string or a regular expression on every page
and `PdfRedactor.RedactText` redacts them the same way (ligatures, decomposed accents and the different spaces are
compared as the characters they stand for; the case is compared unless you ask otherwise). Text that runs over two
lines, or whose letters are drawn far apart, is not redacted by `RedactText` but reported: draw areas over it. (A
regular expression finds spaced-out letters only as they are written.) A text that differs from the one asked for by its
accents, or by its case when you do not ignore it, is reported, not redacted. Give `Redact` the areas `FindText` found with
the same `PdfDocument`: a page too large to be read whole is then reported.

One `PdfDocument` can be used by several threads at the same time (text, images, rendering, form fields, `PdfEditor`,
`PdfRedactor`, `PdfCompressor`): nothing changes it, and each thread gets what it would get alone. Do not change the byte
array it was opened from meanwhile.

By default (`PdfRedactionOptions.KeepOnlyDisplayedContent`), the new file is made again from what drawing the pages takes,
and nothing else is copied, whether it resembles the removed text or not. The pages look the same outside the areas.
The reader loses, each kind with a gap whose code ends in `Removed`:

| Lost | Code of the gap |
| --- | --- |
| Title, author and the other document information | `RedactInformationRemoved` |
| Bookmarks | `RedactBookmarksRemoved` |
| Links (their text stays, without the link) | `RedactLinksRemoved` |
| Notes, highlights, stamps: what is seen becomes part of the page | `RedactNotesRemoved` |
| Notes and fields that have no drawing of their own | `RedactUndrawnNotesRemoved` |
| Form fields: what they show stays, they cannot be filled in | `RedactFormFieldsRemoved` |
| Electronic signatures: only their drawing stays | `RedactSignaturesRemoved` |
| Accessibility tags, language, descriptions of images | `RedactAccessibilityRemoved` |
| Attached files, sounds, videos | `RedactAttachedFilesRemoved` |
| Page labels, named destinations, article threads | `RedactPageNamesRemoved` |
| Scripts and automatic actions | `RedactScriptsRemoved` |
| Private data of the program that made the document | `RedactApplicationDataRemoved` |
| Layers: what shows when the document opens stays, the rest goes | `RedactLayersRemoved` |
| Invisible text, such as that of a scan made searchable | `RedactHiddenTextRemoved` |
| Comments, camera data and thumbnails held in images | `RedactImageMetadataRemoved` |
| Names of special inks and of uncommon embedded fonts | `RedactResourceNamesRemoved` |
| Content no page shows, such as earlier versions | `RedactUnusedContentRemoved` |

Text that is painted with nothing is left out like invisible text: letters of size 0 or fully transparent (`ca`, `CA`), and text a form
hides with the state it is drawn in. The visible layers are those a viewer shows on opening, a layer that says itself how it
is seen on screen (`/AS`) included.

What stays can then only be on the pages. Reported, page by page:

- content also drawn outside the areas, and what `RedactText` was asked for and did not redact;
- removed words that a page still shows: words of four letters or more with a capital, or with letters and digits, except very common
  ones, and lines of eight characters or more;
- removed numbers that a page still shows, alone, in a sentence or beside other numbers (a table), whatever separates their digits (up to
  three spaces, points, commas, hyphens, apostrophes, slashes, brackets or plus signs; a colon is not accepted between digits: `4829:3178`
  is not `48293178`) and with or without their decimals: a number of five
  digits or more, decimals included; when spaces cut it, of eight digits or more (a telephone, an account), or of five when three
  digits follow each space (`142 500`). Its last eight digits are enough when it has more. A number of four digits counts when no other
  number stands right beside it in what was removed, when only spaces set it apart from others on the page, and when it is not a year from
  1900 to 2099. Numbers side by side can be read in several ways, and the page is searched for all of them but those told below: `2` then
  `142 500` shows `142 500`, but two cells can also make a removed number by chance;
- text whose letters nobody can identify: their font does not say what they are, or the document does not give the font (some
  viewers draw it all the same; under an area, the redaction is refused);
- damaged or doubtful data that a page draws and that is kept: an image whose colours, and so whose length, are unknown, a JPEG image without
  its end mark, a function with words that compute nothing.

Not reported, so read the pages before you send the document:

- numbers of one to three digits, years, and numbers of four digits beside others: they are on most pages, and the gap would say
  nothing any more;
- a date with its digits in another order, or with its year in two digits: `31/07/1985` is neither `1985-07-31` nor `31/07/85`;
- a part of a number: `77421` in `774215`, `250,00` in `1.250,00`. In what was removed, `1 500,00` is not read as `500,00`, so a quantity of
  one to three digits right before a price of three digits and decimals hides it: removed `2 848,53` does not find `848,53`. It is found when
  a sign stands between them (`2 -848,53`) or when the quantity starts with 0 and so cannot be thousands (`0 848,53`). A number that a sign
  joins to others is looked for by itself only when it has five digits in one piece: `77421` of `2026/77421`, not `482.931` of
  `2026/482.931`;
- the start of a telephone. In what was removed, a number of less than eight digits cut by spaces and without decimals, that starts with 0 or
  follows a plus sign and has another number after it, is taken for one and is not looked for by itself: `02 555` of `02 555 12 34`, but also
  `012 345` of `012 345 12` and `12 500` of `+12 500 3`. With decimals it is an amount and is looked for: `1 250,00` of
  `+1 250,00 3 480,00`;
- a number of less than eight digits cut by spaces, or drawn in several pieces, unless three digits follow each space or start each new piece;
- digits other than 0 to 9 (Arabic ones, for example), unless they are part of a whole removed line of eight characters or more;
- words of one to three letters, lower-case and very common words, a removed word inside a longer one, spelled otherwise, or drawn in
  several pieces (a whole removed line of eight characters or more is found all the same): search each name with `RedactText`;
- words inside images or drawn as outlines;
- text that a page draws and nobody sees for another reason than those above, which stays in the file: outside the edges of the page, of
  a form, of a pattern or of a clipping path, behind something else, in the colour of the paper, at a tiny size, used only as a clipping
  path (rendering mode 7), with a glyph of a Type 3 font that has no drawing, or in a fully transparent group when the text sets its own
  opacity again;
- bytes hidden in data that is drawn and has no room for a check: after the pixels of a fax (CCITT) image, inside the compressed data of a
  JPEG, JPEG 2000 or JBIG2 image, after the last point of a mesh shading;
- bytes hidden in an embedded font: the end of the tables of a TrueType font and the gaps of its `glyf` table, and what a Type 1 font holds other than
  its name, notices, comments and glyph names. Its name, comments and strings are cleared in its clear text; in its encrypted part, the comments and
  strings that stand outside the glyphs and subroutines are compared with the removed text and reported. Not looked at there: a string in hexadecimal,
  a name or a word before the list of glyphs, a word between two glyphs, the inside of the glyphs and subroutines. The name of a font that is not
  embedded stays because viewers look for it, and is compared with the removed text;
- bytes hidden in a compact (CFF) font: after the end of the program of a glyph, in a subroutine that no glyph calls, in the unused operators of its
  dictionaries or the values of its hints. What stands between its parts or after the last one is cleared, and so are its texts, except
  the names of the glyphs it keeps;
- some names of glyphs. Those a font keeps (compact, Type 1 and TrueType fonts, and the list of an `Encoding`) are compared with the
  removed text and reported when they repeat it, letters of a ligature put together (`Z_u_r_k`, `uni005A00750072006B`,
  `u005A_u0075_u0072_u006B`, `Zu_rk.liga`); those of a Type 3 font that repeat it are replaced. Not recognised: the name of one letter or sign that is
  also a word (`seven`, `minute`), the usual endings after a dot (`.case`, `.sc`), a word spelled by the names of several glyphs, and a ligature of
  letters whose names the package does not know (`afii57664`, `Acyrillic`). A Type 1 font is read
  in all its segments, without trusting the lengths the document gives; when its list of glyphs cannot be followed to its end (a wrong length in the
  font itself, for one), or when something may give other glyphs after it, `RedactUnreadableContentKept` says so. What may follow without that gap, in
  10,000 characters at most: zeros, the PostScript words fonts end with (`definefont`, `cleartomark`, `{restore}if`), comments, numbers, and names
  (`/Courier findfont`), which are compared with the removed text too. A font that is not cut in segments and has the word `eexec` earlier in its
  clear text, in a comment for one, gives that gap: its encrypted part is not found. The names of its own encoding are those written `dup 65 /A put`;
- a date followed by an amount, read as one number against another date and amount: the last eight digits of `15/04/2026  11 400,91` up to
  the thousands (`04202611`) are not looked for in `16/04/2026  11 999,00`. The date and the amount are each looked for, and
  the eight digits written any other way are found.

Not removed: the width of the gap a removed text leaves, which hints at its length. The letters that no page uses any more lose
their shape in compact (CFF) and composite TrueType fonts, but only when the file tells for certain which shape each letter still shown has.
A letter that draws others (an accented letter made of two) keeps them too. Otherwise the font keeps every shape, and what it says of
the removed letters stays without a gap of its own: their shapes, their names in a compact font, their widths and vertical metrics (`W`, `W2`), the ranges of
codes of its character map and its list of glyphs (`CIDToGIDMap`). The widths, the metrics, the ranges and the list are written again from the
values read, so that no other byte passes; numbers chosen there to spell a text are only recognised in the list of glyphs, which is
reported, as is the name of a glyph that repeats removed text, ligatures included. The letters of the text (`ToUnicode`) are still limited to those of the
codes shown. This is so for:

- a Type 1 font and a simple TrueType font;
- a font read through a predefined character map other than `Identity-H` and `Identity-V` (`UniJIS-UTF16-H`, `90ms-RKSJ-H`...), or through a map
  of its own that completes one of those, gives a code two meanings or none, or cannot be read; its widths stay too;
- a compact font whose encoding, list of glyphs or glyph names do not lead to one shape for each code, or a font that shares its program with one of these;
- a font where a glyph shown may draw others in a way that cannot be followed for certain: a calculation, a missing subroutine or part, a cut list of parts,
  or an accent made of two glyphs in a font whose glyphs have no names.

Two limits of the renderer of the package, not of the redaction, when a redacted file is compared with its source:

- a compact (CFF) font stored under `FontFile2` is not drawn with its own letters; the redaction does read it, and treats it like any other;
- an accent that is itself made of a letter and an accent is drawn in full, where some viewers draw only a part of it; the redaction keeps every part.

A Type 3 font without resources of its own draws with those of the page: when two places give the same name to two things, the first is
kept for both and `RedactUnreadableContentLeftOut` says so.

With `KeepOnlyDisplayedContent = false`, notes, links and fields stay as they are and are only compared with the removed
text. A comparison cannot recognise every way of writing a text again: read the document before sending it. Reported:

- content also drawn outside the areas, and removed text that notes, links, fields, scripts, hidden descriptions
  (`ActualText`, `Alt`), comments or private entries repeat, percent, script and character escapes decoded, whatever the case;
- text that only resembles removed text, to check: a removed word inside a longer one (from five letters, or four with a
  capital or a digit), a word of two or three letters or digits that is a line of its own, has a capital or is a number of
  three digits, the same words without their accents, the last eight digits of a longer number, letters written from the
  end, or a text that left with a removed note, link or description;
- metadata dropped because it repeated removed text;
- attached files, media and electronic signatures, kept as they are;
- removed words and numbers that a page still shows, seen or not, by the same rules as above;
- what could not be checked: damaged content, data of an unknown kind, letters whose font does not say what they are
  or where they are, or whose font the document does not give.

Not detected in that mode: the words and numbers of a page that the rules above leave out (use `RedactText`); words inside images or drawn as outlines; names in the file's syntax (resources, glyphs, tags,
fonts); text inside fonts, colour profiles, functions, character maps, image data, and after the end of compressed data; text in another encoding (Base64,
hexadecimal, shifted letters); initials and other hints a person would understand; the author of a removed note named as the
author of other notes; and the least telling words of a removed line (one or two digits, common words, words of two or three
small letters). Not removed: the letter shapes and character map of an embedded font.

`PdfStamper.AddText` writes text at a position, `PdfStamper.StampImage` places an image and
`PdfStamper.Watermark` writes text across the chosen pages (angle, opacity, in front of or behind the content). `PdfForm.SetFormat` writes the
format of a field (date with its pattern, time, number, percent, special) that `PdfFormField.Format` reads,
`PdfFieldValue.Date` and `PdfFieldValue.Number` fill a field in its format, and `PdfForm.AddSignatureField` adds an
empty signature field that `PdfSigner` can sign (`PdfSignatureOptions.FieldName`). The conversions to PDF write the
document information given in their options (`Information`: title, author, subject, keywords, creator, producer)
in the Info dictionary and the XMP metadata; a producer left empty reads `LyraEuropa.Documents`.

`PdfToWord`, `PdfToMarkdown` and `PdfToHtml` rebuild paragraphs, headings, simple tables and images from the text layer
of a PDF; a page with no text layer is listed in `ScannedPages`, and the text an application's recogniser
(`PdfWordOptions.TextRecognizer`) returns for such a page is placed instead and listed in `RecognizedPages`.

Encryption and password-protected PDFs also work in a browser (Blazor WebAssembly), where the platform offers no AES or
MD5 and no compatibility normalisation: the package uses its own AES, MD5 and SHA-2 there and the platform's
everywhere else.

Charts (`Chart`, read from `XlsxWorksheet.Charts` and from `WordChart`) are read with their series, titles, legend
and colours, and drawn as vector graphics in the PDF of a Word or Excel conversion: clustered, stacked, percent
stacked and horizontal bars, lines, pies and doughnuts. A chart of another type (3-D, area, scatter, radar, stock,
surface, bubble) is drawn as its frame and title only, its type reported as a gap. A combination chart draws its first
bar, line, pie or doughnut type with that type's series and reports the other types of its plot area as gaps. A chart
of a type introduced by Office 2016 (waterfall, treemap, funnel...) is skipped and reported in a Word document, and
drawn as an empty frame, reported, in an Excel sheet. Axes use an automatic scale, and Word to HTML and Markdown leave
charts out (reported). A series holds at most 100,000 points and a chart at most 1,000,000 (its series times its
longest series): the series past that are left out and the chart is reported. Sizes are those of the points a chart
holds, not those it declares; a number that is not finite reads as missing, and the gap width, hole size and first
slice angle are held to the ranges of the schema. A chart, drawing or theme part that cannot be read is skipped (a
theme: the Office colours are used) and reported (for a workbook, in the gaps of Excel to PDF), and does not fail the
load of the document or workbook.

Word to HTML gives one standalone page (style sheet embedded, pictures as `data:` URIs, nothing fetched) in which
every paragraph carries `data-address`, the address `WordEditor` gives the same paragraph, so a viewer can
point at the paragraph an edit will touch. Document text is always encoded and only `http`, `https` and
`mailto` links keep their address.

Word to HTML and Excel to HTML write no `style` attribute: the formatting of each element is a generated class
(`lyra-s0`, `lyra-s1`..., identical formatting sharing one class) of a single style sheet, so the page shows under a
strict Content-Security-Policy without `'unsafe-inline'`:

- `StyleSheetHref` links the sheet (`<link rel="stylesheet">`) instead of embedding it; serve its text
  (`WordHtmlResult.StyleSheet`, or `ExcelToHtml.ConvertWithStyleSheet(...).StyleSheet`) as a file for
  `style-src 'self'`.
- `StyleSheetNonce` puts a nonce on the `style` (or `link`) element for `style-src 'nonce-…'`; only a CSP
  base64 value is accepted, anything else throws `ArgumentException`.
- `WordHtmlOptions.ImageUrlPrefix` serves pictures apart for `img-src 'self'`: `src` becomes the prefix followed
  by `image1.png`, `image2.jpg`..., and `WordHtmlResult.Images` holds each name, media type and bytes. Without it,
  pictures stay `data:` URIs.

A consumer that shows only the page body must include the style sheet too. HTML to Word reads the single-class
rules of a page's own `style` elements (those for `all` or `screen` media and `text/css`), so such a page converts back to Word with its formatting; a linked style
sheet is never fetched and is reported in the gaps.

What a read or a conversion could not render faithfully is listed in the `Gaps` of its result, in English. Each
entry of `GapDetails` is the same gap with a stable code, which `Describe` gives in the language of a culture
(English and French shipped, the current UI culture by default):

```csharp
var result = WordToPdf.Convert(docx);
var remarks = result.GapDetails.Select(g => g.Describe(CultureInfo.GetCultureInfo("fr-FR")));
```

The conversions to PDF (`WordToPdf`, `ExcelToPdf`, `HtmlToPdf`, `MarkdownToPdf`) and page rendering (`PdfRenderer`) accept a `CancellationToken` and throw `OperationCanceledException`, returning no partial output.

Companion tools: HTML parsing and sanitising, text diff (lines and words).

## What it does not do

- **No OCR**: a scanned PDF (images only) gives no text. `PdfToWord` reports each page without a text layer in its
  `ScannedPages` and accepts a recogniser supplied by the application (`PdfWordOptions.TextRecognizer`).
- **No user interface**: components that display or edit documents belong to a separate UI library, which
  can use this package.
- **Saving a loaded `XlsxWorkbook` is not lossless**: it keeps cells, styles, merges, panes and filters only.
  `XlsxEditor` edits cells in place and keeps everything else the file holds (charts, pictures, conditional
  formats, validations, comments, pivot tables). Its charts are read (`XlsxWorksheet.Charts`) but not written.
- **Formulas are recalculated only on request** (`XlsxWorkbook.Recalculate`) and only with the operators and
  common functions the engine computes; defined names, table and multi-sheet references, INDIRECT and OFFSET
  keep their last computed result and are reported.
- Word to HTML leaves line and page breaks to the browser and lists what it approximates in its gaps; Word to
  Markdown lists what Markdown cannot carry (underline, headers and footers, comments, merged cells...).
- Word to PDF wraps text around the floating shapes of body paragraphs (tight and through wrapping by the bounding
  box; not in tables, headers or footers), orders right-to-left and mixed text by the Unicode Bidirectional Algorithm
  with bidirectional classes derived from the Unicode categories, and draws Arabic letters without joining forms.

## Layout

One package, one namespace per format, conversions on their own:

- `LyraEuropa.Documents.Pdf`
- `LyraEuropa.Documents.Pdf.Text` (`page.Letters`, `page.Images`, `page.Text`: the text and images of a page)
- `LyraEuropa.Documents.Pdf.Forms` (`PdfForm`: read, fill and flatten interactive forms)
- `LyraEuropa.Documents.Pdf.Signing` (`PdfSigner`: PAdES baseline B-B signing and verification)
- `LyraEuropa.Documents.Word`
- `LyraEuropa.Documents.Word.Editing` (`WordEditor`: in-place edits, tracked changes accepted or rejected)
- `LyraEuropa.Documents.Word.Validation` (`WordSchemaValidator`: validation against the ECMA-376 schemas)
- `LyraEuropa.Documents.Excel` (`XlsxWorkbook.Recalculate`: formula recalculation)
- `LyraEuropa.Documents.Excel.Values` (`CellReference`, `ExcelDate`, `NumberFormatter`: A1 references, serial dates
  and number formats)
- `LyraEuropa.Documents.Excel.Editing` (`XlsxEditor`: in-place cell edits)
- `LyraEuropa.Documents.Markdown`
- `LyraEuropa.Documents.Csv`
- `LyraEuropa.Documents.Html`
- `LyraEuropa.Documents.Diff`
- `LyraEuropa.Documents.Conversion` (Word to PDF, Word to HTML, Word to Markdown, Excel to PDF, Excel to HTML,
  HTML and Markdown to Word or PDF, images to PDF; `WordFieldUpdater`: tables of contents and fields updated from
  the layout)

Shared building blocks the formats rely on, public for direct use:

- `LyraEuropa.Documents.Fonts` (`TrueTypeFont`, `TrueTypeSubsetter`, `FontLibrary`: font reading, subsetting and the
  shipped font set)
- `LyraEuropa.Documents.Charts` (`Chart`, `ChartSeries`: the chart model shared by Excel and Word)
- `LyraEuropa.Documents.Imaging` (`ImageDecoder`, `PngCodec`, `JpegEncoder`, `ImageScaler`, `RasterImage`: image
  codecs and rasters)
- `LyraEuropa.Documents.Text` (`TextEncodingDetector`, `Windows1252Encoding`: text encoding detection)

## Untrusted input on a server

Every reader is bounded by default, sized for real office documents rather than for a shared server:

- DOCX and XLSX (`PackageLimits.Default`): 2,000 entries, 256 MiB for one part, 1 GiB in total, a compression ratio
  of at most 200 for parts over 1 MiB. A service accepting uploads should pass lower limits, for example
  `XlsxWorkbook.Load(stream, new PackageLimits { MaxPartSize = 32L << 20, MaxTotalSize = 128L << 20 })`.
- PDF: `PdfDocument.Open(stream)` reads at most 1 GiB; `PdfDocument.Open(stream, password, maxLength)` sets the limit.
- PDF pages copied (`PdfEditor.ExtractPages`, `RemovePages`, `Split`, `SplitByRanges`): twenty million steps for a whole call,
  and sixteen more for each byte of the document, a step being an item or an entry gone through or eight bytes decoded; two
  million lookups in the resources of other contents for one new file (`InvalidDataException` beyond). Fewer pages at a time can
  then work. The new files of a call are also limited to 512 MiB together, and four bytes more for each byte of the document, as
  they are all returned in memory and each holds again the images and fonts its pages share: a 300 KB logo on every page passes in a
  document of about 1,700 pages split page by page, and 3 MB of shared fonts in one of about 180 pages. Beyond, copy fewer pages at a
  time, or put more pages in each file.
- PDF pages asked for several times in one file (`PdfEditor.ExtractPages(document, "1-,1-")`): each time, a page is copied again
  with all it shows, and allows no more steps nor bytes. The objects of these copies may also take 384 MiB of memory in one new file,
  whatever the size of the document (`InvalidDataException` beyond); `SplitByRanges` makes its files one after the other, and each may
  take as much. `PdfEditor.Merge` has these limits only when the same `PdfDocument` is given several
  times: for the work and the memory of what it copies again, and for the size of the new file. To repeat a whole document, open it again for each copy: it is
  then another document, without these limits, and what its pages share is written once for each copy. With 500 pages that share 1.2 MB
  of fonts:

  ```csharp
  var once = PdfDocument.Open(bytes);
  PdfEditor.Merge(once, once);                                       // refused: the fonts again for each of the 500 pages, 600 MB
  PdfEditor.Merge(PdfDocument.Open(bytes), PdfDocument.Open(bytes)); // the fonts twice, a few MB
  ```

  To repeat some pages only, extract them once, then merge the file extracted, opened again for each copy. `Merge` keeps no form:
  the fields are no longer part of one, and some viewers then do not draw them.
- PDF redaction: a map from codes to text can give words to billions of codes in a few kilobytes. Those kept in the new file are searched for
  the text removed up to eight million letters for a document; beyond, the pages are reported as holding content that was not checked.
- Excel to CSV: `maxCells` bounds the used range written.

## Requirements

The package targets `net10.0` and `net11.0`. Building it from source needs the .NET SDK 11.0.100 or later (`global.json`).

`PdfPage.Text`, `PdfPage.Letters`, `PdfPage.Images` and the members of the HTML nodes (`QuerySelector`, `OuterHtml`,
`InnerHtml`, `Children`, `ParentElement`, `Matches`, `Closest`) are C# 14 extension members: the calling project needs the
C# 14 compiler (the .NET 10 SDK or later, with a `LangVersion` of `14` or `latest`) and the `using` of their namespace
(`LyraEuropa.Documents.Pdf.Text`, `LyraEuropa.Documents.Html`).

## Dependencies

**None.** The package uses only the .NET base class library (`System.IO.Compression`, `System.Xml`,
`System.Security.Cryptography`, `System.Formats.Asn1`). Everything else (Word, Excel and PDF reading and writing, fonts, images,
Markdown, CSV, HTML, diff, rendering) is written in this repository. Adding a NuGet package to `src/` is
the owner's decision.

The test projects use xUnit v3, `Microsoft.Testing.Extensions.TrxReport` and `coverlet.MTP`; they never
ship in the package.

Third-party data shipped in the package:

- the Liberation (Sans, Serif, Mono), Carlito and Caladea fonts and Noto Sans Symbols 2 (release
  `NotoSansSymbols2-v2.008` of https://github.com/notofonts/symbols, unhinted TrueType), under the SIL Open
  Font License 1.1 (free commercial use, embedding allowed, sold only with software; licences in
  `src/LyraEuropa.Documents/Fonts/Bundled/LICENSE-*.txt`, packed under `fonts/`);
- in the separate `LyraEuropa.Documents.Fonts.dll` of the same package, loaded only when an application calls it,
  the Selawik, Gelasio, Noto Sans, Noto Serif, Roboto, Open Sans and Lato fonts, under the SIL Open Font License
  1.1 (licences and their sources and hashes in `src/LyraEuropa.Documents.Fonts/Fonts/LICENSE-*.txt` and
  `NOTICE.txt`, embedded in that assembly and packed under `fonts/extra/`). `DocumentFonts.Register(library)` adds
  them to a `FontLibrary` (`DocumentFonts.CreateLibrary()` returns a library holding them): Segoe UI draws
  with Selawik, Georgia with Gelasio, Aptos with Roboto (widths differ) and Aptos Serif with Noto Serif, each
  substitution reported as a gap, and Noto Sans and Noto Serif become the fallbacks of unknown sans and serif
  fonts; `DocumentFonts.Licence(family)` and
  `DocumentFonts.Notice()` return the licence texts;
- the Symbol font metrics of Adobe's Core 14 AFM files (`Symbol.afm` from
  https://download.macromedia.com/pub/developer/opentype/tech-notes/Core14_AFMs.zip), unmodified, with
  their licence `MustRead.html` (use, copy and distribution for any purpose, copyright notices kept,
  modifications noted), in `src/LyraEuropa.Documents/Fonts/Bundled/Adobe/`, packed under `fonts/adobe/`
  and embedded in the assembly next to the metrics;
- the Office Open XML schemas (W3C XML Schema) of ECMA-376 5th edition, from
  https://ecma-international.org/publications-and-standards/standards/ecma-376/: the transitional schemas of
  Part 4 (December 2016), the strict schemas of Part 1 (December 2016) and the content types and relationships
  schemas of Part 2 (December 2021), only those a Word package needs, unmodified, under Ecma's default copyright
  notice (copies and implementing works allowed, files unmodified, notice kept), in
  `src/LyraEuropa.Documents/Word/Schemas/` with their notice `NOTICE-Ecma.txt` (sources, archive hashes, the one
  in-memory workaround), embedded in the assembly and the notice packed under `schemas/`;
- the compatibility decompositions of Unicode 17.0, in a form of our own that `.github/scripts/unicode-compatibility.cs` writes from the
  normalization of a runtime that has them, under the Unicode License V3 (free commercial use, notice kept;
  `src/LyraEuropa.Documents/Resources/LICENSE-Unicode.txt`), embedded in the assembly and the licence packed under `unicode/`.

## Development

```powershell
dotnet build                                                   # build
dotnet test --project tests/LyraEuropa.Documents.Tests         # fast tests (a few seconds)
dotnet test --project tests/LyraEuropa.Documents.StressTests   # long tests, before every release
```

The long tests read thousands of damaged files and large documents, and compare conversions run in
parallel.

Git flow: `main` for released versions, `develop` for integration. Contributors branch `feature/*` from
`develop` and open a pull request to `develop`; the maintainer commits to `develop` directly.

## Licence

EUPL-1.2, see [LICENSE](LICENSE).
