"""Assemble the pinned, offline Windows x64 modeling-asset runtime payload."""
import argparse
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import shutil
import tempfile
import urllib.request
import zipfile


SOURCE = Path(__file__).resolve().parent
REPO = SOURCE.parents[1]
CACHE = REPO / ".tools" / "python-runtime-cache"
DEFAULT_OUTPUT = REPO / "build" / "python-runtime-windows-x64"
SCRIPTS = ("manage_runtime.py", "check_runtime.py")
SDK = REPO / "tools" / "sdk" / "goprevis"
INVENTORY = "payload-files.json"


def digest(path):
    sha = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            sha.update(chunk)
    return sha.hexdigest()


def archive_for(artifact):
    name = artifact["url"].rsplit("/", 1)[-1]
    destination = CACHE / name
    if destination.is_file() and digest(destination) == artifact["sha256"]:
        return destination
    CACHE.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=CACHE) as work:
        partial = Path(work) / name
        with urllib.request.urlopen(artifact["url"], timeout=75) as src, partial.open("wb") as dest:
            shutil.copyfileobj(src, dest)
        if digest(partial) != artifact["sha256"]:
            raise ValueError(f"Upstream package digest mismatch: {name}")
        os.replace(partial, destination)
    return destination


def extract_prefix(archive, prefix, target):
    for entry in archive.infolist():
        if not entry.filename.startswith(prefix) or entry.is_dir():
            continue
        name = PurePosixPath(entry.filename[len(prefix):])
        if name.is_absolute() or ".." in name.parts or ":" in str(name) or "\\" in str(name):
            raise ValueError(f"Invalid package path {name}")
        path = target.joinpath(*name.parts)
        path.parent.mkdir(parents=True, exist_ok=True)
        with archive.open(entry) as source, path.open("wb") as output:
            shutil.copyfileobj(source, output)


def inventory(output):
    return {p.relative_to(output).as_posix(): digest(p) for p in sorted(output.rglob("*"))
            if p.is_file() and p != output / INVENTORY}


def runtime_manifest():
    """runtime.json with the digest of the SDK, so that Setup sees an SDK that changed as an environment to renew."""
    manifest = json.loads((SOURCE / "runtime.json").read_text(encoding="utf-8"))
    sha = hashlib.sha256()
    for file in sorted(SDK.glob("*.py")):
        sha.update(file.name.encode() + b"\0" + file.read_bytes().replace(b"\r\n", b"\n") + b"\0")
    manifest["sdk"] = sha.hexdigest()
    return manifest


def validate(output):
    if any(not (output / name).is_file() or digest(output / name) != digest(SOURCE / name) for name in SCRIPTS):
        return False
    try:
        if json.loads((output / "runtime.json").read_text(encoding="utf-8")) != runtime_manifest():
            return False
        recorded = json.loads((output / INVENTORY).read_text(encoding="utf-8"))
        return recorded["builder"] == digest(Path(__file__)) and recorded["files"] == inventory(output)
    except (OSError, KeyError, ValueError, TypeError):
        return False


def build(output):
    manifest = runtime_manifest()
    output.parent.mkdir(parents=True, exist_ok=True)
    if output.is_dir() and any(output.iterdir()) and not (output / INVENTORY).is_file():
        raise ValueError(f"Choose an empty destination or a previous GoPrevis runtime build: {output}")
    with tempfile.TemporaryDirectory(prefix=".goprevis-python-build-", dir=output.parent) as work:
        stage = Path(work) / "payload"
        wheelhouse = stage / "wheelhouse"
        wheelhouse.mkdir(parents=True)
        with zipfile.ZipFile(archive_for(manifest["base"])) as package:
            extract_prefix(package, "tools/", stage / "base")
        for lib in manifest["wheels"]:
            wheel = archive_for(lib)
            shutil.copyfile(wheel, wheelhouse / wheel.name)
            pkg, version = wheel.name.split("-")[:2]
            with zipfile.ZipFile(wheel) as package:
                extract_prefix(package, f"{pkg}-{version}.dist-info/licenses/", stage / "licenses" / pkg)
            if not any((stage / "licenses" / pkg).rglob("*")):
                raise ValueError(f"Missing third-party licenses in {wheel.name}")
        for name in SCRIPTS:
            shutil.copyfile(SOURCE / name, stage / name)
        (stage / "runtime.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
        shutil.copytree(SDK, stage / "sdk" / "goprevis", ignore=shutil.ignore_patterns("__pycache__"))
        base = stage / "base"
        for relative in ("python.exe", "LICENSE.txt", "Lib/venv/scripts/nt/venvlauncher.exe",
                         "vcruntime140.dll", "vcruntime140_1.dll"):
            if not (base / relative).is_file():
                raise ValueError(f"The pinned CPython package is missing {relative}.")
        record = {"builder": digest(Path(__file__)), "files": inventory(stage)}
        (stage / INVENTORY).write_text(json.dumps(record, sort_keys=True), encoding="utf-8")
        previous = Path(work) / "previous"
        if output.exists():
            output.rename(previous)
        try:
            stage.rename(output)
        except OSError:
            if previous.exists():
                previous.rename(output)
            raise


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=DEFAULT_OUTPUT)
    parser.add_argument("--verify-only", action="store_true")
    args = parser.parse_args()
    dest = args.output.resolve()
    if validate(dest):
        print(f"Verified Python runtime payload: {dest}")
    elif args.verify_only:
        parser.exit(1, f"Incomplete or stale private Python payload: {dest}\n")
    else:
        build(dest)
        print(f"Built Python runtime payload: {dest}")
