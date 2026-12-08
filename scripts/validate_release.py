"""Validate Lantern release packages and the assets attached to a GitHub draft."""

import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import stat
import tarfile
import zipfile


EXTENSIONS = {"win-x64": ".zip", "linux-x64": ".tar.gz"}
COMMON_FILES = {
    "VERSION", "LICENSE", "manifest.json", "config/appsettings.example.json",
    "docs/INSTALL.md", "docs/deployment.ja.md", "docs/administration.md", "app/Lantern.Web.dll",
    "app/Lantern.Web.runtimeconfig.json", "app/Lantern.Web.deps.json",
    "app/wwwroot/app.css", "app/LlamaPure.dll", "bin/meilisearch/LICENSE",
}
LINUX_EXECUTABLES = {"app/Lantern.Web", "bin/meilisearch/meilisearch", "start-lantern.sh"}
PLATFORM_FILES = {
    "win-x64": {"app/Lantern.Web.exe", "start-lantern.ps1", "reset-admin.ps1",
                "bin/meilisearch/meilisearch.exe", "app/hostfxr.dll", "app/llama.dll", "app/ggml.dll"},
    "linux-x64": LINUX_EXECUTABLES | {"app/libhostfxr.so", "app/libllama.so", "app/libggml.so",
                                    "app/libggml.so.1", "app/libggml-base.so.1", "app/libggml-cpu.so.1"},
}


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


def check_entries(files, read, version, runtime, commit):
    missing = sorted(name for name in COMMON_FILES | PLATFORM_FILES[runtime]
                     if name not in files or files[name][0] == 0)
    if missing:
        raise ValueError(f"Missing or empty required entries: {', '.join(missing)}")
    if runtime == "linux-x64":
        for name in sorted(LINUX_EXECUTABLES):
            if not files[name][1] & stat.S_IXUSR:
                raise ValueError(f"Missing executable permission: {name}")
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


def sha256(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def validate_package(directory, version, runtime, commit=None):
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
            check_entries(files, package.read, version, runtime, commit)
            if bad_entry := package.testzip():
                raise ValueError(f"Corrupted ZIP entry: {bad_entry}")
    else:
        with tarfile.open(archive, "r:gz") as package:
            files = collect_entries((m.name, m.isdir(), m.isfile(), m.size, m.mode, m) for m in package)

            def read(member):
                with package.extractfile(member) as stream:
                    return stream.read()

            check_entries(files, read, version, runtime, commit)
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
    args = parser.parse_args()
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", args.version):
        parser.error("expected --version MAJOR.MINOR.PATCH")
    try:
        paths = []
        for runtime in args.runtime:
            files = validate_package(args.directory, args.version, runtime, args.commit)
            paths.extend(files)
            for path in files:
                print(f"Validated {path} ({path.stat().st_size} bytes)")
        if args.github_release:
            validate_github_release(json.loads(args.github_release.read_text(encoding="utf-8")), args.version, paths)
    except (OSError, ValueError, TypeError, KeyError, EOFError, zipfile.BadZipFile, tarfile.TarError) as error:
        parser.exit(1, f"Release validation failed: {error}\n")


if __name__ == "__main__":
    main()
