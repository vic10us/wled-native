#!/usr/bin/env bash
# Builds the WLED effect engine as a shared library for the app.
#   ./build.sh [rid]     rid: linux-x64 (default on Linux), linux-arm64, win-x64, osx (universal x64+arm64)
# Output: out/<rid>/  (libwledfx.so, wledfx.dll or libwledfx.dylib)
set -euo pipefail
cd "$(dirname "$0")"
case "$(uname -s)" in
  Linux*) default=linux-$( [ "$(uname -m)" = aarch64 ] && echo arm64 || echo x64 ) ;;
  Darwin*) default=osx ;;
  MINGW*|MSYS*|CYGWIN*) default=win-x64 ;;
  *) default=linux-x64 ;;
esac
rid="${1:-$default}"
src=(wled/FX.cpp wled/FX_fcn.cpp wled/FX_2Dfcn.cpp wled/colors.cpp wled/wled_math.cpp wled/util_part.cpp
     fastled/lib8tion.cpp fastled/hsv2rgb.cpp fastled/colorutils.cpp fastled/colorpalettes.cpp fastled/noise.cpp host/host.cpp)
flags=(-std=gnu++17 -O2 -w -Ishim -Ifastled -Iwled -fvisibility=hidden)
mkdir -p "out/$rid"
case "$rid" in
  linux-*) ${CXX:-g++} "${flags[@]}" -fPIC -shared -static-libstdc++ -static-libgcc -o "out/$rid/libwledfx.so" "${src[@]}" ;;
  win-*)   ${CXX:-g++} "${flags[@]}" -shared -static -o "out/$rid/wledfx.dll" "${src[@]}" ;;
  osx)     ${CXX:-clang++} "${flags[@]}" -dynamiclib -arch x86_64 -arch arm64 -mmacosx-version-min=11.0 -o "out/$rid/libwledfx.dylib" "${src[@]}" ;;
  *) echo "unknown rid $rid" >&2; exit 1 ;;
esac
echo "built out/$rid"
