# Changelog

All notable changes to Hypapdf are recorded here.

## 0.4.0 (unreleased)

### Added

- Files attached to pages: `PdfPage.GetFileAttachments()` reads file attachment annotations (`/Subtype
  /FileAttachment`) as `PdfFileAttachment` with the page number, the annotation rectangle (`Bounds`), its text
  (`Contents`) and the attached file as `PdfEmbeddedFile`, so file name, MIME type, metadata and `GetData()` work as for
  document-level embedded files. Annotations that only refer to an external file are skipped. Over the pdf.js test
  suite, Hypapdf now finds every embedded file that Poppler's `pdfdetach` lists.
- `hypapdf-cli attachments` also lists and extracts the files attached to pages, with `page <n>` in the last column.
- Chinese, Japanese and Korean text from composite fonts without a ToUnicode map: the CIDs of the Adobe-Japan1,
  Adobe-GB1, Adobe-CNS1, Adobe-Korea1 and Adobe-KR collections map to Unicode through Adobe's ToUnicode mapping
  resources (`mapping-resources-pdf`, BSD-3-Clause), where the font has no embedded TrueType cmap that maps the
  glyph. Before, only the ASCII range was mapped. Variation selectors are dropped. The tables add 97 KiB to the
  assembly. A collection's table is decoded on its first use (under 1 ms once warm, 0.2 to 0.4 MiB), so documents
  without such fonts don't load any.
- Composite fonts with the predefined JIS CMaps `H` and `V` decode their two-byte codes as JIS X 0208.
- Simple fonts with an embedded CFF program (`/FontFile3` with `/Subtype /Type1C` or `/OpenType`) use the font's
  built-in encoding when the font dictionary names no base encoding, as Poppler does: custom CFF encodings (formats 0
  and 1, with supplements), the Expert encoding, and glyph names from the charset and the String INDEX.
  `Differences` still apply on top.
- Reading order of tagged PDFs: the new `PdfTextLayout.StructureOrder` follows the structure tree in `ExtractText`
  and `GetTextBlocks`. Each paragraph, heading, list item or table cell becomes one or more blocks in tree order, so
  tables are read row by row and forms in the author's order. Marked content is matched through MCIDs in the page
  content, MCR dictionaries, Form XObjects (`/Stm`) and role maps; text the tree does not refer to is placed by
  position. Untagged documents, documents whose tags are marked as suspect, and pages where less than half of the text
  is tagged are laid out as in `ReadingOrder`. The tree is read once per document with a depth limit, a visited set and
  a budget of one million entries, so hostile trees stay linear. On tagged documents it costs 1.4 to 1.6 times
  `ReadingOrder`. `ContentOrder` and `ReadingOrder` give the same output as before.
- `PdfTextOptions.IncludeArtifacts` (default true) leaves out text marked as an artifact, such as running headers,
  footers and page numbers, in content order, words and reading order.
- `PdfDocument.IsTagged` tells whether a document has a structure tree.
- Developer CLI: `text` and `corpus` take `--layout`, `--structure` and `--no-artifacts`; `corpus` marks tagged files
  and `info` shows tagging; `time` measures reading order and, for tagged files, structure order.

### Fixed

- A Type 0 font with an empty `/DescendantFonts` array threw an `IndexOutOfRangeException` instead of falling back.
  `PdfArray.Get` now returns `PdfNull` for an index outside the array, so short arrays in damaged files read as missing
  entries everywhere (`/ID`, `/DecodeParms`, colour spaces, form options, destinations). Found by fuzzing the tagged
  files of the pdf.js test suite.

### Changed

- Text quality: over the 727 files of the pdf.js test suite that `pdftotext -raw` extracts text from, the word-level
  F1 against it rises from 0.9371 to 0.9378; 11 files improve and none gets worse.

## 0.3.1 (2026-12-02)

### Changed

- `PdfImage.ToPng` is about three times faster on large images and allocates 1.05 times the image's sample size instead
  of 3.1 times: the five 5950x8420 RGB images of a Mustang test file convert in 0.9 to 1.1 s instead of 3.2 s (medians
  of two series of three runs, Apple M1 Max, .NET 10). Raw images are decoded into one array of the size their
  dictionary gives, PNG predictors are undone in place and faster, and rows are written to the PNG without copying them.
  The PNG output is unchanged.
- `ToPng` returns null before decoding when it cannot convert an image (over 64 megapixels, an unsupported colour
  space or bit depth); before, it decoded the image first.
- Flate streams whose output fits the buffer exactly no longer double the buffer before finishing.

## 0.3.0 (2026-12-02)

### Added

- Embedded files: `PdfDocument.EmbeddedFiles` and `GetEmbeddedFile(name)` read the `/EmbeddedFiles` name tree and the
  catalog's associated files (`/AF`, PDF/A-3) as `PdfEmbeddedFile` with file name, description, MIME type,
  relationship (`PdfFileRelationship`), size, dates, checksum and `GetData()`. This reads the invoice XML of ZUGFeRD,
  Factur-X and XRechnung PDFs. File names are returned without a directory part.
- `PdfDocument.ElectronicInvoice` finds the invoice XML of a hybrid PDF invoice through its XMP declaration
  (`fx:DocumentFileName`, and the ZUGFeRD 1.0 and 2.0 equivalents) and reports the standard (`PdfInvoiceStandard`),
  profile (`ConformanceLevel`), version and document type. Without a declaration it falls back to the usual file
  names (factur-x.xml, zugferd-invoice.xml, ZUGFeRD-invoice.xml, xrechnung.xml). Damaged metadata is ignored.
- Encrypted embedded files honour the `/EFF` crypt filter. Attachments encrypted with a password that a document with
  unencrypted pages does not need raise `PdfEncryptedException` from `GetData()` instead of returning ciphertext.
- Developer CLI: `attachments <file|dir> [--extract <dir>]`, and `info` shows the invoice; the fuzz command also reads
  embedded files and the invoice declaration.

### Changed

- The README lists every public type and member, the developer CLI commands are documented, and the package
  description names all features. The package's project URL (its homepage on nuget.org) is now
  https://hypapdf.libs.vensas.de.

### Fixed

- An AES-encrypted Flate stream whose padding is damaged no longer throws `CryptographicException`; it is decrypted
  without removing the padding, as other AES streams already were.

## 0.2.0 (2026-12-02)

### Added

- `PdfDocument.DeclaredPageCount`: the page count from the page tree's `/Count`, read without walking the tree (null
  if missing or implausible). `PageCount` still walks the tree and always matches `Pages`.

### Changed

- Lower memory use. Opening the benchmark corpus allocates 6 MiB instead of 31 MiB, and extracting its text 27 MiB
  instead of 76 MiB. Peak memory for the text run falls from 132 to 100 MiB on macOS and from 110 to 93 MiB on
  Linux arm64. Cross-reference entries take 8 bytes instead of 24, the
  table is sized from the trailer's `/Size` (capped by the file length) instead of grown and copied, and classic tables
  are read without buffering their rows.
- Text extraction reuses its interpreter, operand buffers and duplicate-glyph buffer per thread, decodes escaped
  literal strings without allocating, and decodes font programs and CMaps into pooled buffers.
- Reading cross-reference tables in the standard 20-byte row form is faster.
- Annotations read during text extraction are no longer kept in the object cache (their appearance streams still
  are), which lowers the memory held by documents with many links: IRS Publication 17 keeps 5 MiB instead of 12 MiB
  after extracting its text.
- RC4-encrypted documents no longer load the platform cryptography stack (OpenSSL on Linux, about 6 MiB): MD5 for
  the key derivation is implemented in the library. AES still uses `System.Security.Cryptography`.

## 0.1.0 (2026-12-02)

First version.

### Added

- `PdfDocument.OpenAsync` from a file path or a `Stream`, and `PdfDocument.Open` from a byte array,
  `ReadOnlyMemory<byte>` or a `Stream`. The file is
  held in memory and parsed lazily; all members are thread-safe.
- File structure: classic cross-reference tables, cross-reference streams (with PNG predictors), hybrid files,
  incremental updates, object streams, junk before the header, wrong stream lengths, and a one-time repair scan for
  damaged or missing cross-reference data (`PdfDocument.WasRepaired`).
- Object model: `PdfDictionary`, `PdfArray`, `PdfStream`, `PdfName`, `PdfString` (PDFDocEncoding, UTF-16BE, UTF-8),
  `PdfInteger`, `PdfReal`, `PdfBoolean`, `PdfNull`, `PdfReference`; `PdfDocument.GetObject`, `Resolve`, `Catalog`,
  `Trailer`.
- Filters: FlateDecode (lenient about headers, checksums and truncation), LZWDecode, ASCII85Decode,
  ASCIIHexDecode, RunLengthDecode, PNG and TIFF predictors; image filters are left encoded.
- Encryption: the standard security handler with RC4 (40 to 128 bit), AES-128 and AES-256 (revisions 2 to 6),
  crypt filters, user and owner passwords (`PdfReadOptions.Password`), `PdfDocument.IsEncrypted` and `Permissions`.
- Pages: page tree with inherited resources, media box, crop box and rotation; `PdfPage.GetContentData`.
- Metadata: `PdfDocument.Info` (title, author, subject, keywords, creator, producer, dates), `XmpMetadata`,
  `Version`.
- Text extraction: `PdfPage.ExtractText`, `PdfDocument.ExtractText` (optionally in parallel) and
  `PdfPage.GetLetters` with glyph positions. Fonts: simple fonts with standard encodings and Differences, the Adobe
  Glyph List, built-in Type 1 encodings, Type 3 fonts, standard 14 font metrics, composite fonts with ToUnicode,
  embedded and predefined CMaps (Identity, UCS-2/UTF-16, Shift JIS, EUC, GBK, Big Five, UHC), embedded TrueType
  cmap and post tables, vertical writing. Form XObjects, annotation appearances (`PdfTextOptions.IncludeAnnotations`),
  duplicate glyphs from fake bold and Latin ligatures are handled.
- Layout: `PdfPage.GetWords` (words with bounding boxes, font, size and rotation), `PdfPage.GetTextBlocks`
  (`PdfTextBlock` and `PdfTextLine` in reading order) and `PdfTextOptions.Layout = PdfTextLayout.ReadingOrder` for
  multi-column text. Font ascent and descent come from the font descriptor.
- Forms: `PdfDocument.FormFields` reads the AcroForm field tree (`PdfFormField`, `PdfFormFieldType`, `PdfFormOption`,
  `PdfFormWidget`): full names, types, values and defaults, options, flags, tooltips and widget pages and rectangles.
- Images: `PdfPage.GetImages` lists image XObjects, inline images and images in annotation appearances as `PdfImage`
  (size, colour space, bits per component, `PdfImageFormat`, bounds on the page), with `GetEncodedData` (JPEG and
  JPEG 2000 as stored) and `ToPng` for raw images in gray, RGB, CMYK, indexed and ICC-based spaces and image masks.
- Navigation: `PdfDocument.Outlines` (bookmark tree of `PdfOutlineItem`) and `PdfPage.GetLinks` (`PdfLink`), with
  `PdfDestination` targets resolved from explicit and named destinations and GoTo, GoToR, Launch and URI actions.
- Limits for untrusted input: `PdfReadOptions.MaxDecodedStreamBytes`, `MaxObjects` and `MaxFormDepth`; errors are
  reported as `PdfFormatException` and `PdfEncryptedException`.
- Benchmarks against PdfPig, PDFium (PDFiumCore and Docnet.Core), iText, MuPDF.NET and PDFsharp on macOS and in a
  Linux container, a developer CLI with corpus and fuzz commands, and
  test data generated with ReportLab, pypdf and fontTools.
