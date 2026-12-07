#!/usr/bin/env python3
# The loader source's identity: SHA-256 of a .cpp with whitespace collapsed, so a comment reflow doesn't
# change it. build.sh bakes it into the .asi (RDR2COOP_SRC) and tools/pack-release.py refuses to pack
# when the installed loader's doesn't match: a release would otherwise ship a loader built before the
# last change to it.
import hashlib, sys


def source_hash(path):
    data = open(path, "rb").read().decode("utf-8", "replace")
    return hashlib.sha256(" ".join(data.split()).encode()).hexdigest()


if __name__ == "__main__":
    print(source_hash(sys.argv[1]))
