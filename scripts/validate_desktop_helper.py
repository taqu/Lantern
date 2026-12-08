"""Validate Lantern Desktop Helper packages (contents, permissions, manifest and checksum)."""

import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import stat
import tarfile
import zipfile


EXTENSIONS = {"win-x64": ".zip", "linux-x64": ".tar.gz"}
ROOT = "lantern-desktop-helper"
COMMON_FILES = {"README.md", "LICENSE", "VERSION", "manifest.json", "config.example.json"}
PLATFORM_FILES = {
    "win-x64": {"lantern-helper.exe", "install.ps1", "uninstall.ps1", "lantern.ico"},
    "linux-x64": {"lantern-helper", "install.sh", "uninstall.sh", "lantern.svg",
                  "lantern-desktop-helper.desktop.example"},
}
LINUX_EXECUTABLES = {"lantern-helper", "install.sh", "uninstall.sh"}
# The Helper is a single self-contained file: server components must never be packaged with it.
FORBIDDEN = re.compile(r"(^|/)(Lantern\.Web|meilisearch|appsettings[^/]*\.json|.*\.gguf|.*\.pdb)$", re.IGNORECASE)


def package_name(version, runtime):
    return f"{ROOT}-{version}-{runtime}{EXTENSIONS[runtime]}"


def check_files(files, read, version, runtime, commit=None):
    """files maps a package-relative path to (size, mode, member)."""
    missing = sorted(n for n in COMMON_FILES | PLATFORM_FILES[runtime] if n not in files or files[n][0] == 0)
    if missing:
        raise ValueError(f"Missing or empty required entries: {', '.join(missing)}")
    unexpected = sorted(n for n in files if n not in COMMON_FILES | PLATFORM_FILES[runtime])
    if unexpected:
        raise ValueError(f"Unexpected entries: {', '.join(unexpected)}")
    if forbidden := [n for n in files if FORBIDDEN.search(n)]:
        raise ValueError(f"Forbidden entries: {', '.join(forbidden)}")
    if runtime == "linux-x64":
        for name in sorted(LINUX_EXECUTABLES):
            if not files[name][1] & stat.S_IXUSR:
                raise ValueError(f"Missing executable permission: {name}")
            if files[name][1] & (stat.S_IWGRP | stat.S_IWOTH):
                raise ValueError(f"Group or world writable: {name}")
        if not read(files["lantern-helper"][2]).startswith(b"\x7fELF"):
            raise ValueError("lantern-helper is not an ELF executable")
    else:
        if not read(files["lantern-helper.exe"][2]).startswith(b"MZ"):
            raise ValueError("lantern-helper.exe is not a Windows executable")
    if read(files["VERSION"][2]).decode("utf-8-sig").strip() != version:
        raise ValueError(f"Packaged VERSION must equal {version}")
    manifest = json.loads(read(files["manifest.json"][2]).decode("utf-8-sig"))
    if (manifest.get("product"), manifest.get("version"), manifest.get("runtime"), manifest.get("protocolVersion")) != (
            "Lantern Desktop Helper", version, runtime, 1):
        raise ValueError(f"Package manifest disagrees with {version} {runtime}")
    if commit and not commit.startswith(manifest.get("commit") or "-"):
        raise ValueError(f"Package manifest disagrees with commit {commit}")
    sample = json.loads(read(files["config.example.json"][2]).decode("utf-8-sig"))
    if sample.get("version") != 1 or not isinstance(sample.get("trustedServers"), list):
        raise ValueError("config.example.json is not a Helper configuration")


def relative_entries(members):
    files, seen = {}, set()
    for name, is_dir, is_file, size, mode, member in members:
        path = PurePosixPath(name.rstrip("/"))
        if (path.is_absolute() or ".." in path.parts or "\\" in name or ":" in name
                or not path.parts or path.parts[0] != ROOT or not (is_dir or is_file)):
            raise ValueError(f"Unsafe archive entry: {name}")
        relative = PurePosixPath(*path.parts[1:]).as_posix() if len(path.parts) > 1 else ""
        if relative in seen:
            raise ValueError(f"Duplicate archive entry: {name}")
        seen.add(relative)
        if not is_dir:
            files[relative] = (size, mode, member)
    return files


def validate_package(directory, version, runtime, commit=None):
    archive = directory / package_name(version, runtime)
    checksum = archive.with_name(archive.name + ".sha256")
    for path in (archive, checksum):
        if not path.is_file() or path.stat().st_size == 0:
            raise ValueError(f"Missing or empty file: {path}")
    fields = checksum.read_text(encoding="utf-8-sig").split()
    with archive.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    if len(fields) != 2 or fields[1] != archive.name or fields[0].lower() != digest:
        raise ValueError(f"SHA-256 or filename mismatch in {checksum}")
    if runtime == "win-x64":
        with zipfile.ZipFile(archive) as package:
            files = relative_entries((m.filename, m.is_dir(),
                                      not m.is_dir() and not stat.S_ISLNK(m.external_attr >> 16),
                                      m.file_size, 0, m) for m in package.infolist())
            check_files(files, package.read, version, runtime, commit)
            if bad := package.testzip():
                raise ValueError(f"Corrupted ZIP entry: {bad}")
    else:
        with tarfile.open(archive, "r:gz") as package:
            files = relative_entries((m.name, m.isdir(), m.isfile(), m.size, m.mode, m) for m in package)

            def read(member):
                with package.extractfile(member) as stream:
                    return stream.read()

            check_files(files, read, version, runtime, commit)
    return archive, checksum


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--directory", type=Path, default=Path("artifacts/release"))
    parser.add_argument("--version", required=True)
    parser.add_argument("--runtime", choices=EXTENSIONS, nargs="+", default=list(EXTENSIONS))
    parser.add_argument("--commit")
    parser.add_argument("--github-release", type=Path, help="JSON response from GitHub's get-release API")
    args = parser.parse_args()
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", args.version):
        parser.error("expected --version MAJOR.MINOR.PATCH")
    try:
        paths = []
        for runtime in args.runtime:
            for path in validate_package(args.directory, args.version, runtime, args.commit):
                paths.append(path)
                print(f"Validated {path} ({path.stat().st_size} bytes)")
        if args.github_release:
            from validate_release import validate_github_release
            validate_github_release(json.loads(args.github_release.read_text(encoding="utf-8")), args.version, paths)
    except (OSError, ValueError, TypeError, KeyError, EOFError, zipfile.BadZipFile, tarfile.TarError) as error:
        parser.exit(1, f"Desktop Helper package validation failed: {error}\n")


if __name__ == "__main__":
    main()
