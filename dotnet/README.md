# Hypapdf for .NET

**A fast, dependency-free PDF reader for .NET.** Opens PDFs, exposes their structure and metadata, decodes streams
and extracts text with glyph positions. Text extraction is 5 to 35 times faster than every other open-source .NET
option measured, native PDFium and MuPDF included. Safe for untrusted input, and thread-safe so pages can be read in
parallel.

![.NET 8 | 9 | 10 | 11](https://img.shields.io/badge/.NET-8_%7C_9_%7C_10_%7C_11-512bd4?style=flat-square)
[![License: Apache 2.0](https://img.shields.io/badge/license-Apache_2.0-22c55e?style=flat-square)](../LICENSE)

Hypapdf is a sibling of [Hypaxel](https://github.com/vensas/hypaxel), the streaming XLSX library, and follows the
same rules: no runtime dependencies, reproducible benchmarks against the libraries you would otherwise use, and
input treated as hostile.

## When to use it

- Index or search PDFs (document stores, RAG pipelines, e-discovery): extract the text of many documents quickly.
- Read invoices, forms and reports in a web service: text, filled-in form fields, metadata, page geometry, and the
  XML of ZUGFeRD, Factur-X and XRechnung invoices embedded in the PDF.
- Inspect PDFs: page count, version, encryption, the raw object model and decoded streams.

Hypapdf reads; it does not render, edit or write PDFs, and it does not run OCR on scanned pages.

## Install

```bash
dotnet add package Hypapdf
```

Targets .NET 8, 9, 10 and 11. No other packages are needed.

## Quick look

```csharp
using Hypapdf;

using var pdf = await PdfDocument.OpenAsync("report.pdf"); // or Open(byte[] | ReadOnlyMemory<byte> | Stream)
Console.WriteLine($"{pdf.PageCount} pages, PDF {pdf.Version}, title: {pdf.Info.Title}");

foreach (var page in pdf.Pages)
{
    Console.WriteLine(page.ExtractText());
}

// All pages at once, on every processor; pages are separated by form feeds.
string all = pdf.ExtractText(new PdfTextOptions { MaxDegreeOfParallelism = 0 });

// Reading order: block by block, column by column. StructureOrder follows the structure tree of tagged PDFs instead.
string ordered = pdf.Pages[0].ExtractText(new PdfTextOptions { Layout = PdfTextLayout.ReadingOrder });
string authored = pdf.Pages[0].ExtractText(new PdfTextOptions { Layout = PdfTextLayout.StructureOrder });
foreach (var block in pdf.Pages[0].GetTextBlocks())
{
    Console.WriteLine($"{block.Bounds}: {block.Text}");          // block.Lines[i].Words[j].Bounds, FontName, ...
}

// Form fields: names, types, values, options and the pages they are on.
foreach (var field in pdf.FormFields)
{
    Console.WriteLine($"{field.FullName} ({field.Type}, page {field.PageNumber}) = {field.Value}");
}

// Images: JPEG and JPEG 2000 bytes as stored, other images as PNG.
foreach (var image in pdf.Pages[0].GetImages())
{
    var bytes = image.Format == PdfImageFormat.Raw ? image.ToPng() : image.GetEncodedData();
    if (bytes is not null) File.WriteAllBytes($"image-{image.Name}{image.FileExtension}", bytes);
}

// Bookmarks and links.
foreach (var item in pdf.Outlines)
{
    Console.WriteLine($"{item.Title} -> page {item.PageNumber}");      // item.Children, item.Uri, item.Destination
}

foreach (var link in pdf.Pages[0].GetLinks())
{
    Console.WriteLine($"{link.Bounds}: {link.Uri ?? $"page {link.PageNumber}"}");
}

// The XML of a ZUGFeRD, Factur-X or XRechnung invoice, found through the XMP declaration (fx:DocumentFileName).
if (pdf.ElectronicInvoice is { File: { } invoiceFile } invoice)
{
    Console.WriteLine($"{invoice.Standard} {invoice.ConformanceLevel}"); // FacturX EN 16931
    byte[] xml = invoiceFile.GetData();
}

// Embedded files.
foreach (var file in pdf.EmbeddedFiles)
{
    Console.WriteLine($"{file.FileName} ({file.MimeType}, {file.Relationship}): {file.GetData().Length} bytes");
}

// Files attached to a page (file attachment annotations), with their position.
foreach (var attachment in pdf.Pages[0].GetFileAttachments())
{
    Console.WriteLine($"{attachment.File.FileName} on page {attachment.PageNumber} at {attachment.Bounds}: {attachment.Contents}");
}

// Glyphs with their positions in user space (points, origin bottom left).
foreach (var letter in pdf.Pages[0].GetLetters())
{
    Console.WriteLine($"{letter.Value} at ({letter.X:F1}, {letter.Y:F1}) size {letter.FontSize:F1} {letter.FontName}");
}
```

Encrypted documents open with the empty password, or with `new PdfReadOptions { Password = "..." }` (user or owner
password). In ASP.NET Core, read an upload with `await PdfDocument.OpenAsync(request.Body)`.

## Features

| Area | Supported |
| --- | --- |
| File structure | Cross-reference tables and streams, hybrid files, incremental updates, object streams, linearized files, junk before the header, wrong `/Length` values; damaged or missing cross-reference data is rebuilt by scanning the file (`WasRepaired`) |
| Filters | FlateDecode (tolerates missing headers, bad checksums and truncation), LZWDecode, ASCII85Decode, ASCIIHexDecode, RunLengthDecode, PNG and TIFF predictors; image filters (DCT, JPX, JBIG2, CCITT) are left encoded |
| Encryption | Standard security handler: RC4 40–128 bit, AES-128, AES-256 (revisions 2–6), crypt filters, user and owner passwords, permissions |
| Pages | Page tree with inherited resources, media box, crop box and rotation; decoded content streams |
| Metadata | Document information (title, author, subject, keywords, creator, producer, dates), XMP, header and catalog version, declared page count |
| Layout | Words, lines and blocks with bounding boxes, font and rotation; reading order across columns (recursive XY cut on blocks), text in other directions laid out in its own frame; tagged PDFs read in the order of their structure tree (`StructureOrder`) (marked content, MCR and Form XObject references, role maps), with artifacts such as running headers optionally left out |
| Text | Content order with spaces and line breaks from glyph positions; simple fonts (standard encodings, Differences, Adobe Glyph List, built-in encodings of Type 1 and CFF programs, Type 3), composite fonts (ToUnicode, embedded and predefined CMaps including Shift JIS, EUC, JIS, GBK, Big Five and UHC, embedded TrueType cmap and post tables, the CID-to-Unicode tables of the Adobe-Japan1, GB1, CNS1, Korea1 and KR collections), vertical writing, Form XObjects, annotation appearances such as filled-in form fields, fake-bold duplicates removed, Latin ligatures expanded |
| Images | Image XObjects (also inside Form XObjects and annotation appearances) and inline images, with the rectangle each covers on the page, size, colour space, bits per component and format; JPEG and JPEG 2000 data as stored; raw images in gray, RGB, CMYK, indexed and ICC-based spaces and image masks converted to PNG |
| Navigation | Bookmarks (outline tree) and link annotations with explicit and named destinations (name tree and old-style /Dests), GoTo, GoToR, Launch and URI actions, fit types and coordinates |
| Embedded files | The /EmbeddedFiles name tree, the catalog's associated files (/AF, PDF/A-3) and files attached to pages (file attachment annotations, with page and rectangle), with file name, description, MIME type, relationship (/AFRelationship), size, dates and checksum; contents decrypted (including the /EFF crypt filter) and decoded. ZUGFeRD 1.0 and 2.0, Factur-X and XRechnung invoices: standard, profile (conformance level), version and file name from the XMP declaration, with the usual file names as fallback |
| Forms | AcroForm fields with inherited attributes: text, check box, radio group, push button, combo box, list box (multi-select) and signature; full names, values and defaults, options with export values and display texts, flags, tooltips, and each widget's page and rectangle. XFA-only forms are not read |
| Object model | Dictionaries, arrays, streams, names, strings (PDFDocEncoding, UTF-16, UTF-8), numbers, references; `GetObject`, `Resolve`, `Catalog`, `Trailer` |

## API

Everything is in the `Hypapdf` namespace. Every public type and member is listed here; the XML documentation in the
package has the details.

### Opening a document

| Member | Description |
| --- | --- |
| `PdfDocument.OpenAsync(string path \| Stream, PdfReadOptions?, CancellationToken)` | Reads a file or stream into memory asynchronously and opens it. A stream is not closed. |
| `PdfDocument.Open(byte[] \| ReadOnlyMemory<byte> \| Stream, PdfReadOptions?)` | Opens data already in memory (used in place, not copied) or reads a stream synchronously. Only the cross-reference data is read; everything else is parsed on first use. |
| `Dispose()` | Present for `using`; the document holds no unmanaged resources. |

`PdfReadOptions`: `Password` (user or owner password; null tries the empty one), `MaxDecodedStreamBytes` (256 MiB
per stream), `MaxObjects` (16 million), `MaxFormDepth` (32 levels of nested Form XObjects).

### Document

| Member | Description |
| --- | --- |
| `PageCount`, `Pages` | The pages in order (`PdfPage`), found by walking the page tree. |
| `DeclaredPageCount` | The page count the file declares (`/Count`), without walking the page tree; null if missing or implausible. A damaged file can declare a wrong count, so `PageCount` is the one that always matches `Pages`. |
| `Version`, `HeaderVersion` | The PDF version (the catalog's `/Version` if newer than the header), and the header's version. |
| `Info` | The document information dictionary (`PdfDocumentInfo`: `Title`, `Author`, `Subject`, `Keywords`, `Creator`, `Producer`, `CreationDate`, `ModificationDate`, `Dictionary`); `PdfDocumentInfo.ParseDate(string)` parses PDF date strings. |
| `XmpMetadata` | The raw XMP metadata stream of the catalog, or null. |
| `IsEncrypted`, `Permissions` | Whether the document is encrypted, and its user access permissions (`/P`; -1 when not encrypted). |
| `WasRepaired` | True if damaged cross-reference data was rebuilt by scanning the file. |
| `IsTagged` | True if the document is a tagged PDF (its catalog has a structure tree), which `StructureOrder` follows. |
| `ExtractText(PdfTextOptions?)` | The text of all pages, separated by `\f`, optionally in parallel. |
| `FormFields` | The interactive form; see [Forms](#forms). |
| `Outlines` | The bookmarks; see [Navigation](#navigation). |
| `EmbeddedFiles`, `GetEmbeddedFile(string)`, `ElectronicInvoice` | Attachments and e-invoices; see [Embedded files and e-invoices](#embedded-files-and-e-invoices). |
| `Catalog`, `Trailer`, `GetObject(int)`, `Resolve(PdfObject)` | The object model; see [Object model](#object-model). |

### Pages

| Member | Description |
| --- | --- |
| `PdfPage.Number` | The 1-based page number. |
| `MediaBox`, `CropBox` | The media box (US Letter, `PdfRectangle.Letter`, if the page declares no valid one) and the crop box clipped to it. |
| `Rotation`, `Width`, `Height` | The clockwise rotation (0, 90, 180 or 270) and the displayed size in points (crop box, rotated). |
| `Resources`, `Dictionary` | The resource dictionary (inherited from the page tree) and the page dictionary. |
| `GetContentData()` | The decoded content stream bytes; several content streams are joined with a line feed. |

`PdfRectangle` (a struct in user space, points, origin bottom left): `Left`, `Bottom`, `Right`, `Top`, `Width`,
`Height`.

### Text and layout

| Member | Description |
| --- | --- |
| `PdfPage.ExtractText(PdfTextOptions?)` | The page text in content order, or in reading order with `Layout = ReadingOrder` or `StructureOrder`. |
| `PdfPage.GetLetters()` | Every glyph (`PdfLetter`: `Value`, `X`, `Y`, `EndX`, `EndY`, `Width`, `FontSize`, `FontName`). |
| `PdfPage.GetWords(PdfTextOptions?)` | The words in content order (`PdfWord`: `Text`, `Bounds`, `FontSize`, `FontName`, `Rotation`). |
| `PdfPage.GetTextBlocks(PdfTextOptions?)` | Blocks in reading order (`PdfTextBlock`: `Text`, `Bounds`, `Lines`), each with lines (`PdfTextLine`: `Text`, `Bounds`, `Words`). With `Layout = StructureOrder`, on a tagged page one or more blocks per paragraph, heading, list item or table cell in structure-tree order; text the tree does not refer to joins the tagged line it sits on or is placed by its height on the page. |

`PdfTextOptions`: `Layout` (`PdfTextLayout.ContentOrder`, the fastest; `ReadingOrder`, by position; or
`StructureOrder`, which follows the structure tree of tagged PDFs and lays out other pages as `ReadingOrder` does),
`MaxDegreeOfParallelism` (1; 0 = all processors), `IncludeAnnotations` (true), `WordGapRatio` (0.15 of the font size),
`LineGapRatio` (0.5), `RemoveDuplicateGlyphs` (true), `IncludeArtifacts` (true; false leaves out text marked as an
artifact, such as running headers, footers and page numbers, in every order).

`StructureOrder` uses the structure tree only where it is trustworthy: not when the catalog marks the tags as suspect
(`/MarkInfo /Suspects`), and not on pages where less than half of the text belongs to tagged content; those pages,
and every page of an untagged document, are laid out exactly as with `ReadingOrder`.

### Forms

| Member | Description |
| --- | --- |
| `PdfDocument.FormFields` | The terminal fields of the AcroForm in field-tree order (`PdfFormField`). |
| `FullName`, `Name`, `AlternateName` | The dotted full name, the field's own partial name, and the user-facing name (`/TU`, often a tooltip). |
| `Type` | `PdfFormFieldType`: `Text`, `CheckBox`, `RadioButton`, `PushButton`, `ComboBox`, `ListBox`, `Signature` or `Unknown`. |
| `Value`, `Values`, `DefaultValues`, `IsChecked` | The value as text, all values (several for multi-select list boxes), the defaults (`/DV`), and whether a check box or radio group is on. |
| `Options` | The options of a choice field or the export values of a radio group (`PdfFormOption`: `ExportValue`, `DisplayText`). |
| `Widgets`, `PageNumber` | Where the field appears (`PdfFormWidget`: `PageNumber`, `Bounds`, `ExportValue`), and the page of the first widget. |
| `Flags`, `IsReadOnly`, `IsRequired`, `IsMultiline`, `IsPassword`, `IsMultiSelect`, `MaxLength` | The field flags (`/Ff`) and what they mean, and the maximum length of a text field. |
| `Dictionary` | The field dictionary. |

### Images

| Member | Description |
| --- | --- |
| `PdfPage.GetImages(bool includeAnnotations = true)` | The images the page draws, in content order (`PdfImage`). |
| `Width`, `Height`, `BitsPerComponent`, `Components`, `ColorSpace` | The size in samples and the sample layout. |
| `Format`, `FileExtension` | How the samples are stored (`PdfImageFormat`: `Raw`, `Jpeg`, `Jpeg2000`, `Jbig2`, `CcittFax`) and the usual file extension. |
| `Bounds`, `Name`, `IsInline`, `IsMask`, `HasSoftMask`, `Stream` | The rectangle on the page, the resource name, inline image, stencil mask, soft mask, and the image stream. |
| `GetEncodedData()`, `ToPng()` | The bytes as stored (a complete JPEG or JPEG 2000 file for those formats), or a PNG for raw images and masks (null if the image cannot be converted). |

### Navigation

| Member | Description |
| --- | --- |
| `PdfDocument.Outlines` | The top-level bookmarks (`PdfOutlineItem`: `Title`, `IsOpen`, `Children`). |
| `PdfPage.GetLinks()` | The link annotations (`PdfLink`: `Bounds`). |
| `PageNumber`, `Destination`, `DestinationName`, `Uri`, `RemoteFile` | The target of a bookmark or link (`PdfNavigationTarget`): the page, the destination (`PdfDestination`: `PageNumber`, `Fit`, `Left`, `Top`, `Zoom`), the name of a named destination, a URL, or the file of a GoToR or Launch action. |

`PdfDestinationFit`: `Xyz`, `Fit`, `FitHorizontal`, `FitVertical`, `FitRectangle`, `FitBoundingBox`,
`FitBoundingBoxHorizontal`, `FitBoundingBoxVertical`, `Unknown`.

### Embedded files and e-invoices

| Member | Description |
| --- | --- |
| `PdfDocument.EmbeddedFiles` | The embedded files (`PdfEmbeddedFile`): the `/EmbeddedFiles` name tree in name order, then files only the catalog's `/AF` lists. |
| `PdfDocument.GetEmbeddedFile(string)` | The file whose `Name` or `FileName` matches, exactly first and then ignoring case; null if there is none. |
| `PdfPage.GetFileAttachments()` | The files attached to the page through file attachment annotations, in annotation order (`PdfFileAttachment`); annotations without an embedded file stream are skipped. `EmbeddedFiles` does not include them. |
| `PdfFileAttachment.PageNumber`, `Bounds`, `Contents`, `File`, `Dictionary` | The page, the annotation rectangle (`/Rect`), the annotation's text (`/Contents`), the attached file (`PdfEmbeddedFile`) and the annotation dictionary. |
| `Name`, `FileName` | The name-tree key (null for `/AF`-only and page-attached files), and the file name without any directory part. |
| `Description`, `MimeType` | The description (`/Desc`) and the MIME type (`/Subtype`), such as `text/xml`. |
| `Relationship`, `IsAssociatedWithDocument` | `PdfFileRelationship` (`/AFRelationship`: `Unspecified`, `Source`, `Data`, `Alternative`, `Supplement`, `EncryptedPayload`, `FormData`, `Schema`), and whether the catalog's `/AF` lists the file. |
| `Size`, `CreationDate`, `ModificationDate`, `Checksum` | What `/Params` declares; the checksum is not verified. |
| `GetData()`, `Stream`, `FileSpecification` | The contents, decrypted and decoded; the embedded file stream; the file specification dictionary. |
| `PdfDocument.ElectronicInvoice` | The invoice of a ZUGFeRD, Factur-X or XRechnung PDF (`PdfElectronicInvoice`), or null. |
| `Standard`, `IsDeclaredInMetadata` | `PdfInvoiceStandard` (`FacturX`, also used by ZUGFeRD 2.1+ and XRechnung; `Zugferd20`; `Zugferd1`; `Unknown` when the XMP declares none), and whether the XMP declares it. |
| `DocumentFileName`, `DocumentType`, `Version`, `ConformanceLevel` | What the XMP declares (`fx:DocumentFileName` and its siblings); `ConformanceLevel` is the profile, such as `EN 16931` or `XRECHNUNG`. |
| `File` | The embedded file with the invoice XML: the declared one, else the first with a usual name (`factur-x.xml`, `zugferd-invoice.xml`, `ZUGFeRD-invoice.xml`, `xrechnung.xml`). |

### Object model

| Member | Description |
| --- | --- |
| `PdfDocument.Catalog`, `Trailer` | The document catalog and the trailer (merged over incremental updates). |
| `PdfDocument.GetObject(int)`, `Resolve(PdfObject)` | An indirect object by number (null if missing), and a reference resolved (other objects unchanged). |
| `PdfObject` | The base class: `Kind` (`PdfObjectKind`: `Null`, `Boolean`, `Integer`, `Real`, `String`, `Name`, `Array`, `Dictionary`, `Stream`, `Reference`), `IsNumber`, `NumberValue`. |
| `PdfDictionary` | `Count`, `Keys`, `ContainsKey`; `GetRaw` (as stored) and the resolving getters `Get`, `GetDictionary`, `GetArray`, `GetStream`, `GetName`, `GetText`, `GetNumber`, `GetInteger`, `GetBoolean`; enumerable as key-value pairs. |
| `PdfArray` | `Count`, the indexer (as stored), `Get` (resolved; `PdfNull` outside the array), `GetNumber`, `ToNumbers`; enumerable. |
| `PdfStream` | `Dictionary`, `ObjectNumber`, `Generation`, `GetData()` (decrypted and decoded up to an image filter), `GetRawData()` (as stored). |
| `PdfString` | `Bytes` (decrypted), `Text` (PDFDocEncoding, UTF-16 or UTF-8), `IsHex`. |
| `PdfName` | `Value` (without the slash, escapes decoded); compared by value with `==`. Common names are static fields, such as `PdfName.Type`. |
| `PdfInteger`, `PdfReal`, `PdfBoolean`, `PdfNull`, `PdfReference` | `PdfInteger.Value` and `PdfInteger.Get(long)`, `PdfReal.Value`, `PdfBoolean.Value` with `True` and `False`, `PdfNull.Instance`, `PdfReference.ObjectNumber` and `Generation`. |

### Errors, threads and memory

Errors: `PdfException` is the base class. `PdfFormatException` is thrown when the input is not a PDF or is damaged
beyond repair (or a stream exceeds the decoding limit), `PdfEncryptedException` when a password is needed or wrong,
when the document uses a public-key security handler, or when embedded files need a password the document itself does
not. Malformed input is meant to surface only as these exceptions, never as a crash or a hang; mutation fuzzing over
the pdf.js test suite (50,000 damaged files so far) checks this.

**Threads.** `PdfDocument`, `PdfPage` and the object model are safe to use from several threads at once.
**Memory.** The file is held in memory (a `byte[]` you pass is used in place, not copied); decoded page content
is pooled and released after each page.

## Performance

Every open-source .NET library that can read PDF text was measured on the same files, each in its own process,
best of several passes, one document after another on one thread unless noted:

- **PdfPig** 0.1.16 (`ContentOrderTextExtractor`), managed
- **iText** 9.8.1 (`SimpleTextExtractionStrategy`, the content-order strategy), managed
- **PDFium**, the engine of Chrome's PDF viewer: called directly through PDFiumCore 4688 with pdfium-binaries
  160.0.8193, and through **Docnet.Core** 2.6.0
- **MuPDF.NET** 4.1.2 (MuPDF 1.28.6), Linux only because it ships no macOS arm64 binaries
- **PDFsharp** 6.2.4, which has no text extraction and is measured for opening only

**Real-world documents** (`dotnet/benchmarks/fetch-corpus.sh`: the ISO 32000-1 specification, IRS Publication 17 and form
1040, two arXiv papers, *Free Culture*, two papers from the pdf.js test suite; 8 files, 31 MiB, 1,298 pages).
Apple M1 Max, .NET 10; macOS 26 natively, and Linux arm64 in a Podman container (`dotnet/benchmarks/Containerfile`):

| Library | Extract text, macOS | Extract text, Linux | Peak memory, text (macOS / Linux) | Open + page count, macOS | Open, Linux |
| --- | ---: | ---: | ---: | ---: | ---: |
| **Hypapdf** | **272 ms** | **287 ms** | **100** / **93** MiB | **18 ms** | **30 ms** |
| **Hypapdf**, pages in parallel | **107 ms** | **90 ms** | 134 / 117 MiB | | |
| PDFium (PDFiumCore) | 1,510 ms (5.6×) | 1,899 ms (6.6×) | 137 / 97 MiB | 31 ms | 36 ms |
| PdfPig | 2,250 ms (8.3×) | 2,527 ms (8.8×) | 257 / 212 MiB | 100 ms | 170 ms |
| iText | 3,123 ms (11.5×) | 3,419 ms (11.9×) | 409 / 368 MiB | 659 ms | 758 ms |
| Docnet (PDFium) | 3,186 ms (11.7×) | 3,378 ms (11.8×) | 170 / 122 MiB | 38 ms | 50 ms |
| MuPDF.NET | — | 11,445 ms (40×) | — / 192 MiB | — | 46 ms |
| PDFsharp | — | — | — | 1,126 ms | 1,197 ms |

Factors are relative to Hypapdf on one thread. The order is the same on x86-64 (a `linux/amd64` container emulated
with Rosetta, so only the ratios mean anything): Hypapdf 481 ms, PdfPig 3,457 ms, PDFium 3,999 ms, Docnet 4,619 ms,
iText 5,161 ms, MuPDF.NET 13,106 ms (`dotnet/benchmarks/results/linux-x64-emulated.txt`). Parallel extraction varies
most with the load on the machine (74 to 107 ms on macOS across runs).

Peak memory is the resident set size of the whole benchmark process, which includes the .NET runtime and the 31 MiB
corpus held in memory, so it is the figure to compare across libraries. Hypapdf has the lowest peak on macOS and on
Linux arm64 in every task: 84 MiB for opening on macOS against 94 MiB for PDFium, and 75 against 76 MiB on Linux.
Under x86-64 emulation PDFium's peak is lower (101 against 109 MiB for opening, 132 against 138 MiB for text),
because Rosetta translates the JIT-compiled code at run time. The `alloc` figures in the raw output count only
managed (.NET) allocations: Hypapdf allocates 27 MiB for the text run, against 2.5 GiB for PdfPig and 6.6 GiB for
iText, while PDFium, Docnet and MuPDF allocate mostly native memory that this counter does not see. Hypapdf, PdfPig,
iText and PDFium return the same amount of text (3.24 million non-whitespace characters, within 0.1%); MuPDF returns
2% less.

**The pdf.js test suite** (692 small, often damaged or unusual files, 77 MiB; Linux; measured with Hypapdf 0.1.0):

| Library | Extract text | Files read |
| --- | ---: | ---: |
| **Hypapdf** | **493 ms** | 688 |
| PDFium (PDFiumCore) | 1,377 ms | 683 |
| Docnet (PDFium) | 2,317 ms | 682 |
| iText | 3,627 ms | 644 |
| MuPDF.NET | 9,796 ms | 685 |
| PdfPig | crashes | — |

Hypapdf's 4 failures are password-protected or damaged files that Poppler's `pdftotext` gets nothing from either.
PdfPig could not be measured, because files such as `issue19800.pdf` kill the process with a stack overflow, which
.NET cannot catch.

Not measured: Docotic.Pdf and IronPDF, which do not run without a licence key; other commercial libraries; and
Free Spire.PDF, whose free edition reads only the first 10 pages of a document. All figures come from one Apple M1
Max that was running other work (load average 6 to 18 for the real-world runs, 7 to 13 for the pdf.js runs); every library ran under the same load, best
of several passes, and the ratios held across reruns. There is no native x86-64 measurement yet.
Reproduce with `cd dotnet/benchmarks && ./fetch-corpus.sh && ./run.sh`
(or the Containerfile); the raw output is in `dotnet/benchmarks/results/`.

### Why it is fast

- The file stays in memory and is parsed lazily, straight from bytes: no stream abstraction, no tokens as objects.
- The lexer parses numbers in a single pass; names are interned per document without locks on lookup.
- Fonts are compiled once per document into code-indexed tables of widths and Unicode strings, so a glyph costs
  two array reads; text is appended without allocating per glyph.
- Page content is inflated (and decrypted) into pooled buffers; the text builder is reused per thread.
- Pages are independent and the document is thread-safe, so `ExtractText` can use every core.

## Text quality

Hypapdf extracts text in content order, like `pdftotext -raw`, inserting spaces and line breaks from the glyph
positions. Over the 210 files of the pdf.js test suite with text, its output matches `pdftotext -raw` (Poppler) with
a word-level F1 of 0.95 weighted by length; most of the remaining differences are files where one of the two
produces garbage (custom encodings without ToUnicode), dot leaders, or annotations Poppler draws differently.

Reading order is compared with `pdftotext` (Poppler's reading-order mode) by word bigrams: the F1 of the pairs of
adjacent words, weighted by length. Over the 587 files of the pdf.js test suite where both return text it is 0.907 for
`ReadingOrder`. `StructureOrder` changes the output of 25 of the suite's 93 tagged files; on the 75 tagged files with
text its agreement is 0.942 against 0.943 for `ReadingOrder`, because it reads tables row by row and forms in the
author's order, which Poppler reads by position. On tagged documents `StructureOrder` costs 1.4 to 1.6 times
`ReadingOrder`, including the walk
of the tree when a document is first read: 212 against 148 ms for IRS Publication 17 (142 pages), 421 against 257 ms
for ISO 32000-1 (756 pages), best of five on an Apple M1 Max under load. The raw figures and the method are in
`benchmarks/results/reading-order-structure-tree.txt`.

## Limitations

- `ReadingOrder` is geometric (columns and bands of blocks), and forms and complex tables may still come out in an
  order a person would not choose. It costs about twice the time of content order. `StructureOrder` follows the
  structure tree of tagged pages, but alternate text (`/Alt`), replacement text (`/ActualText`) and annotations the tree refers to
  (`/OBJR`) are not used; untagged text and artifacts on a tagged page are placed by their position, and a word whose
  glyphs run across two tagged elements without a gap is placed with the first.
- Composite fonts that have neither a ToUnicode map nor an embedded TrueType cmap get Unicode only for the Adobe CJK
  collections (Japan1, GB1, CNS1, Korea1, KR), and only when the CIDs are known: with an Identity or embedded CMap,
  not with predefined CMaps other than the Unicode, Shift JIS, EUC, JIS, GBK, Big Five and UHC ones. CIDs of CFF
  programs are not read from the font program.
- Right-to-left text is returned in visual (drawing) order.
- Built-in encodings of CFF programs that use the predefined Expert or Expert Subset charsets with a custom encoding
  are not read.
- Images are not decoded from JPEG, JPEG 2000, JBIG2 or CCITT (their bytes are returned as stored), soft masks are
  not applied in `ToPng`, and images that only serve as soft masks are not listed.
- File attachment annotations that only refer to an external file (no embedded file stream) are not listed, and
  associated files of pages or structure elements are not read. Declared checksums are not verified. The invoice XML is returned as bytes; it is not
  parsed or validated against the ZUGFeRD, Factur-X or XRechnung schemas.
- Files larger than 2 GB and public-key encryption are not supported.

## Development

```bash
dotnet format --verify-no-changes && dotnet build -c Release && dotnet test -c Release
dotnet run --project tools/Hypapdf.Cli -c Release -- text file.pdf
```

The developer CLI (`tools/Hypapdf.Cli`, run from `dotnet/`):

| Command | Does |
| --- | --- |
| `text <file> [--layout] [--structure] [--no-artifacts]` | Prints the text, in reading order with `--layout`, in structure order with `--structure`; `--no-artifacts` leaves out artifacts. |
| `info <file>` | Version, pages, encryption, repair, tagging, title, producer and e-invoice. |
| `fonts <file>`, `font <file> <name>`, `ttf <file> <name>` | Lists the fonts per page; dumps one font of page 1 with its ToUnicode map; inspects an embedded TrueType program. |
| `letters <file>` | The first glyphs of each page with code points, positions and fonts. |
| `content <file> [page]`, `xobjects <file> <page>`, `object <file> <number>` | Dumps a page's content stream, its XObjects, or one indirect object. |
| `fields`, `images`, `outline`, `attachments [--extract <dir>]` `<file\|dir>` | Lists form fields, images, bookmarks or embedded files (document-level, then those attached to pages, with `page <n>` in the last column) of a file or every PDF in a directory; `--extract` saves the attachments. |
| `time <file>`, `interp <file>` | Times opening, page tree, decoding and text extraction (reading order, and structure order for tagged files), or the content interpreter alone. |
| `corpus <dir> [--out <dir>] [--layout] [--structure] [--no-artifacts]` | Extracts the text of every PDF in a directory, reporting failures, time and tagged files (`T`); `--out` saves the text, the other flags work as for `text`. |
| `fuzz <dir> [iterations] [seed]` | Mutates the PDFs of a directory and reports exceptions that are not `PdfException` and slow cases. |

Run these from `dotnet/`. Test files are generated by [`testdata/generate.py`](../testdata/generate.py) with
ReportLab, pypdf and fontTools. [`AGENTS.md`](AGENTS.md) and the repository's [`AGENTS.md`](../AGENTS.md) describe the
layout and the rules for changes.

## License

Apache License 2.0, copyright vensas GmbH. Third-party data (the Adobe Glyph List, the standard encodings and
Core14 metrics, the CFF standard strings, Adobe's CJK ToUnicode mapping resources) is listed in [NOTICE](../NOTICE).
