"""Repackage the upstream 1.2.1 assets with our compiled DLL; no game DLLs."""
import argparse
import hashlib
import json
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED

ROOT = Path(__file__).resolve().parent
UPSTREAM_SHA256 = "65a51e9a8542a0f60ebd1ccc030ee0e7f972318c4cbe96adf7dd416b18c7a266"
ASSETS = (
    "plugins/bettermachines",
    "plugins/Verta/BetterMachines/chemical-plant-mk2.verta",
    "plugins/Verta/BetterMachines/smelter-mk2.verta",
    "icon.png",
)

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("upstream_zip", type=Path)
parser.add_argument("build_dir", type=Path)
parser.add_argument("output_dir", type=Path)
args = parser.parse_args()
if hashlib.sha256(args.upstream_zip.read_bytes()).hexdigest() != UPSTREAM_SHA256:
    raise SystemExit("Unexpected upstream ZIP checksum; refusing to package")

manifest = json.loads((ROOT / "Config" / "manifest.json").read_text(encoding="utf-8"))
manifest["namespace"] = "SebastianJaworowicz"
version = manifest["version_number"]
name = f"BetterMachines-{version}.zip"
args.output_dir.mkdir(parents=True, exist_ok=True)

dll = (args.build_dir / "BetterMachines.dll").read_bytes()
(args.output_dir / "BetterMachines.dll").write_bytes(dll)
with ZipFile(args.upstream_zip) as upstream, ZipFile(args.output_dir / name, "w", ZIP_DEFLATED) as out:
    for asset in ASSETS:
        out.writestr(asset, upstream.read(asset))
    out.writestr("plugins/BetterMachines.dll", dll)
    pdb = args.build_dir / "BetterMachines.pdb"
    if pdb.is_file():
        out.writestr("plugins/BetterMachines.pdb", pdb.read_bytes())
    out.writestr("manifest.json", json.dumps(manifest, indent=2))
    out.writestr("README.md", "# BetterMachines - unofficial compatibility build\n\n"
                 "DSP 0.10.35.29659. Disable the original BetterMachines before installing this package. "
                 "Back up saves before testing. Original author: kremnev8 (limoka).\n\n"
                 + upstream.read("README.md").decode("utf-8-sig"))
    out.write(ROOT / "Staging" / "CHANGELOG.md", "CHANGELOG.md")
    out.write(ROOT.parents[2] / "LICENSE", "LICENSE")

with ZipFile(args.output_dir / name) as out:
    if out.testzip() is not None or out.read("plugins/BetterMachines.dll") != dll:
        raise SystemExit("Package integrity check failed")
print(args.output_dir / name)
