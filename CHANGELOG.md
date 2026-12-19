# Changelog

Notable changes to this project are documented here, following the Keep a Changelog format.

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
