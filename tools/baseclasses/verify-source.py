"""Compare all local DirectShow C++ sources against the pinned upstream Git tree."""
import re
import subprocess
import sys
from pathlib import Path

REVISION = "3df37088fa2765bb5e1f8071220b492752c56727"
ROOT = "Samples/Win7Samples/multimedia/directshow/baseclasses/"
LOCAL = Path(__file__).resolve().parent
EXPECTED = {"dxmperf.h": 1, "refclock.h": 1, "streams.h": 28}


def git(*args):
    return subprocess.check_output(["git", "-C", sys.argv[1], *args])


def normalize(data):
    return data.replace(b"\r\n", b"\n").strip()


def main():
    if len(sys.argv) != 2:
        sys.exit("Usage: python verify-source.py PATH_TO_UPSTREAM_GIT_REPO")
    tree = git("ls-tree", "--name-only", REVISION + ":" + ROOT.rstrip("/"))
    upstream = {name.lower(): name for name in tree.decode().splitlines()}
    sources = sorted(p for p in LOCAL.iterdir() if p.suffix.lower() in (".h", ".cpp"))
    if len(sources) != 68:
        sys.exit("Unexpected source inventory")
    changes = {}
    for path in sources:
        source = git("show", REVISION + ":" + ROOT + upstream[path.name.lower()])
        actual = normalize(path.read_bytes()).split(b"\n")
        expected = normalize(source).split(b"\n")
        for index, (before, after) in enumerate(zip(expected, actual, strict=True), 1):
            if before == after:
                continue
            match = re.fullmatch(rb'#include "([^"]+)"(.*)', before)
            if (path.name not in EXPECTED or not match
                    or after != b"#include <" + match[1] + b">" + match[2]):
                sys.exit(f"Unexpected change at {path.name}:{index}")
            changes[path.name] = changes.get(path.name, 0) + 1
    if changes != EXPECTED:
        sys.exit(f"Unexpected include changes: {changes}")
    print(f"Verified {len(sources)} sources against {REVISION}. Include changes: {changes}")


if __name__ == "__main__":
    main()
