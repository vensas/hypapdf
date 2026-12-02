# AGENTS.md — Hypapdf .NET

Solution: `src/Hypapdf`, `tests/Hypapdf.Tests`, `tools/Hypapdf.Cli`, `benchmarks/`. Shared rules are in the root
`AGENTS.md`. The version lives in `Directory.Build.props`.

| Path | Contents |
| --- | --- |
| `src/Hypapdf` | `Internal/` (lexer, object parser, object store, cross-reference reading and repair), `Objects/` (public object model), `Filters/`, `Security/`, `Fonts/`, `Text/` (content interpreter, text sinks, layout), `Forms/`, `Images/`, `Navigation/`, `Attachments/` (embedded files) |
| `tests/Hypapdf.Tests` | xUnit tests; `TestPdf` builds files with a chosen structure (xref streams, object streams, updates, damage); fixtures come from `../testdata` |
| `tools/Hypapdf.Cli` | Developer CLI: `text [--layout] [--structure] [--no-artifacts]`, `info`, `fonts`, `letters`, `content`, `object`, `xobjects`, `fields`, `images`, `outline`, `attachments [--extract <dir>]`, `font`, `ttf`, `time`, `interp`, `corpus [--out <dir>] [--layout] [--geometric] [--no-artifacts]`, `fuzz`; documented in `README.md` |
| `benchmarks/` | One project per library (`hypapdf`, `pdfpig`, `pdfiumcore`, `docnet`, `itext`, `mupdf`, `pdfsharp`) plus the shared `workload`; `run.sh`, `fetch-corpus.sh`, `Containerfile` (Linux, needed for MuPDF) |

## Build, Test and Lint

Run from `dotnet/`. Targets .NET 8, 9, 10 and 11.

```bash
dotnet format --verify-no-changes
dotnet build -c Release
dotnet test -c Release
dotnet run --project tools/Hypapdf.Cli -c Release -- fuzz ../testdata 2000 1
```

Line coverage must stay at or above 80% (`dotnet test --collect:"XPlat Code Coverage"`). `ReadmeTests` checks that
`README.md` names every public type and member; document new API there (see the root `AGENTS.md`).

## Design Rules

- Only the BCL: `System.IO.Compression` for Flate, `System.Security.Cryptography` for SHA and AES. MD5 (key
  derivation of the RC4 and AES-128 handlers) is `Security/Md5.cs`, so that RC4 files do not load the platform
  crypto stack (OpenSSL on Linux, about 6 MiB); keep AES and SHA calls in their own non-inlined methods for the same
  reason.
- The whole file is held in memory and parsed lazily: opening reads only the cross-reference data. Objects, pages
  and fonts are parsed on first use and cached per document.
- Every public member of `PdfDocument`, `PdfPage` and the object model is safe to call from several threads. Caches
  publish with `Interlocked`/`Volatile`; the name table only locks to add a name.
- Keep the limits (`PdfReadOptions.MaxDecodedStreamBytes`, `MaxObjects`, `MaxFormDepth`, nesting and resolve depth).
  Only `PdfException` subclasses may escape for bad input; run `hypapdf-cli fuzz <dir> <iterations> <seed>` over the
  pdf.js corpus after touching the parser.
- Hot paths (lexer, content interpreter, text sink) must not allocate per token or per glyph. Measure with
  `hypapdf-cli time|interp` and `benchmarks/run.sh` before and after a change.
- Text quality is checked against `pdftotext -raw` over the pdf.js test corpus (word-level F1), reading order against
  `pdftotext` (word bigrams); a change to fonts or text assembly should not lower either.

## Benchmarks

```bash
cd benchmarks
./fetch-corpus.sh        # public documents into benchmarks/corpus (not committed)
./run.sh                 # every library, every task
podman build -t hypapdf-bench -f benchmarks/Containerfile . && podman run --rm hypapdf-bench   # Linux, with MuPDF
```

Benchmark projects keep their own `packages.lock.json`; commit them. Update the figures in `README.md` and the raw
output in `benchmarks/results/` together.
