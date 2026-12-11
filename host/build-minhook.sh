#!/bin/sh
# Builds MinHook (host/third_party/minhook) as a static Windows x64 library with zig.
#   host/build-minhook.sh <outdir>      writes <outdir>/libminhook.a
set -e
case "$1" in
  '') echo "usage: host/build-minhook.sh <outdir>"; exit 1 ;;
  /*) OUT=$1 ;;
  [A-Za-z]:[\\/]*) OUT=$1 ;;
  *) OUT=$(pwd)/$1 ;;
esac
cd "$(dirname "$0")"
ZIG=${ZIG:-$HOME/.local/zig/zig-x86_64-linux-0.17.0/zig}
[ -x "$ZIG" ] || { echo "zig not found at $ZIG (set ZIG=/path/to/zig)"; exit 1; }
mkdir -p "$OUT"
# -w: vendored third-party C we never edit, so its warnings must not fail the build.
for f in buffer hook trampoline hde/hde64; do
  "$ZIG" cc -target x86_64-windows-gnu -O2 -w -c -o "$OUT/$(basename "$f").o" "third_party/minhook/src/$f.c"
done
"$ZIG" ar rcs "$OUT/libminhook.a" "$OUT/buffer.o" "$OUT/hook.o" "$OUT/trampoline.o" "$OUT/hde64.o"
echo "built $OUT/libminhook.a"
