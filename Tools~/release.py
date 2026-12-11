"""Build the VPM zip for the current package.json version and refresh the VCC listing.

Usage (from the repo root):  python "Tools~/release.py"
Writes  build~/dev.inklink.tattoo-<ver>.zip  and  build~/index.json
(the listing keeps every older version found on the live listing).
Then upload the zip to the GitHub release and push index.json to gh-pages.
"""
import hashlib, json, subprocess, sys, zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
REPO = "xXAshkaXx/InkLink"
LISTING_URL = "https://xxashkaxx.github.io/InkLink/index.json"
SKIP_PREFIX = (".github/", "Tools~/", "build~/", "Docs~/")
SKIP_FILES = {".gitignore"}

pkg = json.loads((ROOT / "package.json").read_text(encoding="utf-8"))
ver = pkg["version"]
name = pkg["name"]
zip_name = f"{name}-{ver}.zip"
zip_url = f"https://github.com/{REPO}/releases/download/v{ver}/{zip_name}"
if pkg.get("url") != zip_url:
    sys.exit(f"package.json url must be {zip_url}")

files = subprocess.run(["git", "ls-files"], cwd=ROOT, capture_output=True, text=True, check=True).stdout.split("\n")
files = [f for f in files if f and not f.startswith(SKIP_PREFIX) and f not in SKIP_FILES]

out = ROOT / "build~"
out.mkdir(exist_ok=True)
zpath = out / zip_name
with zipfile.ZipFile(zpath, "w", zipfile.ZIP_DEFLATED) as z:
    for f in files:
        z.write(ROOT / f, f)
sha = hashlib.sha256(zpath.read_bytes()).hexdigest()

# curl, not urllib: some Python installs lack the CA chain for github.io.
r = subprocess.run(["curl", "-sSfL", LISTING_URL], capture_output=True, text=True)
if r.returncode == 0:
    listing = json.loads(r.stdout)
elif "--new" in sys.argv:
    listing = None
else:
    sys.exit(f"could not fetch {LISTING_URL} (run with --new only for the very first listing)")
if not listing:
    listing = {
        "name": "InkLink",
        "id": "io.github.xxashkaxx.inklink",
        "url": LISTING_URL,
        "author": "xXAshkaXx",
        "packages": {},
    }
entry = dict(pkg)
entry["zipSHA256"] = sha
listing["packages"].setdefault(name, {"versions": {}})["versions"][ver] = entry
(out / "index.json").write_text(json.dumps(listing, indent=2), encoding="utf-8")
print(f"{zpath}  ({len(files)} files, sha256 {sha})")
