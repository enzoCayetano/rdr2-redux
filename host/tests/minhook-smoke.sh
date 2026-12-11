#!/bin/sh
# Builds MinHook the way the loader does (host/build-minhook.sh), links a small Windows test program
# against it and runs it. Needs a Windows host (or wine) to run the .exe; zig as in host/build.sh.
#   sh host/tests/minhook-smoke.sh      prints "minhook smoke ok"
set -e
cd "$(dirname "$0")/.."
ZIG=${ZIG:-$HOME/.local/zig/zig-x86_64-linux-0.17.0/zig}
OUT=../build/host/minhook-smoke
mkdir -p "$OUT"
sh ./build-minhook.sh "$OUT"
[ -f "$OUT/libminhook.a" ] || { echo "minhook smoke FAILED: build-minhook.sh made no $OUT/libminhook.a"; exit 1; }
"$ZIG" c++ -target x86_64-windows-gnu -O2 -std=c++17 -Wall -Wextra -Werror \
  -o "$OUT/minhook-smoke.exe" tests/minhook-smoke.cpp "$OUT/libminhook.a"
case "$(uname -s)" in
  MINGW*|MSYS*|CYGWIN*) "$OUT/minhook-smoke.exe" ;;
  *) if command -v wine >/dev/null 2>&1; then wine "$OUT/minhook-smoke.exe"
     else echo "minhook smoke built, not run (no wine)"; fi ;;
esac
