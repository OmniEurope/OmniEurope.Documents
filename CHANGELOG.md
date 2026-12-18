# Changelog

Notable changes to this project are documented here, following the Keep a Changelog format.

## [Unreleased]

Version 1.4.0. The namespaces and types of the package no longer depend on each other in a circle: every namespace
builds only on the ones below it, and no public type refers back to a type that refers to it. A few public members
moved or were removed for that; each is listed below with the change a consumer makes. Code that only loads, edits,
converts and saves documents is not affected.

### Breaking changes

The README has a "Migrating from 1.3" table with the same changes.

- Language version: `PdfPage.Letters`, `PdfPage.Images`, `PdfPage.Text` and the HTML node members below are C# 14
  extension members. The calling project must compile with C# 14 (the .NET 10 SDK or later, `LangVersion` `14` or
  `latest`); an older language version cannot call them, even with the right `using`.
- PDF: `PdfPage.Letters`, `PdfPage.Images` and `PdfPage.Text` are extension members of `PdfPageText` in the
  namespace `OmniEurope.Documents.Pdf.Text`, beside the extraction code. They were instance properties of `PdfPage`
  in 1.3.x, so this is source compatible once the `using` is added but binary incompatible: an assembly compiled
  against 1.3.x must be recompiled against 1.4.0 (it would otherwise fail at run time with a missing member).
  Migration: add `using OmniEurope.Documents.Pdf.Text;`, recompile; the calls stay `page.Letters`, `page.Images` and
  `page.Text`.
- PDF: `PdfPage.Document` is removed: a page no longer refers to its document. Migration: keep the `PdfDocument`
  the page was read from (`document.GetPage(n)`, `document.Pages`).
- Excel: `XlsxCell.Worksheet` and `XlsxWorksheet.Workbook` are removed: cells and sheets no longer refer to their
  sheet and workbook. Migration: keep the workbook and sheet the cell was reached from.
- Excel: `CellReference`, `ExcelDate` and `NumberFormatter` moved from `OmniEurope.Documents.Excel` to
  `OmniEurope.Documents.Excel.Values`, below the formula engine and the chart model that use them. Migration: add
  `using OmniEurope.Documents.Excel.Values;`. The types changed namespace, so an assembly compiled against 1.3.x must
  be recompiled against 1.4.0.
- Word: `WordContentControlKind` moved from `OmniEurope.Documents.Word.Editing` to `OmniEurope.Documents.Word`,
  beside `WordContentControlMark` which carries it. Migration: add `using OmniEurope.Documents.Word;` where only the
  editing namespace was imported. The type changed namespace, so an assembly compiled against 1.3.x must be
  recompiled against 1.4.0.
- HTML: `HtmlNode.ParentElement`, `Children`, `InnerHtml`, `OuterHtml`, `DescendantElements()`, `QuerySelector()`,
  `QuerySelectorAll()` and `HtmlElement.Matches()`, `Closest()` are extension members of `HtmlQueries` in the same
  namespace, so the node types no longer depend on the serializer and the selector engine. Migration: add
  `using OmniEurope.Documents.Html;` wherever the code calls them and did not import that namespace (an extension
  member is found only through its namespace); the call syntax is unchanged. These were instance members of
  `HtmlNode` and `HtmlElement` in 1.3.x: source compatible, binary incompatible, so an assembly compiled against
  1.3.x must be recompiled against 1.4.0.

### Added

- PDF: `PdfStampOptions.Incremental = false` makes `PdfStamper.StampText` rewrite the whole file without its earlier
  revisions, so cutting the stamped file after its first end-of-file marker no longer gives the unstamped pages back
  (a watermark on a shared copy). The default stays an incremental update, which keeps signatures valid.
- PDF: encryption (`PdfEditor.Encrypt`, `PdfDocumentBuilder` with a password) and opening encrypted files work in
  Blazor WebAssembly: AES (CBC and ECB), MD5, SHA-256, SHA-384 and SHA-512 are written in the package and used where
  the platform does not provide them, and the SASLprep compatibility normalisation of AES-256 passwords uses a
  decomposition table shipped in the assembly there.
- Conversion: `PdfToWord`, `PdfToMarkdown` and `PdfToHtml` convert a PDF from its text layer (paragraphs, headings,
  emphasis, simple tables, images), without OCR; pages with no text layer are reported in `ScannedPages`, and
  `PdfWordOptions.TextRecognizer` lets an application supply the text of such pages (`RecognizedPages`).
- PDF forms: `PdfFormField.Format` reads the format of a field (date with its pattern, time, number, percent,
  special) and `PdfForm.SetFormat` writes it; `PdfFieldValue.Date` and `PdfFieldValue.Number` fill a field in its
  format; `PdfForm.AddSignatureField` adds an empty signature field, signed through `PdfSignatureOptions.FieldName`.
- PDF editing: `PdfStamper.AddText`, `PdfStamper.StampImage` and `PdfStamper.Watermark`; `PdfRedactor.FindText` and
  `PdfRedactor.RedactText` find and truly redact a string or a regular expression.
- Conversion: `WordPdfOptions.Information`, `ExcelPdfOptions.Information` and `ImagePdfOptions.Information` write the
  document information of the PDF; `PdfDocumentBuilder.Producer` and `ModificationDate` set the producer and the
  modification date, the producer defaulting to `OmniEurope.Documents`.

### Changed

- `WordHtmlImage.ContentType` can be set in a `with` expression; the obsolete `MediaType` reads and sets the same
  value.
- xunit.v3 4.0.4 for the test projects.

### Fixed

- Excel to CSV: a number whose format displays something other than a number after its sign
  (`"-2+3+cmd|' /C calc'!A0"`) is neutralised like text; a signed number with separators, a currency, a percent, an
  exponent or a unit in letters (`-1 234,50 €`, `-25%`, `-1,23E+05`, `-5 kg`) keeps its sign unprefixed.
- HTML: a numeric character reference that names no character (`&#0;`, `&#xD800;`, `&#x110000`, a value too long to
  read) reads as U+FFFD, with or without its semicolon, instead of staying as written with a semicolon added.
- HTML: a standard name that starts with a legacy one but that the decoder does not know (`&centerdot;`,
  `&parallel;`, `&timesb;`) stays as written instead of being read as the legacy name followed by stray letters
  (`¢erdot;`).
- Word and Excel to HTML: the style sheet written in the page head can no longer close its `style` element: every `</` is written `<\/`, which a style sheet reads as the same characters.
- PDF rendering: the patterns that read a Type 1 font program match in linear time and stop after five seconds, so a crafted font cannot keep a conversion busy.

## [1.3.1] - 2026-11-19

### Changed

- Excel: the General format writes what a spreadsheet's CSV export writes, up to 15 significant digits without
  scientific notation while the number fits (`0.00001`, `123456789012`, `1000000000000`), scientific beyond
  (`1.23456789012346E+18`, `1E-20`), instead of 10 significant digits and `1E-05`.
- Word: `WordEditor.ReplaceText(IReadOnlyDictionary<string, string>)` replaces every key in one pass: a value is
  never searched again for another key, so the result no longer depends on the key order; where two keys overlap,
  the one starting first wins, the longer one at the same position.
- PDF: `PdfFlowLayout` and `ImagesToPdf.Convert` (with a page size) throw `ArgumentOutOfRangeException` when the
  margins, header and footer leave no room on the page, instead of writing one page per line or a negative scale.
- Excel: the 1900 date system follows the spreadsheet's calendar. Serial 60 is the fictitious 29 February 1900
  (`DAY(60)` is 29, `DATE(1900,2,29)` is 60, shown as 1900-02-29) and `ExcelDate.FromSerial(60)` gives 28 February
  1900 with the time of day; weekdays and day names before 1 March 1900 count 1 January 1900 as a Sunday
  (`WEEKDAY(1)` is 1); serial 0 reads as 1900-01-00; a date-formatted cell holding serial 60 stays a number.
- Excel: a cell or row whose `r` attribute names no position of a worksheet (`A99999999`, `XFE1`, row 0) refuses the
  workbook with `DocumentFormatException` naming the sheet and the reference, instead of placing the cell by its
  position in the file; `XlsxEditor` refuses it the same way.

### Fixed

- Excel number formats: conditional sections (`[>=1000]#,##0,"K";0`, `[Red][<=100]0;[Blue][>100]0`) pick the
  section by their condition; `General` inside a section (`General" units"`) writes the General rendering.
- Excel formulas: `0^-1` and `POWER(0,-1)` give `#DIV/0!`; a zero result is never a negative zero
  (`ROUND(-0.4,0)`); `VALUE` and text arithmetic read dollar amounts and parentheses (`"$1,000"`, `"(5)"`).
- Excel to PDF: a merge reaching past the printed range spans the printed columns only, and is listed on the
  printed rows only.
- Excel: `ExcelDate.ToSerial` keeps a time of day on 30 December 1899 (serial 0 plus its fraction) instead of
  shifting it one day below zero, so a time-only cell no longer shows `########`.
- HTML: legacy character references are read without their semicolon (`&amp`, `&nbsp`, `&eacute`, `&#38`) and the
  upper-case spellings (`&AMP;`, `&COPY`) are decoded; in an attribute value a legacy name followed by a letter, a
  digit or `=` stays as written. Table spans are parsed with the invariant culture.
- Word to PDF: a cannot-split table row taller than a whole page body now starts right under the previous row and breaks across the following pages, as in Word, instead of moving to a new page and leaving a page that holds only the repeated heading rows.
- Excel: `NaN`, `Infinity` and `1e999` stay text in `XlsxCsvConverter.FromCsv`; a stored number that is not finite
  reads as `#NUM!`; `NumberFormatter.Format` shows `#NUM!` for such a number instead of throwing.
- Excel number formats: commas after the decimals scale by a thousand (`0.0,,`), and a section of literal text only
  (`0;"negative"`) no longer appends the digits.
- Excel: a workbook declaring what a sheet cannot hold (a row past the last one, more cells than columns, a range or
  sheet name that is not valid) throws `DocumentFormatException` instead of an argument or format exception;
  `XlsxWorksheet.SetColumnWidth` refuses a column past the last one.
- Excel formulas: `CEILING` and `FLOOR` return the multiple itself (`CEILING(0.3,0.1)` is 0.3).
- PDF tables: a first row taller than the page starts on the current page instead of leaving a blank one.
- Markdown: a heading ending with `#` keeps it on reading back.
- Word to PDF: a section page size outside the 3 to 14400 points a PDF page allows is brought back to that range and
  reported (`PdfPageSizeLimited`); a dot leader to a tab stop far past the page draws only the dots the page can show;
  an unbroken word of tens of thousands of letters breaks in a time that follows its length.
- Word reading: `gridSpan`, `gridBefore` and `gridAfter` are read up to 1000 columns.
- HTML to Word: row spans stop at the last row of the table, so cells declaring huge spans convert quickly.

## [1.3.0] - 2026-11-17

### Added

- Cancellation: `WordToPdf.Convert`, `ExcelToPdf.Convert` and `ToWord`, `HtmlToPdf.Convert`, `MarkdownToPdf.Convert`,
  `PdfRenderer.Render` and `RenderToPng` gain overloads taking a `CancellationToken`, checked per block and page
  laid out, per worksheet, and every 256 content-stream operators; a cancelled run throws
  `OperationCanceledException` and returns nothing. The existing signatures are unchanged.
- `PdfDocument.Open(Stream, string?, long maxLength)`: a stream longer than the limit is refused
  (`InvalidDataException`) before more than the limit is held; a seekable stream is read straight into an array of
  its size.
- PDF flow layout: `PdfFlowOptions.HeaderHeight` and `FooterHeight` reserve a header and a footer zone inside the
  margins. The flow starts below the header and stops above the footer on every page, so a multi-line header no longer
  overlaps the content (`PdfFlowLayout.Top` gives the first position). Both default to 0, which keeps the previous
  behaviour.
- PDF tables: `PdfTable.Borders` (`PdfBorderSides` flags) chooses which edges of each cell are drawn, for example
  `PdfBorderSides.Bottom` for row separators only; `PdfTable.HeaderBorders` and `PdfTableCell.Borders` override it for
  the header rows and for one cell. The default is the full grid, as before.
- PDF flow layout: `PdfFlowLayout.AddBlock` flows paragraphs, tables and other elements in a column of a given width
  aligned left, centred or right (a totals block), and `PdfFlowLayout.AddBox` draws padded text with an optional fill
  and a four-sided border (`PdfBoxStyle`), such as a status badge. Both advance the flow and move to a new page when
  they do not fit.
- PDF writing: `PdfFont.SemiBold` (and `AsSemiBold()`) draws a weight between regular and bold, the regular face
  outlined in its own colour; text measures and wraps exactly as in regular.

### Changed

- `PdfDocument.Open(Stream, string?)` reads at most `PdfDocument.DefaultMaxLength` (1 GiB).
- `XlsxCsvConverter.WriteCsv` and `ToCsv` called without options now neutralise text a spreadsheet would run as a
  formula (prefixed with an apostrophe, CSV injection); numbers are never prefixed, whatever the culture. Pass
  `CsvWriterOptions` to choose (`NeutralizeFormulas` stays off by default in `CsvWriter`).
- The build enforces the code style rules of `.editorconfig`.

### Fixed

- PDF redaction removes the page thumbnail (`/Thumb`) of every redacted page: it showed the page before redaction.
- A JPEG 2000 file with a header box nested in another is refused (`InvalidDataException`) instead of recursing
  without bound.
- Damaged Flate data is recovered in large reads up to the damage, then byte by byte, instead of byte by byte
  from the start.
- An encrypted PDF whose `OE` or `UE` entry is shorter than 32 bytes is reported as damaged data
  (`InvalidDataException`) instead of a cryptographic exception.
- Excel wildcard criteria (`COUNTIF`, `SUMIF`, `MATCH`, `SEARCH`...) match without backtracking, in linear time;
  a pathological pattern could time out and stop the whole recalculation. The pattern is built once per criterion.
- Word to PDF: a table row that cannot split but is taller than a page breaks across pages, as in Word, instead of
  running under the footer.
- Word to PDF: an inline picture taller than an exact line height grows its line instead of covering the lines
  above it.

- Numbers written into PDF content and HTML styles are the same on .NET 10 and .NET 11 at a rounding midpoint
  (`Math.Round(double, digits)` changed there in .NET 11); on .NET 10 a midpoint such as 1.005 pt now writes `1.01pt`.
- Excel scientific formats: a mantissa that rounds up to 10 moves to the next exponent on every framework (`9995`
  under `0.00E+00` is `1.00E+04`, not `10.00E+03`).

### Known limits

- Excel on .NET 10: since 1.2.0 the 15 significant digits are correctly rounded, so the last digit can differ from
  1.1.0 for about 2 % of values (the former runtime conversion rounded ties and very small values less exactly).

## [1.2.0] - 2026-11-11

### Added

- `ExcelHtmlResult` gains `Gaps` and `GapDetails`: Excel to HTML now reports what the workbook could not carry (an
  unreadable drawing that was skipped...), as Excel to PDF does. The two-parameter constructor and its
  deconstruction are unchanged.
- PDF rendering reports a content stream that could not be decoded (`RenderContentStreamUnreadable`) instead of
  drawing a silently blank page; the readable streams of the page still draw.
- A test guard keeps every production source file within 600 effective lines.
- `WordHtmlImage.ContentType`, the name the other image types use for the media type; `WordHtmlImage.MediaType`
  still works and is marked obsolete.

### Changed

- PDF rendering records in the image the resolution it actually used: `PdfRenderOptions.Dpi` is pinched to 1..1200,
  and the PNG now carries the pinched value instead of the requested one.
- `PdfFormField.MaxLength` is null for a field declaring `MaxLen 0` (no limit), as for a field without `MaxLen`.
- An OOXML Strict workbook is refused by `XlsxWorkbook.Load` and `XlsxEditor.Open` with a `DocumentFormatException`
  naming the profile, instead of being read as a workbook without worksheet.
- xunit.v3 4.0.3 for the test projects.
- The package targets `net10.0` and `net11.0`; building it requires the .NET SDK 11.0.100 or later (`global.json`).

### Fixed

- Word: the markup compatibility validator splits `Ignorable`, `ProcessContent` and `Requires` lists on every XML
  white space (tab, line feed, carriage return), not on spaces only.
- Word: merging into a document whose body has no final section properties no longer fails; the section ends with
  default page settings.
- Word: a drop-down list content control without entries refuses any value (`ContentControlValueNotInList`); a combo
  box still accepts free text.
- Word: a culture-sensitive text replacement removes the real length of each match (an ignorable character such as a
  soft hyphen inside the match) instead of the length of the searched text.
- Excel: the editor decodes and encodes the Office escapes (`_xHHHH_`) as the model does, so a text that looks like
  an escape is kept as written.
- Excel formulas: `IFERROR` and `IFNA` evaluate their first operand once; `CEILING` and `FLOOR` of very large finite
  numbers no longer stop the whole recalculation (a non-finite result gives `#NUM!`).
- PDF: page operations (rotate, extract, merge, encrypt, compress) keep the creation and modification dates of the
  source.
- PDF forms: an inherited `MaxLen` is read, enforced when filling and used for comb fields; a terminal value wins.
- PDF tables: the first header row no longer draws past the bottom margin; the headers move to the next page with the
  first body row.
- HTML: descendant selectors after an attribute or a pseudo-class (`div[title] span`, `li:not(.x) a`) match again.
- HTML to Word: `font-weight` and `font-style` keywords are case-insensitive; the character styles of a table cell
  apply to its content without leaking to the next cell; line breaks of preformatted text survive inline elements.
- Charts: finite values near the limits of a double give a finite axis instead of a NaN scale.
- Word to Markdown: an image folder holding a space is written as an angle-bracket destination (`<my images/a.png>`).
- Word to PDF: breaking a word never cuts a surrogate pair in two; a `NextColumn` section starts at the top of the
  following column (from the last column, on a new page).
- TIFF: associated alpha (`ExtraSamples` 1) is divided out of the colour channels, so the image is no longer too dark.
- Excel on .NET 11: `ROUND`, `ROUNDUP`, `ROUNDDOWN`, `CEILING`, `FLOOR` and number formats work at 15 significant
  digits on every framework (`ROUND(2.675,2)` is 2.68), now that .NET 11 converts a double to decimal exactly.

### Known limits

- Excel: the OOXML Strict profile is not supported (Excel saves Transitional by default).

## [1.1.0] - 2026-11-07

### Added

- Word to PDF draws the document's own footnote separator: `WordDocument.FootnoteSeparator` holds the content of the
  `w:separator` footnote when it is not Word's default rule (for example a paragraph with a top border and a right
  indent), read, written back on save and laid out above the footnotes, its height taken from the body; a separator
  holding Word's separator mark keeps the 144 pt rule.
- Vertical page alignment: `WordPageSetup.VerticalAlignment` (`w:vAlign`: top, centre, justified, bottom) is read,
  written and honoured by Word to PDF. A justified full page shares its free space between its paragraphs so that its
  last line ends on the bottom margin (above the footnotes); the last page of the section and a page ended by a break
  stay at the top, as in Word. A page with floating shapes or a continuous section break stays at the top and is
  reported.
- Localizable gaps: every gap of the engine carries a stable code (`DocumentGap`: `Code`, `Arguments`, `Message`),
  described in the language of a culture by `DocumentGap.Describe` (English and French shipped, the current UI
  culture by default). The results that list gaps gain `GapDetails`, in the order of their `Gaps`, whose English
  texts are unchanged; a text the caller adds to `WordDocument.Gaps` or `XlsxWorkbook.Gaps` has no code and reads
  as a generic label in French. A refused content control value carries its `ReasonDetail`.
- Word content controls: `WordEditor.ContentControls()` lists the `w:sdt` of every text part (tag, alias, id, kind,
  text, placeholder state, date format and language, list entries, check state). `FillContentControls` fills them by
  tag (dates written in the control's own format with `w:fullDate` updated, list entries by value or display text,
  check boxes), with `SetDate`, `SelectItem` and `SetChecked`; a value that does not fit leaves its control unchanged
  and is reported, an unknown tag too. `IsTemplate`, `SaveAsDocument` and `ToDocumentArray` turn a .dotx into a .docx.
- Freehand ink: `WordInk` and `WordInkStroke` read from the InkML part of a drawing, drawn as vector strokes in Word to
  PDF and written back on save; the VML picture saved with the ink stands in when the InkML part is missing or
  unreadable. An ink part holds at most 1,000,000 points. `PdfCanvas.StrokePen` strokes a pen path.
- Drawings in the editor: `WordEditableParagraph.Drawings()`, `InsertDrawing`, `ReplaceDrawing` and `RemoveDrawing`
  with `WordDrawingContent` (ink strokes or a PNG with transparency) and `WordDrawingPlacement`; parts left unused by
  a replaced or removed drawing are removed. `WordEditableParagraph.ContentControls()` lists the controls of a
  paragraph.
- `WordHtmlOptions.MarkContentControls` wraps each content control in a `span` (or a `div` for a block control) with
  `data-oe-field`, `data-oe-field-kind`, `data-oe-field-alias` and `data-oe-placeholder`; `WordBlock.ContentControls`
  and `WordInline.ContentControls` tell which controls an item was read from.
- `PdfPageComparison` compares two rendered pages (PDF pages, PNG or raster images) with a channel threshold and a
  neighbourhood tolerance, and returns the share of differing pixels, the same share over the inked pixels and a
  difference image.
- `OmniEurope.Documents.Fonts.dll`, shipped in the package, holds free fonts under the SIL OFL 1.1 (Selawik, Gelasio,
  Noto Sans, Noto Serif, Roboto, Open Sans, Lato) with their licences; `DocumentFonts.Register` adds them to a
  `FontLibrary`, draws Segoe UI with Selawik, Georgia with Gelasio, Aptos with Roboto, and unknown families with Noto.
  The core does not reference it, so a WebAssembly host may load it lazily.
- `WordPdfResult.Fonts` lists each font family a converted document asks for, with the font that drew it (`FontUse`).
  `FontLibrary` gains `Register(TrueTypeFont)`, `AddSubstitute`, `SetClassFallbacks` and `Describe`.
- HTML under a strict Content-Security-Policy: `WordHtmlOptions.StyleSheetHref` and `ExcelHtmlOptions.StyleSheetHref`
  link the style sheet instead of embedding it, `StyleSheetNonce` (both options) writes a nonce on the `style` or
  `link` element (only a CSP base64 value is accepted, anything else throws `ArgumentException`),
  `WordHtmlOptions.ImageUrlPrefix` serves pictures apart (`WordHtmlResult.Images`: name, media type, bytes) instead
  of `data:` URIs. `WordHtmlResult.StyleSheet` and `ExcelToHtml.ConvertWithStyleSheet` (`ExcelHtmlResult`) give the
  sheet to serve as a file.

### Changed

- An explicit Excel range keeps its dimensions after recalculation: `INDEX`, `COUNTBLANK`, `ROWS` and array operations
  see the blank cells past the used area, which stay unallocated until an operation needs every element. `SUMIF`,
  `COUNTIFS` and their kin now return `#VALUE!` for ranges of one cell count but different shapes.
- `WordTable.Text` and Word to PDF leave out rows deleted with change tracking, as HTML and Markdown already did.
- `WordToMarkdown` reports fonts, colours and paragraph formatting that differ from the defaults of the document.
- Filling a combo box content control (`FillContentControls`, `SelectItem`) with text that matches no entry writes it as free text, as Word does (placeholder state cleared, run formatting kept, no entry selected); a drop-down list still refuses a value outside its entries and reports a gap.
- A Word document loaded from a .docx that carries a theme part keeps that theme on save (colour scheme, format scheme and the rest), only the latin theme fonts follow the model's `MajorFont` and `MinorFont`; a document without a theme part keeps the previous behaviour.
- Word to HTML writes no `style` attribute any more: the formatting of each element is a generated class
  (`omni-sN`, identical formatting sharing one class) of the page's style sheet; the page renders as before. A
  consumer that keeps only the body must now include the style sheet.
- `HtmlToWord.Convert` reads the rules of the page's own `style` elements whose selector is a single class (or a list
  of single classes), in sheet order, under the `style` attribute: a page of Word to HTML converts back to Word with
  the same formatting as the former page with `style` attributes (the screen highlight of `HighlightAddress`, a
  display mark, is not carried into the document). Other selectors and at-rules are ignored; a linked
  style sheet is never fetched and is reported in the gaps. `HtmlToWord.Append` (a tree, not a page) is unchanged.
- Rendering a Word 365 export is about ten times faster: a clip rectangle covering the whole page (Word opens many drawings with one) no longer builds a full-page mask; the rendered pixels are unchanged.
- `PdfPageComparison` is about five times faster on the comparison itself (a pixel close to the one at the same position skips the neighbourhood scans, RGB images are read in place) and PNG encoding filters each row in a dedicated loop; results and PNG bytes are unchanged.

### Fixed

- Word to PDF lays headers and footers out again for each page, so a PAGE, NUMPAGES or SECTIONPAGES field takes the
  width of the value it shows there instead of that of its cached result: a "10/27" footer no longer overlaps itself.
- Word to PDF keeps the header rows of a table (`w:tblHeader`) with its first body row: when that row does not fit
  under them at the bottom of a page, both move to the next page, as in Word.
- PDF redaction removes `ActualText`, `Alt` and `E` from named marked-content properties, including those shared with
  aliases, forms and other pages.
- Deeply nested indirect stream lengths are refused with `InvalidDataException` instead of overflowing the stack.
- PDF rendering and image decoding apply colour-key masks and explicit stencil masks. A colour-key mask on a JPEG or
  JPEG 2000 image, and a stencil whose size would multiply the pixels of the image, are reported as a gap.
- Text extraction inherits the font and text parameters of the caller inside a form XObject.
- The PDF creation date no longer depends on the calendar of the current culture.
- `CsvReader` detects the delimiter whatever the read sizes of the `TextReader`, and `CsvWriter` keeps the encoder and
  decoder fallbacks of the given encoding.
- `ROUND`, `ROUNDUP` and `ROUNDDOWN` no longer abort a recalculation on extreme digit counts or values.
- A justified line of a document in compatibility mode 15 (Word 2013 and later) takes a word that overflows it by
  shrinking its spaces by a quarter of their width at most, as Word does, so its line breaks match Word's; a document
  in an earlier mode (Word 2010 and before) keeps pushing the word to the next line. `WordSettings.CompatibilityMode`
  is read from and written to the settings part.
- Word to PDF reports Calibri Light drawn with Carlito Regular (same widths, no light weight).
- A document saved from the model writes a theme part holding its theme fonts, so styles that name a theme font keep
  their font after a save (the colour scheme written is Office's default).
- `HtmlToWord.Convert` reads a page's class rules in time proportional to the sheet and the elements, whatever
  the sheet repeats (each rule is parsed once and only the properties the conversion reads are kept), and skips a
  `style` element meant for another medium (`media` other than `all` or `screen`) or another language (`type`
  other than `text/css`), so a print-only `display:none` no longer drops content.
- An ink part holding a value past any real coordinate (or a number too long to be finite) is refused and
  reported as unreadable, its picture drawn instead, rather than scaled into invalid coordinates.

### Known limits

- Word to PDF: a floating shape anchored in a table row of exact height is not clipped to its cell and may draw past
  the row.
- Word to PDF: a header or footer whose page field would change its height on a page (a wider number wrapping onto
  another line) keeps the layout of its cached result there, since the body was paginated against that height.
- Word to HTML keeps drawing a 144 pt rule above the footnotes, whatever the document's own separator.

## [1.0.0] - 2026-10-20

### Added

- Charts (ECMA-376 part 1, §21.2) are read from Excel and Word and drawn in the PDF of a conversion. The public API is
  `Chart` (kind, grouping, bar direction, series, categories, titles, legend, data labels, colours, fill and border),
  `ChartSeries`, `ChartKind` (`Bar`, `Line`, `Pie`, `Doughnut`, `Unsupported`), `ChartGrouping` (`Standard`,
  `Stacked`, `PercentStacked`) and `ChartLegendPosition`; `XlsxWorksheet.Charts` lists the `XlsxChart` of a sheet
  (`Chart`, `Cells`, `OffsetX`, `OffsetY`, `Width`, `Height`); a chart of a Word document is a `WordChart`, read and
  written back on save (the embedded workbook and `externalData` it linked to are dropped). Word to PDF and Excel to
  PDF draw clustered, stacked, percent stacked and horizontal bars, lines with or without markers, pies and
  doughnuts with their title, legend, axes, ticks and data labels as vector graphics; in Excel to PDF a chart stands
  in the cell holding its top-left corner, the printed range grows to hold the charts and the sheet turns landscape
  for a chart wider than a portrait page. Word to HTML and Word to Markdown report the gap "charts are left out".
  Not drawn, and reported as "chart type not drawn: ...": 3-D, area, scatter, radar, stock, surface and bubble charts,
  which keep their frame and title only. A combination chart draws its first bar, line, pie or doughnut type with its
  series and reports each other type of its plot area. A chart of a type introduced by Office 2016 (`chartex`) is
  skipped and reported in a Word document, and drawn as an empty frame, reported, in an Excel sheet.
  Axis minimum, maximum and logarithmic scale, secondary axes, and the position and number format of data labels are
  not read (automatic scale); rows count 15 pt to place a chart; saving a loaded `XlsxWorkbook` does not write its
  charts (`XlsxEditor` keeps them untouched).
  Limits on untrusted files: a series holds at most 100,000 points and a chart at most 1,000,000 (its series times its
  longest series), the series past that being left out and the chart reported ("chart past the point limit"); the
  size of a series is that of the points its cache holds, never its declared `ptCount`; a cached value, an anchor
  offset or an extent that is not a finite number reads as missing, and an anchor length is capped at 100,000,000
  points; `c:gapWidth` stays within 0 and 500, `c:holeSize` within 1 and 90, `c:firstSliceAng` within 0 and 360; a
  colour value must be six hexadecimal digits. A chart, drawing or theme part that cannot be read (not well-formed, or
  past a package limit) is skipped and reported ("unreadable chart skipped", "unreadable drawing skipped", "unreadable
  theme skipped"; for a workbook, in `XlsxWorkbook.Gaps` and the gaps of Excel to PDF) instead of failing the load.
  A pie or doughnut without a `c:varyColors` element draws every slice in its series colour (no normative source
  states that Office reads the absent element as true; the editors write it explicitly).

- `XlsxWorkbook.Gaps` lists the parts of a loaded workbook that were skipped because they could not be read, as
  `WordDocument.Gaps` does for a Word document.
- `XlsxRecalculationOptions.MaxMatrixCells` (default 1,048,576, one whole column) and `MaxFormulaCells` (default
  8,388,608) set the memory budget of the formula engine, at 32 bytes per cell: a workbook summing ranges larger than
  one column (`SUM(A:T)` over 60,000 rows) can be calculated by raising them. They must be positive, and a formula
  budget that is set must be at least the matrix budget (`ArgumentOutOfRangeException`); left unset, it follows a
  matrix budget raised past it. The nesting limit (256) stays fixed.

- Word to PDF wraps text around floating shapes, lays out right-to-left text and unequal columns (ECMA-376 part 1,
  §20.4.2 and §20.4.3, §17.3.1.6, §17.3.2.30, §17.6.4). Floating shapes anchored in body paragraphs are placed with
  the first line of their paragraph, from the page, the margins (left, right, top, bottom, inside, outside), the
  column, the anchoring character, paragraph or line, by offset or alignment (`left`, `center`, `right`, `top`,
  `bottom`, `inside`, `outside`) or by their simple position. Square wrapping takes the shape's box widened by its
  `distT`, `distB`, `distL` and `distR` out of the lines beside it, on both sides or on the `left`, `right` or
  `largest` side (`wrapText`), each stretch of line filled and aligned on its own (stretches narrower than 18 pt are
  left empty); tight and through wrapping follow the bounding box (reported); top-and-bottom wrapping moves the lines
  below the shape; a line with no room left moves down past the shapes. Lines are broken again wherever the
  paragraph lands (another column, page or position); table rows go below a wrapping shape they would overlap; a
  wrapping shape positioned from its paragraph or line moves below the wrapping shapes placed before it; text boxes
  with `a:spAutoFit` (VML `mso-fit-shape-to-text`) grow to hold their text. Right-to-left paragraphs (`w:bidi`) are
  laid out from the right edge (start and end indents, tabs and alignment taken from the start edge) and every line
  holding right-to-left text is put in drawing order by the Unicode Bidirectional Algorithm (UAX #9: explicit
  embeddings, overrides and isolates, weak types, paired brackets, neutrals, implicit levels, then per line the reset
  of trailing white space and the reordering), right-to-left pieces drawn reversed with mirrored brackets; `w:rtl` runs
  use their complex script font and size and their neutral characters count as right to left, Hebrew, Arabic and
  the other right-to-left letters of any run use the run's complex script font and size. The bidirectional classes
  are derived from the Unicode categories and the right-to-left blocks, with the classes that differ from them listed
  (the base class library publishes no bidirectional property). Arabic letters keep their nominal forms (no joining
  forms: the bundled fonts have no Arabic glyphs), reported as "Arabic letters drawn without joining forms". Unequal
  columns (`w:equalWidth="0"`) take each column's own width and space after it (`w:col/@w:space`, read and written),
  paragraphs and tables reaching a column of another width are broken again at it, the line between columns
  (`w:sep`) is drawn down the middle of each gap, and unequal columns (or columns beside floating shapes) are
  balanced before a continuous section break by placing their content again at decreasing heights. The gaps "text
  does not flow around floating shapes", "right-to-left paragraphs laid out left to right" and "unequal columns laid
  out at the first column's width" are gone; "text does not flow around floating shapes in tables, headers and
  footers" is reported instead. `WordFloatingPosition` gains `HorizontalAlignment`, `VerticalAlignment`,
  `DistanceTop`, `DistanceBottom`, `DistanceLeft`, `DistanceRight` and `WrapSide` (`WordWrapSide`), `WordPageSetup`
  gains `ColumnSpacings`, `WordTextBox` gains `FitsText`, all read and written.

- `PdfRenderer` draws transparency and patterns (ISO 32000-1 §8.7 and §11). The sixteen blend modes of the `BM` entry
  (a name or the first known name of an array, Normal otherwise): Normal, Multiply, Screen, Overlay, Darken,
  Lighten, ColorDodge, ColorBurn, HardLight, SoftLight, Difference, Exclusion and the non-separable Hue,
  Saturation, Color and Luminosity, with the alpha constants `CA` and `ca` and the `AIS` flag, composited in RGB.
  Transparency group forms (`/Group /S /Transparency`) are drawn on their own layer with the blend mode, alpha and
  soft mask reset, then composited as one object; isolated groups start transparent, non-isolated groups start from
  their backdrop and take it out again (§11.4.8), knockout groups composite each object with the initial backdrop
  weighted by its shape. The `SMask` entry of an ExtGState renders its group under the matrix of the `gs` operator:
  `Alpha` keeps the group alpha, `Luminosity` the luminosity of the group over its `BC` backdrop (in the group
  colour space, black by default), the `TR` function applied, the backdrop value kept outside the group box;
  `/None` ends the mask, `q`/`Q` save it. An image with its own `SMask` (or `SMaskInData`) uses it instead of the
  state's mask, and a soft mask image with `Matte` is unpremultiplied. Tiling patterns (`PatternType 1`) fill,
  stroke, text and stencil masks: coloured (`PaintType 1`) and uncoloured (`PaintType 2`, painted with the colour
  given before the name in a `[/Pattern base]` space, the cell's own colour operators ignored), every `TilingType`
  drawn with the exact `XStep`/`YStep` lattice, the pattern `Matrix` placed in the default space of the content
  stream using the pattern (page, form or cell), cells larger than the steps overlapping; the cell is drawn once per
  placement and colour at about the device resolution (at most a million pixels) and taken nearest to each pixel
  centre. Shading patterns also stroke and fill text, with their `Background` outside the shading. The gaps "soft
  masks are not applied", "blend modes are drawn as normal" and "tiling patterns and stroked patterns are drawn as a
  flat colour" are gone; unreadable masks, transfer functions and patterns are reported instead.

- `PdfSigner.Sign` and `PdfSigner.Verify` (`OmniEurope.Documents.Pdf.Signing`: `PdfSignatureOptions`,
  `PdfSignatureVerification`): PAdES baseline B-B signatures (ETSI EN 319 142-1) with a certificate the application
  provides (RSA PKCS #1 v1.5 or ECDSA private key; SHA-256, SHA-384 or SHA-512). An incremental update adds an
  invisible, printable and locked signature field on the first page, the form's `SigFlags` 3 and a signature
  dictionary `/Filter /Adobe.PPKLite /SubFilter /ETSI.CAdES.detached` with `M`, optional `Name`, `Reason`, `Location`
  and `ContactInfo`; its `Contents` holds a detached CMS SignedData (RFC 5652) over the `ByteRange` (the whole file but
  the `Contents` string): issuer and serial number signer, signed attributes content-type id-data, message-digest and
  signing-certificate-v2 (RFC 5035), no signing-time, the signer's and the extra certificates. The CMS is written and
  read with `System.Formats.Asn1` and `X509Certificate2` from the shared framework: `System.Security.Cryptography.Pkcs`
  is a separate package and is not used. Verification reads every signature field and checks the byte range (from the
  start of the file, the gap exactly the hexadecimal `Contents`), the digest of the range against the message digest,
  the signature of the signed attributes with the signer's public key, the signing-certificate-v2 hash, the
  SubFilter, the detached content, the content type, the absence of signing-time and of anything but zero padding
  after the CMS; it says whether the range runs to the end of the file. Certificate trust, chains and revocation are
  not checked (B-B carries no validation data).
- `PdfDocumentBuilder.Conformance` (`PdfConformance.PdfA2b`, `PdfConformance.PdfA2u`), `WordPdfOptions.Conformance` (Word,
  Excel, HTML and Markdown to PDF) and `ImagePdfOptions.Conformance`: PDF/A-2 output (ISO 19005-2). The catalog gets a
  `GTS_PDFA1` output intent whose destination profile is an ICC version 2.1 sRGB display profile computed in code from
  the IEC 61966-2-1 parameters (primaries and D65 white to an RGB to XYZ matrix, Bradford-adapted to D50, tone curves
  sampling the sRGB transfer function at 1024 points; nothing downloaded), and an unfiltered XMP packet with
  `pdfaid:part` 2 and `pdfaid:conformance` B or U that mirrors the information dictionary (title, author, subject,
  keywords, creator, producer, creation date; characters XML cannot carry are left out of both). Fonts were already
  embedded subsets with `ToUnicode`; under PDF/A a character no font has a glyph for is left out instead of showing
  `.notdef` (a `TJ` move keeps the text after it in place), counted in `PdfDocumentBuilder.OmittedCharacters` and
  listed in the conversion gaps; U+FEFF and U+FFFE are not drawn; link annotations are printable; CMYK images are
  converted to RGB (complement formula). Encryption, or a CMYK image added before the conformance was set, makes
  `Save` throw `InvalidOperationException`.
- `PdfForm.Read`, `PdfForm.Fill` and `PdfForm.Flatten` (`OmniEurope.Documents.Pdf.Forms`: `PdfFormField`, `PdfFormWidget`,
  `PdfChoiceOption`, `PdfFieldValue`, `PdfFormFillOptions`): the interactive form of ISO 32000-1 §12.7. Reading walks
  the field tree with its inherited attributes (`FT`, `Ff`, `V`, `DA`, `Q`) and gives each terminal field its full
  dotted name, kind (text, check box, radio group, push button, list box, combo box, signature), value or selected
  values, options (export value and displayed text), on states, flags, maximum length and widgets (page, rectangle,
  on state, text of the current appearance). Filling, as an incremental update that keeps the original bytes, writes
  `V`, the `AS` state of each button widget and the `I` indexes of a list box, and a new normal appearance for each
  text and choice widget: a form XObject the size of the rectangle with the `MK` background and border, then the
  value between `/Tx BMC` and `EMC`, clipped to the padded box, in the field's `DA` family, size (automatic when 0)
  and colour, with the package's embedded font subsets so any Unicode value shows in viewers that do not regenerate
  appearances; single line with `Q` alignment, multiline wrapped and shrunk to fit when the size is automatic, comb
  cells, password masked, list boxes from their top index with selected rows highlighted. A check box or radio
  widget without appearances gets a drawn check mark or dot and an empty `Off` state. Values are checked: unknown
  fields, push buttons, signatures, missing states and choices (free text only in an editable combo box), several
  values for a single choice and texts longer than `MaxLen` throw `ArgumentException`. A hybrid form's `XFA` entry
  is dropped. Flattening draws the normal appearance of every widget that is not hidden into its page as a placed
  form, removes the widgets from the pages and the form from the catalog. Encrypted and damaged files, and fields,
  widgets or pages written as direct objects, are refused with `NotSupportedException`. Annotation appearances are
  placed by one shared routine for rendering and flattening.
- `PdfRedactor.Redact` (`PdfRedaction`, `PdfRedactionOptions`, `PdfRedactionResult`): true redaction into a new
  PDF. Each glyph whose box meets an area is taken out of its string, whole even when only partly inside (the
  text after it keeps its place through a `TJ` adjustment; `'` and `"` are rewritten with their line move and
  spacing); an image an area covers is removed, one it meets is redrawn as RGB with the pixels whose centre lies
  under the area set to the fill colour (soft mask kept); inline images an area meets, stencil masks and images
  that cannot be decoded are removed whole; forms an area meets are rewritten the same way; annotations whose
  rectangle meets an area are removed; marked content around removed text loses its `ActualText`, `Alt` and `E`;
  the areas are then painted (black by default). The original content, replaced images and forms are not written
  to the file; on request the document information and the pages' XMP metadata are dropped. The result gives the
  removed text and counts. Vector graphics and shadings under an area are painted over, not removed (listed in
  the gaps); named marked-content properties are not cleaned; document-level structures are not carried over, as
  with `PdfEditor`. Copying a page no longer writes its original resources a second time when they are replaced.
- `PdfDocumentBuilder.Encryption` and `PdfEditor.Encrypt` (`PdfEncryption`, `PdfPermissions`): AES-256 encryption
  at writing, ISO 32000-2 standard security handler V 5, R 6, crypt filter AESV3, file marked PDF 2.0. User and
  owner passwords are prepared with SASLprep (RFC 4013: non-ASCII spaces mapped, B.1 removed, NFKC, prohibited
  tables and bidirectional rule) and cut to 127 UTF-8 bytes; U, UE, O, OE and Perms follow algorithms 2.B, 8, 9 and
  10; every string and stream is AES-256-CBC with its own random initialisation vector; the file key, salts and
  vectors come from `RandomNumberGenerator`, only base library AES and SHA-2 are used. The owner password must
  not be empty; the XMP metadata may stay in clear (`EncryptMetadata`). The reader now tries the owner password
  first (algorithm 2.A), prepares passwords with SASLprep and falls back to the plain UTF-8 bytes, checks the
  Perms entry against P (an altered file throws `InvalidDataException`) and gives `PdfDocument.Permissions` and
  `PdfDocument.OpenedAsOwner`. Limits: normalization uses the runtime's Unicode version, the bidirectional check
  approximates table D.2 by letter and spacing-mark categories, unassigned code points are allowed; encrypted
  output is not byte-deterministic.
- `WordEditor.TrackedChanges`, `AcceptAllChanges`, `RejectAllChanges`, `AcceptChange`, `RejectChange`
  (`WordTrackedChange`, `WordTrackedChangeKind`): the tracked changes of ECMA-376 Part 1 §17.13.5 in the text
  parts, the styles and the list definitions, listed with their author, date and text and accepted or rejected
  all together or one by one: insertions and deletions (rejected deleted text and field instructions come back as
  text and instructions), moves (a named move is one change, both ends and range markers), inserted and deleted
  paragraph marks (the paragraph that loses its mark joins the next one, which keeps its properties), run,
  paragraph, section, table, table exception, row, cell and grid property changes (rejected, the former properties
  replace the current ones), inserted and deleted rows and cells (a table left without rows goes, its cell keeps a
  paragraph), cell merge changes, tracked list numbering and legacy numbering records. Accept and reject all also
  apply to alternate-content fallbacks; one change applies to its listed copy only. Not handled: revision marks in
  math control properties and custom XML range revisions; removing a cell does not adjust the grid.
- `WordFieldUpdater.Update` (`WordFieldOptions`, `WordFieldUpdate`): updates the tables of contents and the simple
  fields of an edited document from the pages `WordToPdf` lays it out on. `TOC` is rebuilt from the headings
  (`\o` and `\u` by resolved outline level, `\t` by style name, `\h` links, `\n` without page numbers): one
  paragraph per heading in the `TOC1` to `TOC9` styles (added when missing), list label and text, right tab with
  dot leader at the column edge and a `PAGEREF` to a `_Toc` bookmark set on the heading (reused on the next
  update). `PAGE`, `NUMPAGES` and `SECTIONPAGES` of the body and notes, `PAGEREF` (the displayed number, in the
  section's format), `REF`, `DATE`, `TIME`, `CREATEDATE` and `SAVEDATE` (`\@` pictures, `\*` roman and letter
  formats) are computed; the layout is redone until no number moves (four times at most). Left as they were and
  listed in `Gaps`: other fields, `TOC` with `\a`, `\b`, `\c`, `\s` or `\d`, TC entries (`\f`, `\l`), `REF` with
  `\n`, `\r` or `\w`, `PAGEREF` with `\p`, fields outside the laid-out body and notes; page fields of headers and
  footers keep their stored result (each page draws its own).
- `WordSchemaValidator.Validate` (`OmniEurope.Documents.Word.Validation`, `WordSchemaReport`, `WordSchemaError`):
  validates every XML part of a Word package against the Office Open XML schemas of ECMA-376 5th edition shipped
  in the package (transitional WordprocessingML of Part 4 with the DrawingML, VML, math, shared types, document
  properties, custom XML and bibliography schemas it uses, strict WordprocessingML of Part 1, content types and
  relationships of Part 2; source https://ecma-international.org/publications-and-standards/standards/ecma-376/,
  files unmodified under Ecma's default copyright notice, `Word/Schemas/NOTICE-Ecma.txt`, packed under
  `schemas/`). Markup compatibility (Part 3) is processed first: namespaces declared ignorable and not understood
  (`w14`, `w15`...) are removed, `mc:ProcessContent` keeps their content, `mc:AlternateContent` resolves to its
  first understood choice or its fallback, `mc:MustUnderstand` of an unknown namespace and malformed alternate
  content are errors; the content types and relationships parts are validated without it. Each attribute of the
  relationships namespace (`r:id`, `r:embed`...) must name a relationship its part declares. Each error gives the
  part, line, position, element path and the validator's message. Parts no shipped schema covers (core
  properties, custom XML data, extensions) are listed as unchecked; pictures are not read. The schemas compile
  once (the strict schema's three invalid `"off"` defaults read as `false`, see the notice) and validations run
  one at a time. Every Word writer of the package (model, editor, merge, HTML, Markdown and Excel to Word)
  produces documents that validate clean.
- `WordToMarkdown.Convert` (`WordMarkdownOptions`, `WordMarkdownResult`, `WordMarkdownImage`): a Word document to
  GitHub-flavoured Markdown. Headings from outline levels 1 to 6 (a numbered heading keeps its label, the bold or
  italic of its style is not marked), paragraphs, hard line breaks, bold, italic and strike (`**`, `*`, `~~`, spaces
  kept outside the markers), nested bulleted and numbered lists (each item indented under its parent's content,
  numbers counted from the level's start), pipe tables (first row as header, merged cells spread as empty cells),
  `http`, `https` and `mailto` links, footnotes and endnotes as `[^1]` and `[^e1]` defined at the end, pictures as
  reference images whose bytes are returned with their paths, text boxes after their paragraph; tracked changes
  accepted, hidden text left out, text escaped so it reads back literally. What Markdown cannot carry is listed in
  `Gaps`: underline, superscript, subscript and other formatting, headers, footers, comments, page and column
  breaks, empty paragraphs, bookmarks and other link schemes, letter or roman list numbers (written as numbers),
  several paragraphs, lists or nested tables in a cell or a note (joined on one line).
- `ExcelToHtml.Convert` (`ExcelHtmlOptions`): a workbook to one standalone HTML page, each sheet's used range a table
  of the values as Excel displays them (the texts of the CSV export), with column widths (`7w + 5` pixels), merged
  cells as `colspan` and `rowspan` (clipped to the used range, an overlapping range from a damaged file ignored),
  and the font, size, weight, slant, underline, strike, colour, fill, alignment (General: numbers and dates right,
  booleans and errors centred), wrapping and border of each cell as classes of an embedded style sheet; grid lines
  and sheet titles optional, a cell bound (`MaxCells`, default 1,000,000). Workbook text is encoded and font names
  reduced to letters, digits, spaces, hyphens and underscores, colours accepted only as `RRGGBB`; the body passes
  the default `HtmlSanitizer` unchanged. Not rendered: row heights, hidden rows and columns, text running on into
  empty cells (clipped to its cell), number format colours, conditional formats, pictures and charts.
- Fraction number formats are shown as fractions (they were shown as decimals): `# ?/?`, `# ??/??` and more
  placeholders take the fraction closest to the value whose denominator has at most that many digits (up to nine),
  a written denominator (`# ?/8`, `# ??/100`) is kept and the numerator rounded half away from zero, without an
  integer part the fraction is improper (`?/?` shows `3/2`). A zero integer part is left to its placeholders
  (`# ?/?` shows ` 1/2`), a zero fraction becomes spaces of its width (`2    `), a value rounding to zero shows
  `0` without a sign, `?` pads the numerator on the left and the denominator on the right; grouping, literals,
  percent and sections apply as for other numbers.
- PDF images with the `JBIG2Decode` filter (scanned pages) are decoded, read and rendered: the JBIG2 page their data
  holds, after the segments of their `JBIG2Globals`. Generic regions (arithmetic with typical prediction and adaptive
  pixels, or MMR), refinement regions (with typical prediction), text regions (arithmetic or Huffman, every reference
  corner, transposed, with refined instances), symbol dictionaries (generic, refined and aggregate symbols, Huffman
  collective bitmaps, retained contexts), pattern dictionaries and halftone regions, the fifteen standard Huffman
  tables and table segments, page information with its default pixel, combination operators, end of stripe on a page
  of unknown height. Not decoded: extended generic templates (the image is reported as not drawn); colour extensions
  and profiles are ignored.
- PDF images with the `JPXDecode` filter (JPEG 2000, ITU-T T.800 | ISO/IEC 15444-1) are decoded, read and rendered:
  bare codestreams and JP2/JPX files, every tile and tile-part, the five progression orders and POC changes,
  precincts, quality layers, packed packet headers (PPM, PPT), SOP and EPH markers, every code-block style (bypass,
  context reset, termination of each pass, vertically causal contexts, predictable termination, segmentation
  symbols), scalar quantization (derived or expounded) or none, the region of interest shift, the reversible 5-3 and
  irreversible 9-7 wavelets, the RCT and ICT component transforms, subsampled and signed components of 1 to 30 bits,
  the JP2 palette, component mapping, channel definitions (colours reordered, opacity, premultiplied opacity) and
  colour specification (sRGB, grey, sYCC, CMYK, CIE Lab with its ranges, ICC profiles by their data colour space).
  An image without `ColorSpace` takes the colour space of its data, an `Indexed` one takes the samples as indices,
  and `SMaskInData` 1 or 2 makes the opacity channel the soft mask. A codestream cut short decodes what it holds.
  Refused, the image then reported as not drawn: the high-throughput block coder (ISO/IEC 15444-15), part 2
  markers and wavelets, components of more than 30 bits, and a codestream claiming far more samples than its data
  can code (more than 16 million and 4096 per byte). ICC profiles are not applied.
- `XlsxWorkbook.Recalculate` computes every formula of a workbook again, in dependency order across sheets
  (without recursion), and stores the results; a date cell stays a date. Operators with Excel precedence
  (`-2^2` is 4), text and boolean coercion, comparison of numbers, text and booleans, ranges and array constants
  computed element by element, absolute references, whole rows and columns, references to other sheets, Excel
  errors (`#DIV/0!`, `#VALUE!`, `#REF!`, `#NAME?`, `#NUM!`, `#N/A`), and 101 functions: mathematical and
  statistical (SUM, SUMIFS, SUMPRODUCT, AVERAGEIFS, COUNTIFS, ROUND...), logical and information (IF, IFS,
  IFERROR, SWITCH, IS...), lookup (VLOOKUP, HLOOKUP, XLOOKUP, INDEX, MATCH), text (TEXT, TEXTJOIN, SUBSTITUTE,
  FIND...) and dates (DATE, EDATE, EOMONTH, DATEDIF, WEEKDAY...). A cycle throws
  `XlsxCircularReferenceException` with its cells. A formula it does not compute (a defined name, a table
  reference, a reference over several sheets, the union or intersection operator, INDIRECT, OFFSET, another
  function, a syntax error) keeps its stored result and is listed in `XlsxRecalculation.Unsupported`; a formula
  returning an array fills its own cell only.
- Loading an `.xlsx` gives each cell of a shared formula its own formula, the group's first one with its
  relative references moved to the cell (they were read without a formula before).
- `XlsxEditor` (`OmniEurope.Documents.Excel.Editing`): opens an `.xlsx` and edits cells in place.
  `XlsxEditableSheet.SetValue` (number, text, boolean, date, empty) and `SetFormula` change one cell of the
  worksheet part; every other part (charts, pictures, conditional formats, validations, comments, tables, pivot
  caches) is saved byte for byte. A new cell takes the format of its row or column; text is written inline;
  Excel recalculates on opening (`fullCalcOnLoad`), and the calculation chain is dropped when a formula cell
  changes. `GetValue` and `GetFormula` read what the file holds. Cells heading a shared formula, inside an
  array formula or in a table header are refused with `NotSupportedException`.
- `WordEditableParagraph.Location` (`WordParagraphLocation`, `WordPathStep`, `WordPartKind`): where a paragraph of
  `WordEditor.Paragraphs()` sits: its part and kind, the relationship id of a header or footer, the id of a note or
  comment (separator and continuation notes flagged), and the block path down to it (blocks, table rows and cells,
  content controls, custom XML, text boxes; row and cell wrappers are transparent, alternate-content fallbacks are
  left out). `WordEditor.FindParagraph(WordParagraphLocation)` finds it again.
- `WordEditableParagraph.Runs()` (`WordEditableRun`, `WordRunKind`): the paragraph's own runs in order (not those of
  its text boxes, not deleted ones), each with its kind (text, field, note reference, drawing, symbol, page break,
  other), its text, its direct formatting and the formatting it shows; `ResolveProperties()` and
  `ResolveRunProperties()` give the paragraph's resolved formatting.
- `WordEditableParagraph.SetContent` (`WordContentPiece`, `WordTextPiece`, `WordKeptRun`): rewrites the paragraph's
  runs from new text pieces and kept runs (a kept run of a field keeps the whole field; runs that are not text and
  that no piece names follow the new content), the new text in the format of the first text run with each piece's
  format on top, optionally in a language; nothing changes when the content is already the one asked.
- `PdfLayoutAnalyzer.Lines(PdfPage)`: the line segments of a page, each text direction read along its own baselines
  (lines top to bottom, segments left to right), so a table turned on the page is read row after row.
- `PdfCanvas.DrawRotatedText`: one line of text turned by any angle counter-clockwise around the start of its
  baseline (90 reads from bottom to top, 270 from top to bottom), with colour and character spacing.
- Word, Excel, PDF, Markdown, CSV and HTML reading, writing and conversion, with the .NET base class
  library only.
- Word to HTML (`WordToHtml.Convert`): one standalone page with each section at its page width and margins,
  the first section's default header and footer as running blocks, resolved paragraph and run formatting,
  lists with their computed labels, tables with spans and vertical merges, footnotes then endnotes linked
  both ways, pictures as `data:` URIs (TIFF and EMF turned into PNG), text boxes as blocks, safe links only
  (`http`, `https`, `mailto`, internal anchors) and tracked changes accepted or marked. Every paragraph read
  from a package carries `data-address`, the address `WordEditor` gives it; `HighlightAddress` marks one.
  Document text is always encoded; what the page approximates is listed in its gaps.
- `WordParagraph.SourceAddress`: the `WordEditor` address of a paragraph read from a package.
- `WordPageSetup.FootnoteNumbering` (`WordNoteNumbering`): a section's own footnote number style, first
  number and restart rule (`w:sectPr/w:footnotePr`), read and written.
- `ExcelPdfOptions.MaxCells`: the most cells Excel to PDF prints, empty cells of the used ranges included
  (250,000 by default); a larger workbook, such as a sheet holding only `A1` and `XFD1048576`, throws
  `DocumentFormatException` instead of exhausting memory.
- `XlsxCsvConverter.WriteCsv` and `ToCsv` take `maxCells` (100,000,000 by default): a used range holding more
  cells, empty ones included, throws `DocumentFormatException` before anything is written.

### Changed

- The .NET SDK required is 10.0.401 or later (`global.json` sets it as the minimum and rolls forward to the latest
  feature band installed); the test packages are `xunit.v3` 4.0.2 and `Microsoft.Testing.Extensions.TrxReport` 2.5.1.
- A Word document whose theme part cannot be read now loads without theme colours and fonts, the gap "unreadable
  theme skipped" listed in `WordDocument.Gaps`, instead of failing with `DocumentFormatException`.

- Word to PDF measured against Word: a tab no longer makes its line taller (a table of contents entry keeps its own
  line height when its tab is set in a larger size), and a line holding nothing but a page or column break, or the
  empty paragraph ending a section before a new page, stays at the end of the page it ends instead of opening a
  page of its own.

- Word to PDF draws Symbol and Wingdings text closer to Word. Symbol text (runs, symbols and list labels in the
  Symbol font) is still drawn with Liberation Sans look-alikes but each character advances by the Symbol font's
  own width, read from Adobe's Core 14 metrics file `Symbol.afm` (shipped unmodified with its licence
  `MustRead.html`, packed under `fonts/adobe/`): a Symbol bullet is 0.46 em wide. Wingdings and Webdings text is
  drawn with the bundled Noto Sans Symbols 2 (SIL OFL 1.1, Liberation Sans for a character it lacks) and keeps the
  line height of Liberation Sans, the Noto line (1.7 em) being much taller. `FontLibrary` resolves
  `Noto Sans Symbols 2` in every style to its regular face. Unchanged: the Wingdings table keeps its 21 look-alikes
  (an unknown code is still drawn as a bullet) and the line height of Symbol text is that of Liberation Sans.

- Word to PDF lays lines out as Word does: a single line holds the font's external leading (its hhea line gap beyond
  the Windows ascent and descent) above its text; the extra space of a multiple line spacing goes below the text;
  after a page or column break the paragraph mark starts a line of its own; a paragraph opening with a page or
  column break keeps its first-line indent for what follows the break, and its space before on the page it opens.
- Word to PDF: between two paragraphs the larger of the space after and the space before is kept, not their sum, as
  Word does; the full space before stays at the top of a page or column a hard break opens.
- Reading a Word: a VML shape or picture positioned absolutely (CSS `position:absolute`) floats like an anchored
  drawing: its margins place it from the column, margin, page or character and the paragraph, margin, page or line
  (`mso-position-*-relative`), with its `w10:wrap` and a negative z-index behind the text; Word to PDF no longer lays
  it out in the flow of the text.
- Reading a Word: section properties without a page size or margins mean US Letter with one inch margins, and a
  styles part without document defaults (or no styles part) sets paragraphs 8 pt apart at 1.15 lines, as Word does.
- Word to PDF: footnote numbers restart at each page or each section as the document settings or the
  section ask, with the section's number style and first number, in the reference and in the note; the gap
  "footnote numbering restarts are not applied" is gone. Numbers restarting at each page are fixed by laying
  the document out again until no note changes page.
- Excel to PDF: text that does not wrap stays on one line and runs on into empty neighbouring cells (a fill
  or a border does not stop it, and no grid line is drawn under it); it is clipped at the first cell holding
  a value or a formula, and wraps in its cell when it would pass the edge of the printed range. Numbers
  never wrap: a column holds as many digits as its width in characters, beyond which a General number is
  shortened and any other number is filled with `#`.
- Word to PDF: table rows paint every cell fill first, then the contents, then the borders, so content
  running over a neighbouring cell stays visible and borders are never covered by a fill.
- CI: a test run now fails when it executes no test, or when a test errors, times out or is aborted.
- CCITT Group 4 (and two-dimensional Group 3) decoding finds the reference changes in one pass per row: very wide
  rows no longer take a time growing with the square of their changes.

### Fixed

- `PdfRedactor.Redact` throws `PdfRedactionException` when text on a page that has redaction areas (or in a form
  drawn there) is shown with a font that cannot be resolved (no `Tf` before it, or a `Tf` naming a font missing from
  the resources in force): where its glyphs lie cannot be computed, and the text used to be kept silently under the
  area, giving a falsely redacted document. No document is produced.
- Excel formula engine: a formula nested more than 256 levels (parentheses, function calls, unary and percent signs,
  right operands) or needing more than 1,048,576 cells in one matrix (one whole column) or 8,388,608 across one
  formula (eight times that, about 268 MB) is no longer parsed or evaluated: it is not calculated, keeps its stored
  value and is listed in `XlsxRecalculation.Unsupported`, instead of a stack overflow ending the process or an
  unbounded allocation. Chains of operators leaning to the left (`1+1+1+...`) are evaluated in a loop and do not nest.
- PDF stream filters: the decoded size ceiling (512 MiB) is checked before every append in RunLengthDecode, ASCII85
  (the `z` shortcut included), ASCIIHexDecode, FlateDecode and LZWDecode, and on the output of each stage of a filter
  chain, so a small stream can no longer expand past it before it is refused.
- `PdfRedactor.Redact` and form XObjects: a form starts from the text state in force at its `Do` (font, size,
  spacing, scale, leading, rise), so text it shows without its own `Tf` is redacted instead of refused; a form with
  its own `/Resources` stays self-contained (ISO 32000-2 §8.10.2): a `Tf` naming a font missing there is still
  refused, as is text with no font in force at the `Do`; a form without `/Resources` takes the page's. The rewritten
  form now keeps only the XObjects it draws: it used to carry the page's resources, whose entries still
  pointed at the original, unredacted form, leaving the redacted text in the file.
- CCITT fax images: rows times columns are checked against the pixel limit before the output is allocated
  (`InvalidDataException`, the image decodes to nothing in a PDF), and rows read from the data without a declared
  count stop at that limit, instead of an overflow or an exhaustion of memory on a forged `/Rows`. Rows are painted
  into the output as they are read (only the row above is kept), and the output is held to `RasterImage.MaxPixels / 8`
  bytes, so very narrow images (one column, millions of rows) are bounded too.
- `PdfRedactor.Redact`: a tiling pattern whose cell shows text or images, painted (filled, stroked, or inherited by
  a form) under an area, is removed from the redacted page's resources with the gap "tiling patterns showing text or
  images under an area removed whole"; its text used to stay in the file under the painted-over area. The same holds
  for a pattern painting glyphs removed under an area (fill or stroke, by text render mode) and for an image mask
  painted with a pattern under an area. Vector-only patterns and patterns painted elsewhere are kept.
- `PdfRedactor.Redact`: a Type 3 glyph is boxed by the font's `FontBBox` through its `FontMatrix` instead of a
  default ascent and descent, so ink drawn above or below that default is no longer missed; with an unknown
  `FontBBox` (absent or empty) the glyph is taken to reach one font size around its origin. The box each glyph
  procedure declares with `d1` widens that box, so a too small `FontBBox` no longer lets a glyph drawn outside it
  escape an area.
- `PdfRedactor.Redact`: the line width (`LW`) and miter limit (`ML`) set by an ExtGState (`gs`) now count in the reach
  of a stroke painted with a tiling pattern, so a wide stroke just outside an area that reaches it removes the pattern.
- Word to PDF: a shape in front of the text anchored inside a text box is drawn within the box's clip, instead of
  being painted after the page body over everything around the box.
- `CsvReader.Open` and `OpenAsync`: a header that cannot be read no longer leaves the stream or text reader
  the reader owns open (and its file locked); with `leaveOpen` it stays open as asked.
- `TextValueParser.TryParseDuration` returns false instead of throwing for a duration past what `TimeSpan`
  holds (`decimal.MaxValue` hours, `2147483647:00`).
- Excel dates: the last day is 31 December 9999 in each date system (serial 2958465 from 1900, 2957003 from
  1904); a date-formatted number past it shows `########` and is read as a number instead of throwing.
- `PdfFlowLayout`: adding content or a page after `Finish` throws `InvalidOperationException`, as documented,
  instead of giving a page without its footer.
- EMF pictures: the isotropic (7) and anisotropic (8) map modes were swapped; isotropic keeps the aspect ratio
  with the smaller scale, anisotropic scales each axis on its own.
- CFF glyphs: a first stem operator with an even number of operands no longer loses its first operand as a
  width, so the hint mask that follows skips the right number of bytes.
- PDF text extraction: the horizontal scale (`Tz`) is applied once to `PdfLetter.Width`, which is again the
  distance to the next letter.
- JPEG: a component whose sampling factor does not divide the largest one (2 for 3) takes, for each pixel, the
  sample covering it instead of a repeated edge.
- `PdfStamper`: a page whose `Contents` refers to an array of streams keeps its content after stamping.
- `WordEditor.Append`: styles and lists used only by a copied header or footer move with it.
- `WordEditor.ReplaceText`: a match no longer spans a tab, a break, a hyphen character, a field or a note
  reference.
- Word writing: one `WordHeaderFooter` used as both header and footer gives a header part and a footer part,
  and a `WordHyperlink` in a field result is written (as its runs when the field is a tracked change).
- Forged files no longer hang, exhaust memory or overflow the stack; each is read for what it really holds or
  refused with a documented exception. EMF point and polygon counts and bitmap offsets are bounded by their
  record. `CsvReaderOptions.MaxRecordLength` counts delimiters, so a record of delimiters alone is bounded too.
  PDF: predictor rows are computed in 64 bits (1, 2, 4, 8 or 16 bits, at most 32 colours), an object stream's
  `/N` is bounded by its header, a cross-reference stream with empty or oversized `/W` widths is rebuilt from the
  objects, a sampled function larger than its stream is not read, Type 1 subroutine numbers past 65,535 are
  skipped, and CMap code spaces outside one to four bytes are ignored. TrueType `cmap` segments and groups stop
  once the code space is covered. Markdown containers nest at most 128 deep (deeper markers are text). A Word
  part nesting elements deeper than 256 levels throws `DocumentFormatException`. A GIF frame larger than
  `RasterImage.MaxPixels` is refused before its pixels are allocated.
- PDF word extraction: a space alone whose advance runs under the next letters (a space ending a table cell, the
  next cell starting before its advance is over) ends its word again (`Sites Ports`, not `SitesPorts`); only a
  blank lying over visible letters and touching another blank (a row of spaces printed under the text) is left out.
- PDF word extraction (`PdfLayoutAnalyzer.Words`, `Lines`, `AnalyzePage`, `PdfPage.Text`): a row of spaces printed
  under the text (a blank lying for more than half its advance over visible letters) no longer splits every
  letter into a word of its own (`Official Journal`, not `O f f i c i a l J o u r n a l`). Letter-spaced
  (tracked) text is split into words against its own spacing: in a run of a line with at least three gaps
  between visible letters, when the median gap is wider than a word gap but at most three quarters of the size,
  and two thirds of the gaps lie within a tenth of the size of it, that gap is the run's tracking and is taken off
  every gap of the run before it is judged; a spaced-out title is one word, normal text and short words with a
  normal space are unchanged, and a space glyph still ends a word.
- PDF text drawn at an angle (a page or a table turned by 90 degrees, a vertical column heading, text read
  downwards) is grouped by direction first: `PdfPage.Text` reads each direction along its own baselines
  (directions in the order they are first drawn) instead of one letter per line mixed with the horizontal text.
  The layout analysis builds the blocks of each direction along it (the lines of a turned paragraph are one
  block), reads all blocks in the frame of the direction carrying the most letters, and judges running heads,
  footers and page numbers in the frame of each block's own direction, so the column of a turned table standing
  along the bottom edge of the page is no longer taken for page numbers.
- PDF layout analysis: a superscript or subscript (a smaller run raised or lowered against the text, such as a
  footnote reference) stays on the line of its text, in its reading order, instead of becoming a line or block of
  its own, and is a word of its own instead of being glued to the word before it (`assessed` and `1`, not
  `assessed1`). A word also ends where the baseline shifts by more than 15 % of the larger size (5 % when the size
  changes too). Small capitals (a full-size capital followed by smaller ones on the same baseline) stay one word,
  even beside a column whose baseline is slightly higher. Two lines printed over each other on nearly the same
  baseline stay two lines instead of interleaving their letters, and a stray blank drawn on a baseline of its own
  no longer splits a word. The gap that ends a word or a line segment is measured against the smaller of the two
  letters' sizes. `PdfPage.Text` groups its lines the same way: a footnote reference stays on its line, set off by
  spaces, and two baselines further apart than a third of the smaller size (a third of the larger one before), or
  printed over each other, are no longer merged into one line.
- `PdfTextLine.Baseline` is the baseline of the line's main text (the y shared by most letters, weighted by their
  size) instead of the y of its first letter, so a footnote number raised at the start of a line does not move it.
- TIFF: a tile or strip size of zero is refused with `InvalidDataException`.
- PDF compression: images made transparent by a `/Mask` (colour key or explicit mask) are kept as they are
  instead of being re-encoded without their transparency.
