#!/bin/sh
# Builds MinHook (host/build-minhook.sh) and host/tests/hooks-test.cpp against host/hooks.h, runs it.
# Needs a Windows host (Git Bash) or wine; zig as in host/build.sh.
#   sh host/tests/hooks-test.sh      prints "hooks test ok"
set -e
cd "$(dirname "$0")/.."
ZIG=${ZIG:-$HOME/.local/zig/zig-x86_64-linux-0.17.0/zig}
OUT=../build/host/hooks-test
mkdir -p "$OUT"
sh ./build-minhook.sh "$OUT"
"$ZIG" c++ -target x86_64-windows-gnu -O2 -std=c++17 -fms-extensions -Wall -Wextra -Werror \
  -I third_party/minhook/include -o "$OUT/hooks-test.exe" tests/hooks-test.cpp "$OUT/libminhook.a"
case "$(uname -s)" in
  MINGW*|MSYS*|CYGWIN*) "$OUT/hooks-test.exe" ;;
  *) if command -v wine >/dev/null 2>&1; then wine "$OUT/hooks-test.exe"
     else echo "hooks test built, not run (no wine)"; fi ;;
esac
