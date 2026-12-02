#!/usr/bin/env bash
# Checks a release tag against the version the .NET package declares and prints it.
#
#   scripts/release-version.sh v0.1.0        prints version=0.1.0, prefix=0.1.0, suffix=
#   scripts/release-version.sh v0.2.0-beta1  prints version=0.2.0-beta1, prefix=0.2.0, suffix=beta1
#   scripts/release-version.sh --head        prints the version at HEAD (for dry runs without a tag)
#
# The version is read from the tagged commit, which must carry MAJOR.MINOR.PATCH in
# dotnet/Directory.Build.props; a pre-release suffix lives only in the tag.
set -euo pipefail

TAG_PATTERN='^v([0-9]+\.[0-9]+\.[0-9]+)(-((alpha|beta|RC)\.?[0-9]+))?$'
PROPS=dotnet/Directory.Build.props

die() {
    echo "error: $*" >&2
    exit 1
}

[[ $# -eq 1 ]] || die "usage: $0 <tag> | --head"

declared_version() {
    local content
    content=$(git show "$1:$PROPS" 2>/dev/null) || die "$PROPS is missing at $1"
    sed -n 's:.*<VersionPrefix>\(.*\)</VersionPrefix>.*:\1:p' <<<"$content"
}

if [[ $1 == --head ]]; then
    prefix=$(declared_version HEAD)
    suffix=
    [[ -n $prefix ]] || die "$PROPS has no VersionPrefix"
else
    [[ $1 =~ $TAG_PATTERN ]] || die "$1 is not a release tag (vMAJOR.MINOR.PATCH[-beta1])"
    prefix=${BASH_REMATCH[1]}
    suffix=${BASH_REMATCH[3]}
    git rev-parse --verify --quiet "refs/tags/$1" >/dev/null || die "tag $1 does not exist"
    declared=$(declared_version "refs/tags/$1")
    [[ $declared == "$prefix" ]] || die "$PROPS declares '$declared', $1 needs $prefix"
fi

echo "version=$prefix${suffix:+-$suffix}"
echo "prefix=$prefix"
echo "suffix=$suffix"
