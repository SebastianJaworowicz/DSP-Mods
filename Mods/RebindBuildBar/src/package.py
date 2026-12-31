"""Package our DLL with the original RebindBuildBar 1.0.7 UI assets."""
import argparse
import json
from pathlib import Path, PurePosixPath
from zipfile import ZipFile, ZIP_DEFLATED

ROOT = Path(__file__).resolve().parent
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("upstream_zip", type=Path)
parser.add_argument("build_dir", type=Path)
parser.add_argument("output_dir", type=Path)
args = parser.parse_args()
args.output_dir.mkdir(parents=True, exist_ok=True)
manifest = json.loads((ROOT / "Config/manifest.json").read_text(encoding="utf-8"))
dll = (args.build_dir / "RebindBuildBar.dll").read_bytes()
package = args.output_dir / f"RebindBuildBar-{manifest['version_number']}.zip"
with ZipFile(args.upstream_zip) as upstream:
    original = json.loads(upstream.read("manifest.json").decode("utf-8-sig"))
    if original["name"] != "RebindBuildBar" or original["version_number"] != "1.0.7":
        raise SystemExit("Unexpected upstream package")
    bundles = [name for name in upstream.namelist() if PurePosixPath(name).name == "rebindbarbundle"]
    if len(bundles) != 1:
        raise SystemExit("Expected exactly one original UI bundle")
    bundle = upstream.read(bundles[0])
    if not bundle.startswith(b"Unity"):
        raise SystemExit("Invalid Unity asset bundle")
    with ZipFile(package, "w", ZIP_DEFLATED) as out:
        out.writestr("plugins/rebindbarbundle", bundle)
        out.writestr("plugins/RebindBuildBar.dll", dll)
        out.writestr("icon.png", upstream.read("icon.png"))
        out.writestr("manifest.json", json.dumps(manifest, indent=2))
        for name in ("README.md", "CHANGELOG.md"):
            out.write(ROOT / "Config" / name, name)
        out.write(ROOT.parents[2] / "LICENSE", "LICENSE")
with ZipFile(package) as out:
    if out.testzip() is not None or out.read("plugins/RebindBuildBar.dll") != dll:
        raise SystemExit("Package integrity check failed")
print(package)
