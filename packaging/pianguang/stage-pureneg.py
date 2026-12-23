"""Stage the upstream's pinned macOS dust release alongside the app."""
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys

root = Path(__file__).resolve().parents[2]
destination = Path(sys.argv[1])
destination.mkdir(parents=True, exist_ok=True)
override = os.environ.get("PIANGUANG_PURENEG_ASSETS")
services = root / "src/OpenRevelare.Gui/Services"
component = (services / "PureNegComponent.cs").read_text()
package = (services / "PureNegRuntimePackage.cs").read_text()

def capture(pattern, source):
    match = re.search(pattern, source)
    if not match:
        raise ValueError(f"Upstream PURE Neg packaging changed: {pattern}")
    return match[1]

release = capture(r'internal const string Release = "([^"]+)"', package)
revision = capture(r'internal const string Revision = "([0-9a-f]+)"', component)
node = capture(r'private const string NodeVersion = "([^"]+)"', component)
node_hash = capture(r'\("darwin-arm64", "([0-9a-f]{64})"\)', component)
engine_hash = capture(r'"engine-sources.zip", archive,\s*"([0-9a-f]{64})"', component)
base = f"https://github.com/Toshihiko-Lin/openrevelare-models/releases/download/{release}"

def stage(name, checksum=None, size=None):
    if not re.fullmatch(r"[A-Za-z0-9._-]+", name) or name in (".", ".."):
        raise ValueError("Invalid PURE Neg asset name")
    output = destination / name
    if override:
        shutil.copyfile(Path(override) / name, output)
    else:
        subprocess.run(["curl", "--fail", "--location", "--silent", "--show-error", "--retry", "2",
                        "--max-time", "120", "--output", str(output), f"{base}/{name}"], check=True)
    if size is not None and output.stat().st_size != size:
        raise ValueError(f"Invalid PURE Neg asset length: {name}")
    if checksum and hashlib.sha256(output.read_bytes()).hexdigest() != checksum:
        raise ValueError(f"Invalid PURE Neg asset checksum: {name}")
    return output

index = json.loads(stage("components.json", "5f5e95295a0f8a6c5b45a6bba5b8bdf6e2fcd295144dba8ff5ab2d561ed9e47e").read_text())
runtime = index["platforms"]["osx-arm64"]
if index["revision"] != revision or runtime["modelFormat"] != "coreml":
    raise ValueError("PURE Neg model version differs from the upstream integration")
stage(runtime["file"], runtime["sha256"], runtime["size"])
stage(f"node-{node}-darwin-arm64.tar.gz", node_hash)
stage("engine-sources.zip", engine_hash)
