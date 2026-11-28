#!/bin/sh
# Builds the Explorer thumbnail handler with MinGW-w64 (e.g. `apt install g++-mingw-w64-x86-64`, or MSYS2 on
# Windows) and copies it into the app's assets, where it is embedded into ImageSkeletonizer.exe.
set -e
cd "$(dirname "$0")"
x86_64-w64-mingw32-g++ -O2 -shared -static -static-libgcc -static-libstdc++ -fno-exceptions -fno-rtti \
  -municode -s -o IskThumbnail.dll IskThumbnail.cpp IskThumbnail.def \
  -lole32 -loleaut32 -luuid -lshlwapi -lwindowscodecs -lgdi32
cp IskThumbnail.dll ../../src/ImageSkeletonizer/Assets/native/win-x64/IskThumbnail.dll
echo "built $(wc -c < IskThumbnail.dll) bytes"
