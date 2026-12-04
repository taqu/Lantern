import hashlib
import io
import json
from pathlib import Path
import tarfile
import tempfile
import unittest
import zipfile

import validate_desktop_helper as v

VERSION = "1.2.3"
COMMIT = "0123456789abcdef0123456789abcdef01234567"


def contents(runtime, **overrides):
    files = {
        "README.md": b"# Helper", "LICENSE": b"MIT", "VERSION": VERSION.encode(),
        "manifest.json": json.dumps({"product": "Lantern Desktop Helper", "version": VERSION, "runtime": runtime,
                                     "protocolVersion": 1, "commit": COMMIT}).encode(),
        "config.example.json": b'{"version": 1, "trustedServers": []}',
    }
    if runtime == "win-x64":
        files.update({"lantern-helper.exe": b"MZ...", "install.ps1": b"#", "uninstall.ps1": b"#", "lantern.ico": b"ico"})
    else:
        files.update({"lantern-helper": b"\x7fELF...", "install.sh": b"#!", "uninstall.sh": b"#!", "lantern.svg": b"<svg/>",
                      "lantern-desktop-helper.desktop.example": b"[Desktop Entry]"})
    files.update(overrides)
    return {k: val for k, val in files.items() if val is not None}


def write(directory, runtime, files, modes=None, root=v.ROOT):
    archive = directory / v.package_name(VERSION, runtime)
    if runtime == "win-x64":
        with zipfile.ZipFile(archive, "w") as z:
            for name, data in files.items():
                z.writestr(f"{root}/{name}", data)
    else:
        with tarfile.open(archive, "w:gz") as t:
            for name, data in files.items():
                info = tarfile.TarInfo(f"{root}/{name}")
                info.size = len(data)
                info.mode = (modes or {}).get(name, 0o755 if name in v.LINUX_EXECUTABLES else 0o644)
                t.addfile(info, io.BytesIO(data))
    digest = hashlib.sha256(archive.read_bytes()).hexdigest()
    archive.with_name(archive.name + ".sha256").write_text(f"{digest}  {archive.name}\n")
    return archive


class ValidateDesktopHelperTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.dir = Path(self.tmp.name)

    def tearDown(self):
        self.tmp.cleanup()

    def test_valid_packages(self):
        for runtime in v.EXTENSIONS:
            write(self.dir, runtime, contents(runtime))
            v.validate_package(self.dir, VERSION, runtime, COMMIT)

    def test_missing_executable(self):
        write(self.dir, "win-x64", contents("win-x64", **{"lantern-helper.exe": None}))
        with self.assertRaisesRegex(ValueError, "Missing"):
            v.validate_package(self.dir, VERSION, "win-x64")

    def test_server_files_are_rejected(self):
        write(self.dir, "win-x64", contents("win-x64", **{"appsettings.json": b"{}"}))
        with self.assertRaisesRegex(ValueError, "Unexpected"):
            v.validate_package(self.dir, VERSION, "win-x64")

    def test_linux_permissions(self):
        write(self.dir, "linux-x64", contents("linux-x64"), modes={"lantern-helper": 0o644})
        with self.assertRaisesRegex(ValueError, "executable permission"):
            v.validate_package(self.dir, VERSION, "linux-x64")
        write(self.dir, "linux-x64", contents("linux-x64"), modes={"install.sh": 0o777})
        with self.assertRaisesRegex(ValueError, "writable"):
            v.validate_package(self.dir, VERSION, "linux-x64")

    def test_wrong_binary_format(self):
        write(self.dir, "linux-x64", contents("linux-x64", **{"lantern-helper": b"MZ windows"}))
        with self.assertRaisesRegex(ValueError, "ELF"):
            v.validate_package(self.dir, VERSION, "linux-x64")

    def test_version_and_commit(self):
        write(self.dir, "win-x64", contents("win-x64", VERSION=b"9.9.9"))
        with self.assertRaisesRegex(ValueError, "VERSION"):
            v.validate_package(self.dir, VERSION, "win-x64")
        write(self.dir, "win-x64", contents("win-x64"))
        with self.assertRaisesRegex(ValueError, "commit"):
            v.validate_package(self.dir, VERSION, "win-x64", "ffffffff")

    def test_unsafe_layout(self):
        write(self.dir, "win-x64", contents("win-x64"), root="other")
        with self.assertRaisesRegex(ValueError, "Unsafe"):
            v.validate_package(self.dir, VERSION, "win-x64")

    def test_checksum_mismatch(self):
        archive = write(self.dir, "win-x64", contents("win-x64"))
        archive.with_name(archive.name + ".sha256").write_text(f"{'0' * 64}  {archive.name}\n")
        with self.assertRaisesRegex(ValueError, "SHA-256"):
            v.validate_package(self.dir, VERSION, "win-x64")


if __name__ == "__main__":
    unittest.main()
