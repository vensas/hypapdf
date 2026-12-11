# Contributing to Hypapdf

Thank you for helping. Bug reports, PDFs that Hypapdf reads differently from Poppler, pdf.js or Acrobat, benchmarks
and pull requests are all welcome.

## Before you start

- For a bug, open an issue with a minimal example and, if you can share it, the PDF that fails to open or reads
  differently.
- For a larger change or a new feature, open an issue first, so the design can be agreed before you write the code.

## Pull requests

- Work in the directory of the implementation you change and run its checks. The commands are listed in its
  `AGENTS.md` (for .NET, [dotnet/AGENTS.md](dotnet/AGENTS.md)) and match the CI workflows.
- Add tests. Compare with independent readers where they apply (`pdftotext`, `pdfimages`, pypdf), and add new
  fixtures to `testdata/` with their origin in `testdata/README.md`.
- Keep the documentation in the same pull request: the root and implementation `README.md` and, for user-visible
  changes, [CHANGELOG.md](CHANGELOG.md) under the unreleased version.
- Use [conventional commits](https://www.conventionalcommits.org/), for example `fix: ...` or `feat: ...`.
- New dependencies, including test and benchmark dependencies, need a license compatible with Apache 2.0.

## Contributor License Agreement

Before we can merge your first pull request, you need to sign the
[Contributor License Agreement](CLA.md). A bot asks you to do so on the pull request; signing is a
single comment and covers all your future contributions.

The agreement is a license, not a transfer: you keep the copyright in your work. It lets
vensas GmbH distribute your contribution under other licenses as well, for example in commercial
editions. Hypapdf itself stays under the Apache License 2.0, and published versions never change
their license.

## License

Contributions are distributed under the [Apache License, Version 2.0](LICENSE).
