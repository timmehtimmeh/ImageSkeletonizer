#!/usr/bin/env bash
# Makes a drag-to-Applications disk image from ImageSkeletonizer.app. macOS only (uses hdiutil).
#   installers/macos/make-dmg.sh path/to/ImageSkeletonizer.app output.dmg
#   (or unzip a downloaded ImageSkeletonizer-…-macOS-….zip and point this at the .app)
set -euo pipefail
app=$1; out=$2
[ "$(uname)" = Darwin ] || { echo "make-dmg.sh needs macOS (hdiutil)"; exit 1; }
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
cp -R "$app" "$stage/"
codesign --force --deep --sign - "$stage/ImageSkeletonizer.app"
xattr -cr "$stage/ImageSkeletonizer.app"
ln -s /Applications "$stage/Applications"
rm -f "$out"
hdiutil create -volname "Image Skeletonizer" -srcfolder "$stage" -fs HFS+ -format UDZO -ov "$out" >/dev/null
echo "   $out"
