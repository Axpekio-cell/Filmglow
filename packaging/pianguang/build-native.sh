#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$ROOT"
[[ "$(uname -s):$(uname -m)" == Darwin:arm64 ]] || exit 1
export MACOSX_DEPLOYMENT_TARGET=14.0
bash packaging/libraw/build-unix.sh
bash packaging/macos/build-macos-presenter.sh
python3 packaging/compute/build.py
python3 packaging/heif/build.py

# The RAW recipe also fetches and checks the SHA-256 of the same Little CMS
# source tree. Compile its shared CMM with CLT to avoid the libtool object
# aggregator used by the upstream standalone recipe.
lcms="$ROOT/scratch/libraw-build-osx-arm64/_deps/lcms-src"
dest="$ROOT/native/osx-arm64"
clang -dynamiclib -O2 -mmacosx-version-min=14.0 -fvisibility=hidden \
    -DHAVE_FUNC_ATTRIBUTE_VISIBILITY -I "$lcms/include" "$lcms"/src/*.c \
    -install_name @loader_path/liblcms2.2.dylib -o "$dest/liblcms2.2.dylib"
codesign --force --sign - "$dest/liblcms2.2.dylib"
cp -p "$dest/liblcms2.2.dylib" "$dest/liblcms2.dylib"

python3 - "$dest" <<'PY'
from hashlib import sha256
import json
from pathlib import Path
import sys

destination = Path(sys.argv[1])
names = ["liblcms2.2.dylib", "liblcms2.dylib"]
manifest = {
    "schemaVersion": 1,
    "component": "Little CMS",
    "version": "2.19.1",
    "rid": "osx-arm64",
    "source": {
        "url": "https://github.com/mm2/Little-CMS/releases/download/lcms2.19.1/lcms2-2.19.1.tar.gz",
        "sha256": "bfc54f7bab59fbc921012014a8032e4cba4abd46db47d46b76416a8c0b2815c8",
    },
    "build": {
        "system": "clang",
        "flags": ["-dynamiclib", "-fvisibility=hidden", "-DHAVE_FUNC_ATTRIBUTE_VISIBILITY"],
    },
    "artifacts": [
        {"file": name, "sha256": sha256((destination / name).read_bytes()).hexdigest()}
        for name in names
    ],
}
(destination / "lcms2.manifest.json").write_text(json.dumps(manifest, indent=2) + "\n")
PY
