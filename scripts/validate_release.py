"""Validate Lantern release packages and the assets attached to a GitHub draft."""

import argparse
from datetime import datetime
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import stat
import tarfile
import zipfile

from stage_release import MANIFEST

EXTENSIONS = {"win-x64": ".zip", "linux-x64": ".tar.gz"}
COMMON_FILES = set(MANIFEST["required"]["common"] + MANIFEST["content"]["common"])
PLATFORM_FILES = {target: set(MANIFEST["required"][target] + MANIFEST["content"][target])
                  | (set(MANIFEST["executable"].get(target, ())) - {MANIFEST["optional"][target]["meilisearch"]})
                  for target in EXTENSIONS}
SCRIPT = re.compile(r"(?<![\w.])(?:\.{1,2}[/\\])?(?:[\w.-]+[/\\])*[\w-]+\.(?:ps1|sh|cmd|bat)\b", re.I)


def check_documentation(files, read, runtime):
    declared = {target: set(MANIFEST["content"][target]) for target in EXTENSIONS}
    for name in MANIFEST["documentation"]:
        fence = None
        for line_number, line in enumerate(read(files[name][2]).decode("utf-8-sig").splitlines(), 1):
            if line.startswith("```"):
                fence = None if fence is not None else line[3:].strip()
                continue
            if fence and "source" in fence.split() or "<!-- source -->" in line:
                continue
            for reference in SCRIPT.findall(line):
                path = reference.replace("\\", "/").removeprefix("./")
                target = {"ps1": "win-x64", "cmd": "win-x64", "bat": "win-x64", "sh": "linux-x64"}[path.rsplit(".", 1)[1].lower()]
                expected = {"powershell": "win-x64", "pwsh": "win-x64", "bash": "linux-x64", "sh": "linux-x64"}.get(fence)
                if (path not in declared[target] or expected and target != expected
                        or target == runtime and path not in files):
                    raise ValueError(f"{name}:{line_number}: unsupported or missing release script {reference}")


def collect_entries(members):
    files = {}
    seen = set()
    for name, is_directory, is_regular_file, size, mode, member in members:
        path = PurePosixPath(name)
        if not path.parts and is_directory:
            continue
        if (not path.parts or path.is_absolute() or ".." in path.parts
                or "\\" in name or ":" in name or not (is_directory or is_regular_file)):
            raise ValueError(f"Unsafe archive entry: {name}")
        relative = path.as_posix()
        if relative in seen:
            raise ValueError(f"Duplicate archive entry: {relative}")
        seen.add(relative)
        if is_directory:
            continue
        basename = path.name.lower()
        directories = {part.lower() for part in path.parts[:-1]}
        if (basename.startswith(".env")
                or (basename.startswith("appsettings") and basename.endswith(".json")
                    and relative != "config/appsettings.example.json")
                or directories.intersection({"secrets", "appdata", "data.ms", "dumps"})
                or basename.endswith((".db", ".db-shm", ".db-wal", ".sqlite", ".sqlite3", ".mdb"))
                or basename == ".setup-pending"):
            raise ValueError(f"Local configuration or secrets in archive: {relative}")
        files[relative] = (size, mode, member)
    return files


def check_entries(files, read, digest, version, runtime, commit, allow_without_meilisearch, source):
    missing = sorted(name for name in COMMON_FILES | PLATFORM_FILES[runtime]
                     if name not in files or files[name][0] == 0)
    if missing:
        raise ValueError(f"Missing or empty required entries: {', '.join(missing)}")
    if read(files["VERSION"][2]).decode("utf-8-sig").strip() != version:
        raise ValueError(f"Packaged VERSION must equal {version}")
    template = json.loads(read(files["config/appsettings.example.json"][2]).decode("utf-8-sig"))
    if not isinstance(template, dict):
        raise ValueError("Packaged configuration template must contain a JSON object")
    manifest = json.loads(read(files["manifest.json"][2]).decode("utf-8-sig"))
    if (manifest.get("product"), manifest.get("version"), manifest.get("runtime"),
            manifest.get("deployment")) != ("Lantern", version, runtime, "self-contained"):
        raise ValueError(f"Package manifest disagrees with {version} {runtime}")
    if commit:
        packaged_commit = manifest.get("commit", "")
        if not re.fullmatch(r"[0-9a-f]{7,40}", packaged_commit) or not commit.startswith(packaged_commit):
            raise ValueError(f"Package manifest disagrees with commit {commit}")
    components = manifest["components"]
    checksums = manifest["checksums"]
    if not all(isinstance(components.get(name), str) and components[name]
               for name in ("dotnet", "meilisearch", "llamapure", "embeddingModel")):
        raise ValueError("Missing component versions in package manifest")
    if not isinstance(manifest.get("buildTime"), str) or not manifest["buildTime"]:
        raise ValueError("Missing buildTime in package manifest")
    if datetime.fromisoformat(manifest["buildTime"].replace("Z", "+00:00")).tzinfo is None:
        raise ValueError("Package buildTime must have a timezone")
    for component, pattern in MANIFEST["optional"][runtime].items():
        candidates = [name for name in files if PurePosixPath(name).match(pattern) and name.startswith(pattern.split("*")[0])]
        value = checksums[component]
        if value == "not-included":
            if candidates or component == "meilisearch" and not allow_without_meilisearch:
                raise ValueError(f"Unexpected inclusion or omission of {component}")
        elif len(candidates) != 1 or value.lower() != digest(files[candidates[0]][2]):
            raise ValueError(f"Missing component or checksum mismatch for {component}")
        elif component == "meilisearch" and not files.get("bin/meilisearch/LICENSE", (0,))[0]:
            raise ValueError("Missing Meilisearch license")
    for name in sorted(MANIFEST["executable"].get(runtime, ())):
        if name in files and not files[name][1] & stat.S_IXUSR:
            raise ValueError(f"Missing executable permission: {name}")
    check_documentation(files, read, runtime)
    if source:
        for name in MANIFEST["content"]["common"] + MANIFEST["content"][runtime] + ["config/appsettings.example.json"]:
            if read(files[name][2]) != (source / name).read_bytes():
                raise ValueError(f"Packaged file differs from the qualified source: {name}")


def sha256(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def validate_package(directory, version, runtime, commit=None, *, allow_without_meilisearch=False, source=None):
    archive = directory / f"Lantern-{version}-{runtime}{EXTENSIONS[runtime]}"
    checksum = archive.with_name(archive.name + ".sha256")
    for path in (archive, checksum):
        if not path.is_file() or path.stat().st_size == 0:
            raise ValueError(f"Missing or empty release file: {path}")
    fields = checksum.read_text(encoding="utf-8-sig").split()
    if len(fields) != 2 or fields[1] != archive.name or fields[0].lower() != sha256(archive):
        raise ValueError(f"SHA-256 or filename mismatch in {checksum}")
    if runtime == "win-x64":
        with zipfile.ZipFile(archive) as package:
            files = collect_entries((m.filename, m.is_dir(), not stat.S_ISLNK(m.external_attr >> 16),
                                     m.file_size, 0, m) for m in package.infolist())
            def digest(member):
                with package.open(member) as stream:
                    return hashlib.file_digest(stream, "sha256").hexdigest()

            check_entries(files, package.read, digest, version, runtime, commit, allow_without_meilisearch, source)
            if bad_entry := package.testzip():
                raise ValueError(f"Corrupted ZIP entry: {bad_entry}")
    else:
        with tarfile.open(archive, "r:gz") as package:
            files = collect_entries((m.name, m.isdir(), m.isfile(), m.size, m.mode, m) for m in package)

            def read(member):
                with package.extractfile(member) as stream:
                    return stream.read()

            def digest(member):
                with package.extractfile(member) as stream:
                    return hashlib.file_digest(stream, "sha256").hexdigest()

            check_entries(files, read, digest, version, runtime, commit, allow_without_meilisearch, source)
    return (archive, checksum)


def validate_github_release(release, version, paths):
    if release.get("tag_name") != f"v{version}" or release.get("draft") is not True:
        raise ValueError(f"GitHub Release is not the expected v{version} draft")
    assets = {asset["name"]: asset for asset in release["assets"]}
    for path in paths:
        asset = assets.get(path.name, {})
        if asset.get("size") != path.stat().st_size or asset.get("state") != "uploaded":
            raise ValueError(f"Missing, incomplete, or incorrectly sized GitHub Release asset: {path.name}")
        if asset.get("digest") and asset["digest"] != f"sha256:{sha256(path)}":
            raise ValueError(f"GitHub Release asset digest disagrees with {path.name}")
        print(f"GitHub Release asset verified: {path.name} ({asset['size']} bytes)")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--directory", type=Path, default=Path("artifacts/release"))
    parser.add_argument("--version", required=True)
    parser.add_argument("--runtime", choices=EXTENSIONS, nargs="+", default=list(EXTENSIONS))
    parser.add_argument("--commit", help="Expected tagged commit SHA")
    parser.add_argument("--github-release", type=Path, help="JSON response from GitHub's get-release API")
    parser.add_argument("--source", type=Path, help="Compare packaged static files with the qualified checkout")
    parser.add_argument("--allow-without-meilisearch", action="store_true", help="Allow a local test build without Meilisearch")
    args = parser.parse_args()
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", args.version):
        parser.error("expected --version MAJOR.MINOR.PATCH")
    try:
        paths = []
        for runtime in args.runtime:
            files = validate_package(args.directory, args.version, runtime, args.commit,
                                     allow_without_meilisearch=args.allow_without_meilisearch, source=args.source)
            paths.extend(files)
            for path in files:
                print(f"Validated {path} ({path.stat().st_size} bytes)")
        if args.github_release:
            validate_github_release(json.loads(args.github_release.read_text(encoding="utf-8")), args.version, paths)
    except (OSError, ValueError, TypeError, KeyError, EOFError, zipfile.BadZipFile, tarfile.TarError) as error:
        parser.exit(1, f"Release validation failed: {error}\n")


if __name__ == "__main__":
    main()
