#!/usr/bin/env bash
# Publishes the current version as a GitHub release: tag v<version>, the matching CHANGELOG.md section as notes, and
# the installers from dist/ attached. Run installers/build-installers.sh first. Needs the GitHub CLI (gh), signed in.
#
#   installers/publish-release.sh [--draft] [--target <commit>]
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
TAG="v$VERSION"
extra=()
while [ $# -gt 0 ]; do
  case $1 in
    --draft) extra+=(--draft) ;;
    --target) extra+=(--target "$2"); shift ;;
    *) echo "unknown option $1"; exit 2 ;;
  esac
  shift
done

notes=$(mktemp)
trap 'rm -f "$notes"' EXIT
# The "## <version>" section of CHANGELOG.md, up to the next "## ".
awk -v v="$VERSION" '/^## /{p = ($2 == v); next} p' CHANGELOG.md > "$notes"
if [ ! -s "$notes" ]; then echo "CHANGELOG.md has no '## $VERSION' section"; exit 1; fi

assets=(dist/ImageSkeletonizer-"$VERSION"-*)
assets=("${assets[@]/*installers.zip/}")
for a in "${assets[@]}"; do [ -n "$a" ] && [ -f "$a" ] || { echo "missing installers in dist/ – run build-installers.sh"; exit 1; }; done

gh release create "$TAG" --title "ImageSkeletonizer $VERSION" --notes-file "$notes" "${extra[@]}" "${assets[@]}"
