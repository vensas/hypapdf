#!/usr/bin/env bash
# Runs the PDF reading benchmarks. Each library is its own project with its own NuGet resolution, and every
# case runs in its own process.
#
#   ./fetch-corpus.sh                     # once: downloads the public documents into corpus/
#   ./run.sh                              # every library, every task, over corpus/
#   ./run.sh --corpus /path/to/pdfs --runs 3 --project hypapdf --project pdfpig
#
# Tasks:
#   open           open the document and count its pages
#   text           extract the text of every page, one page after another
#   text-parallel  extract the text of every page on all processors (libraries that support it)
#
# Each line reports the best of --runs passes over all files, the bytes allocated by that pass, and the peak
# resident set size of the process (from /usr/bin/time). A library that does not support a task is skipped.
#
# Options:
#   --corpus <dir>     directory of PDFs (default: corpus)
#   --runs <n>         passes per case (default: 5)
#   --task <task>      only this task, repeatable
#   --project <name>   only this project (directory name), repeatable
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
all_projects=(hypapdf pdfpig docnet pdfiumcore itext mupdf pdfsharp)
corpus="$here/corpus"
runs=5
projects=()
tasks=()

while [[ $# -gt 0 ]]; do
  case "$1" in
    --corpus) corpus="$2"; shift 2 ;;
    --runs) runs="$2"; shift 2 ;;
    --task) tasks+=("$2"); shift 2 ;;
    --project) projects+=("$2"); shift 2 ;;
    -h|--help) sed -n '2,/^set -euo/p' "$0" | sed '$d; s/^# \{0,1\}//'; exit 0 ;;
    *) echo "unknown option: $1" >&2; exit 2 ;;
  esac
done
[[ ${#projects[@]} -gt 0 ]] || projects=("${all_projects[@]}")
[[ ${#tasks[@]} -gt 0 ]] || tasks=(open text text-parallel)

if [[ "$(uname)" == "Darwin" ]]; then
  rss() { /usr/bin/time -l "$@" 2> >(awk '/maximum resident set size/ { printf "  peak RSS %.0f MiB\n", $1 / 1048576 }' >&2); }
else
  rss() { /usr/bin/time -v "$@" 2> >(awk -F': ' '/Maximum resident set size/ { printf "  peak RSS %.0f MiB\n", $2 / 1024 }' >&2); }
fi

echo "corpus: $corpus ($(ls "$corpus"/*.pdf | wc -l | tr -d ' ') files, $(du -sh "$corpus" | cut -f1)); runs: $runs; $(dotnet --version)"
for project in "${projects[@]}"; do
  if [[ "$project" == mupdf && "$(uname)" == "Darwin" && "$(uname -m)" == "arm64" ]]; then
    echo "MuPDF        skipped: no macOS arm64 binaries (use the Containerfile)"
    continue
  fi
  dotnet build "$here/$project" -c Release -p:TargetFrameworks=net10.0 --nologo -v quiet > /dev/null
  dll=$(ls "$here/$project"/bin/Release/net10.0/Benchmarks.*.dll | grep -v Workload)
  for task in "${tasks[@]}"; do
    dotnet "$dll" --task "$task" --corpus "$corpus" --runs 1 > /dev/null 2>&1 && status=0 || status=$?
    [[ $status -eq 3 ]] && continue
    rss dotnet "$dll" --task "$task" --corpus "$corpus" --runs "$runs" 2>&1 || true
  done
done
