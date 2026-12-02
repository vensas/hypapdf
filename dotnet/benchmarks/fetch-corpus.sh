#!/usr/bin/env bash
# Downloads the public documents of the benchmark corpus into benchmarks/corpus (not committed).
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
mkdir -p "$here/corpus"
cd "$here/corpus"
fetch() { [[ -s "$1" ]] || curl -sSfL --retry 3 -o "$1" "$2"; }
fetch iso32000-2008.pdf https://opensource.adobe.com/dc-acrobat-sdk-docs/pdfstandards/PDF32000_2008.pdf
fetch attention.pdf https://arxiv.org/pdf/1706.03762v7
fetch bert.pdf https://arxiv.org/pdf/1810.04805v2
fetch irs-f1040.pdf https://www.irs.gov/pub/irs-pdf/f1040.pdf
fetch irs-p17.pdf https://www.irs.gov/pub/irs-pdf/p17.pdf
fetch freeculture.pdf https://raw.githubusercontent.com/mozilla/pdf.js/master/test/pdfs/freeculture.pdf
fetch tracemonkey.pdf https://raw.githubusercontent.com/mozilla/pdf.js/master/test/pdfs/tracemonkey.pdf
fetch alphatrans.pdf https://raw.githubusercontent.com/mozilla/pdf.js/master/test/pdfs/alphatrans.pdf
ls -l "$here/corpus"
