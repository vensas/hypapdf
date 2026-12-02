#!/usr/bin/env bash
# Prints the changelog section of a version (without its heading), for the GitHub release notes.
#
#   scripts/release-notes.sh 0.1.0                  reads CHANGELOG.md
#   scripts/release-notes.sh 0.1.0 changelog.md     reads another file (the changelog at a tag)
set -euo pipefail

[[ $# -ge 1 && $# -le 2 ]] || { echo "usage: $0 <version> [changelog]" >&2; exit 1; }
version=$1
changelog=${2:-CHANGELOG.md}

notes=$(awk -v version="$version" '
    /^## / {
        if (found) exit
        if (index($0, "## " version " ") == 1 || $0 == "## " version) { found = 1; next }
    }
    found { print }
' "$changelog")

[[ -n ${notes//[[:space:]]/} ]] || { echo "error: $changelog has no section for $version" >&2; exit 1; }
printf '%s\n' "$notes" | sed -e '/./,$!d' | sed -e ':a' -e '/^\n*$/{$d;N;ba' -e '}'
