---
name: hypapdf
description: "Use Hypapdf (PDF) in .NET: Fast, dependency-free PDF reading for .NET. Load when installing Hypapdf, writing code against its API, wiring it into a web framework, or debugging errors and performance. Version 0.3.0. Generated from the official documentation."
license: "Apache-2.0"
compatibility: ".NET: .NET 8, 9, 10, 11"
metadata:
  library: "Hypapdf"
  version: "0.3.0"
  publisher: "vensas GmbH"
  documentation: "https://hypapdf.libs.vensas.de/docs"
  generator: "vensas-libs-web geo addon"
---

# Hypapdf

A PDF reader for .NET that extracts text, words and reading order, form fields, images, bookmarks, links and embedded files such as ZUGFeRD and Factur-X invoice XML, with no runtime dependencies. Safe for untrusted input and thread-safe.

This skill is generated from the published documentation at https://hypapdf.libs.vensas.de/docs for version 0.3.0. Where it and the documentation differ, the documentation is right. Do not use APIs that neither mentions.

## When to use

- Index or search PDFs (document stores, RAG pipelines, e-discovery): extract the text of many documents quickly.
- Read invoices, forms and reports in a web service: text, filled-in form fields, metadata, page geometry and the XML of ZUGFeRD, Factur-X and XRechnung invoices embedded in the PDF.
- Inspect PDFs: page count, version, encryption, the raw object model and decoded streams.

## Capabilities

- Fast text extraction: 272 ms for 1,298 pages of real-world documents on one thread: 5.6 times faster than PDFium, 8.3 times faster than PdfPig and 11.5 times faster than iText, with the lowest peak memory on macOS and Linux.
- Words, lines and reading order: Words, lines and blocks with bounding boxes, font and rotation. Reading order lays out multi-column pages column by column; glyphs come with their positions.
- Form fields: AcroForm fields with inherited attributes: text, check boxes, radio groups, combo and list boxes and signatures, with values, options and the page and rectangle of each widget.
- Images, bookmarks and links: Images with the rectangle they cover, JPEG and JPEG 2000 bytes as stored and raw images as PNG. The bookmark tree and link annotations with resolved destinations.
- ZUGFeRD, Factur-X and XRechnung: Finds the invoice XML of a hybrid PDF invoice through its XMP declaration and reports the standard, profile and version. Other attachments come with name, MIME type, relationship and dates.
- Safe for untrusted input: Limits on decoded stream size, object count and form nesting. Malformed input surfaces as PdfFormatException, never as a crash or a hang; fuzzing over the pdf.js test suite checks this.
- Thread-safe, pages in parallel: Documents, pages and the object model are safe to use from several threads. ExtractText can use every core: about 100 ms instead of 272 ms for the same 1,298 pages.
- No dependencies, damaged files welcome: Pure managed .NET for .NET 8, 9, 10 and 11, no native binaries. Damaged cross-reference data is rebuilt, and RC4 and AES encryption are read with user or owner passwords.

## When not to use

- Rendering pages to images, editing or writing PDFs, or OCR on scanned pages: Hypapdf only reads PDFs.
- When a requirement hits one of the limitations below.

## Install

### .NET

```bash
dotnet add package Hypapdf
```

Packages: `Hypapdf`. Requires .NET 8, 9, 10, 11.

## Minimal examples

### .NET: Text, form fields, bookmarks and invoices

```csharp
using Hypapdf;

using var pdf = await PdfDocument.OpenAsync("report.pdf");
Console.WriteLine($"{pdf.PageCount} pages, title: {pdf.Info.Title}");

// Multi-column pages in reading order; MaxDegreeOfParallelism = 0 uses every core.
string text = pdf.ExtractText(new PdfTextOptions { Layout = PdfTextLayout.ReadingOrder });

foreach (var field in pdf.FormFields) Console.WriteLine($"{field.FullName} = {field.Value}");
foreach (var item in pdf.Outlines) Console.WriteLine($"{item.Title} -> page {item.PageNumber}");

// The invoice XML of a ZUGFeRD, Factur-X or XRechnung PDF.
byte[]? invoiceXml = pdf.ElectronicInvoice?.File?.GetData();
```

## Recommended patterns

- The whole file is held in memory, so limit the request size of upload endpoints to what you are willing to load.
- Catch PdfEncryptedException for a missing or wrong password and PdfFormatException for files that are not PDFs or are damaged beyond repair.

## Framework integrations

- .NET: ASP.NET Core: PdfDocument.OpenAsync(request.Body)

## Performance

- [Performance](https://hypapdf.libs.vensas.de/docs/performance.md): How Hypapdf was benchmarked against PdfPig, PDFium, Docnet, iText, MuPDF.NET and PDFsharp, why it is fast, and how to reproduce the results.
- [Benchmark results](https://hypapdf.libs.vensas.de/benchmarks.md) with hardware, versions and commands. All figures come from one Apple M1 Max, natively on macOS and in a Linux container; there is no native x86-64 measurement yet. Peak RSS covers the whole process, including the .NET runtime and the corpus held in memory, so it is the memory figure to compare across libraries; Allocated counts managed allocations only and misses the native memory of PDFium, Docnet and MuPDF. Docotic.Pdf and IronPDF do not run without a licence key and other commercial libraries were not measured. PDFsharp has no text extraction and is measured for opening only.

## Compatibility

| Language | Packages | Requires | Engine | Status |
| --- | --- | --- | --- | --- |
| .NET | Hypapdf | .NET 8, 9, 10, 11 | Native .NET, no dependencies; reads, does not render or write | published |

## Limitations

- [Reading order](https://hypapdf.libs.vensas.de/docs/limitations#reading-order): Reading order is geometric (columns and bands of blocks). It does not use the tagged-PDF structure tree, and forms and complex tables may still come out in an order a person would not choose. It costs about twice the…
- [Fonts and text](https://hypapdf.libs.vensas.de/docs/limitations#fonts-and-text): Composite fonts that have neither a ToUnicode map nor an embedded TrueType cmap only map the ASCII range of the Adobe CJK collections; full CID-to-Unicode tables are not included. Right-to-left text is returned in…
- [Images](https://hypapdf.libs.vensas.de/docs/limitations#images): Images are not decoded from JPEG, JPEG 2000, JBIG2 or CCITT; their bytes are returned as stored. Soft masks are not applied in `ToPng`, and images that only serve as soft masks are not listed.
- [Forms](https://hypapdf.libs.vensas.de/docs/limitations#forms): XFA-only forms are not read; AcroForm fields are.
- [Embedded files and invoices](https://hypapdf.libs.vensas.de/docs/limitations#embedded-files-and-invoices): Files attached to pages as file attachment annotations are not listed, and neither are associated files of pages or structure elements. Declared checksums are not verified. The invoice XML is returned as bytes; it is…
- [Files and encryption](https://hypapdf.libs.vensas.de/docs/limitations#files-and-encryption): Files larger than 2 GB are not supported, because the whole file is held in memory. Public-key encryption is not supported and raises `PdfEncryptedException`.
- [Reporting a problem](https://hypapdf.libs.vensas.de/docs/limitations#reporting-a-problem): Open an issue at [github.com/vensas/hypapdf](https://github.com/vensas/hypapdf/issues) with the package version and, if you can, the PDF or a minimal file that shows the problem.

## Authoritative documentation

- [Hypapdf documentation](https://hypapdf.libs.vensas.de/docs/index.md): Hypapdf reads PDFs in .NET: text, words and reading order, form fields, images, bookmarks, links and e-invoice XML, with no dependencies. Start here.
- [Getting started](https://hypapdf.libs.vensas.de/docs/getting-started.md): Install Hypapdf from NuGet, open a PDF, extract its text, read uploaded files in ASP.NET Core and handle encrypted or damaged documents.
- [API reference](https://hypapdf.libs.vensas.de/docs/api.md): The Hypapdf .NET API: PdfDocument, PdfPage, text, layout, form, image, navigation and embedded-file types, options and the exceptions it throws.
- [All documentation for LLMs](https://hypapdf.libs.vensas.de/llms.txt) and [in one file](https://hypapdf.libs.vensas.de/llms-full.txt)
- [Source code](https://github.com/vensas/hypapdf)
- [Issues](https://github.com/vensas/hypapdf/issues)
