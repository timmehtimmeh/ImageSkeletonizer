#!/usr/bin/env bash
# Builds the downloadable installers into dist/:
#   ImageSkeletonizer-<ver>-Windows-Setup.exe       NSIS installer (per user, no admin), Windows x64
#   ImageSkeletonizer-<ver>-macOS-AppleSilicon.zip  ImageSkeletonizer.app for M-series Macs
#   ImageSkeletonizer-<ver>-macOS-Intel.zip         ImageSkeletonizer.app for Intel Macs
#   ImageSkeletonizer-<ver>-Linux-x64.tar.gz        single-file program for 64-bit Linux
#
# Needs: the .NET 10 SDK (it also signs the macOS program, on any OS),
#        NSIS (makensis) for the Windows installer, and zip.
# Works on Linux, macOS, WSL and Git Bash. Run on a Mac, pass --dmg to also make .dmg files (see macos/make-dmg.sh).
#
#   installers/build-installers.sh [--windows] [--macos] [--linux] [--dmg]      (default: all)
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT=$PWD
VERSION=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
DIST=$ROOT/dist
WORK=$ROOT/artifacts/installers
APP=src/ImageSkeletonizer

want_win=0; want_mac=0; want_linux=0; want_dmg=0
for a in "$@"; do
  case $a in
    --windows) want_win=1 ;;
    --linux) want_linux=1 ;;
    --macos) want_mac=1 ;;
    --dmg) want_mac=1; want_dmg=1 ;;
    *) echo "unknown option $a"; exit 2 ;;
  esac
done
if [ $want_win = 0 ] && [ $want_mac = 0 ] && [ $want_linux = 0 ]; then want_win=1; want_mac=1; want_linux=1; fi

sdk_major=$(dotnet --version | cut -d. -f1)
if [ "$sdk_major" -lt 10 ] && [ $want_mac = 1 ]; then
  echo "The .NET 10 SDK is needed to sign the macOS build (found $(dotnet --version))."; exit 1
fi

mkdir -p "$DIST"
rm -rf "$WORK"; mkdir -p "$WORK"
echo "ImageSkeletonizer $VERSION"

if [ $want_win = 1 ]; then
  echo "== Windows x64"
  dotnet publish $APP -c Release -r win-x64 --self-contained -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "$WORK/win-x64" -v quiet -nologo
  out="$DIST/ImageSkeletonizer-$VERSION-Windows-Setup.exe"
  (cd installers/windows && makensis -V2 -DVERSION="$VERSION" -DSRCEXE="$WORK/win-x64/ImageSkeletonizer.exe" \
    -DOUTFILE="$out" ImageSkeletonizer.nsi)
  echo "   $out"
fi

if [ $want_mac = 1 ]; then
  for pair in osx-arm64:AppleSilicon osx-x64:Intel; do
    rid=${pair%%:*}; label=${pair##*:}
    echo "== macOS $label ($rid)"
    dotnet publish $APP -c Release -r $rid --self-contained -p:DebugType=none -o "$WORK/$rid" -v quiet -nologo
    bundle="$WORK/$label/ImageSkeletonizer.app"
    mkdir -p "$bundle/Contents/MacOS" "$bundle/Contents/Resources"
    cp -R "$WORK/$rid/." "$bundle/Contents/MacOS/"
    rm -f "$bundle/Contents/MacOS/createdump"
    sed "s/@VERSION@/$VERSION/g" installers/macos/Info.plist > "$bundle/Contents/Info.plist"
    printf 'APPL????' > "$bundle/Contents/PkgInfo"
    cp installers/macos/ImageSkeletonizer.icns "$bundle/Contents/Resources/"
    chmod 755 "$bundle/Contents/MacOS/ImageSkeletonizer"
    if [ "$(uname)" = Darwin ]; then
      # Seal the whole bundle with an ad-hoc signature (keeps Gatekeeper's message to "unidentified developer").
      codesign --force --deep --sign - "$bundle"
    fi
    out="$DIST/ImageSkeletonizer-$VERSION-macOS-$label.zip"
    rm -f "$out"
    if [ "$(uname)" = Darwin ]; then ditto -c -k --keepParent "$bundle" "$out"
    else (cd "$WORK/$label" && zip -qry -X "$out" ImageSkeletonizer.app); fi
    echo "   $out"
    if [ $want_dmg = 1 ]; then
      installers/macos/make-dmg.sh "$bundle" "$DIST/ImageSkeletonizer-$VERSION-macOS-$label.dmg"
    fi
  done
fi

if [ $want_linux = 1 ]; then
  echo "== Linux x64"
  dotnet publish $APP -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "$WORK/linux-x64" -v quiet -nologo
  stage="$WORK/linux/ImageSkeletonizer-$VERSION"
  mkdir -p "$stage"
  cp "$WORK/linux-x64/ImageSkeletonizer" "$stage/"
  chmod 755 "$stage/ImageSkeletonizer"
  cp src/ImageSkeletonizer/Assets/icon-256.png "$stage/imageskeletonizer.png"
  cp LICENSE "$stage/"
  cat > "$stage/README.txt" <<TXT
Image Skeletonizer $VERSION for 64-bit Linux

Run it:  ./ImageSkeletonizer   (or ./ImageSkeletonizer drawing.png)

On first start it adds a menu entry, an .isk project file type and file-manager thumbnails for your user
(under ~/.local/share). GNOME only runs thumbnailers from system folders, so for previews in GNOME Files
copy the program to /usr/local/bin. To remove that registration: ./ImageSkeletonizer --unregister-file-type

https://github.com/timmehtimmeh/ImageSkeletonizer
TXT
  out="$DIST/ImageSkeletonizer-$VERSION-Linux-x64.tar.gz"
  tar -C "$WORK/linux" -czf "$out" "ImageSkeletonizer-$VERSION"
  echo "   $out"
fi
