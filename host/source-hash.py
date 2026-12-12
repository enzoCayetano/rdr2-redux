#!/usr/bin/env python3
# The loader's identity: SHA-256 of the loader's sources (RDR2Coop.cpp, hooks.h and MinHook's source and
# licence files) with whitespace collapsed, so a comment reflow doesn't change it. build.sh bakes it into
# the .asi (RDR2COOP_SRC) and tools/pack-release.py refuses to pack when the installed loader's doesn't
# match: a release would otherwise ship a loader built before the last change to it.
#   source-hash.py <file>              one file's hash
#   source-hash.py --loader <host_dir> the whole loader's hash
import hashlib, os, sys


def _text(path):
    with open(path, "rb") as f:
        return f.read().decode("utf-8", "replace")


def source_hash(path):
    return hashlib.sha256(" ".join(_text(path).split()).encode()).hexdigest()


def loader_hash(host_dir):
    files = [os.path.join(host_dir, "RDR2Coop.cpp"), os.path.join(host_dir, "hooks.h")]
    minhook = os.path.join(host_dir, "third_party", "minhook")
    for dirpath, dirnames, filenames in os.walk(minhook):
        dirnames[:] = [d for d in dirnames if not d.startswith(".") and d != "__pycache__"]
        for name in filenames:
            if name.startswith(".") or not name.endswith((".c", ".h", ".cpp", ".txt")):
                continue
            files.append(os.path.join(dirpath, name))
    # Sorted by relative path, so the walk's order doesn't matter.
    files[2:] = sorted(files[2:], key=lambda p: os.path.relpath(p, host_dir).replace(os.sep, "/"))
    h = hashlib.sha256()
    for path in files:
        rel = os.path.relpath(path, host_dir).replace(os.sep, "/")
        normalized = " ".join(_text(path).split())
        h.update(rel.encode() + b"\0" + normalized.encode() + b"\0")
    return h.hexdigest()


if __name__ == "__main__":
    if sys.argv[1] == "--loader":
        print(loader_hash(sys.argv[2]))
    else:
        print(source_hash(sys.argv[1]))
