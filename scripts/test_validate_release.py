import io
import json
from pathlib import Path
import tarfile
import tempfile
import unittest
import zipfile

from validate_release import COMMON_FILES, EXTENSIONS, MANIFEST, PLATFORM_FILES, sha256, validate_github_release, validate_package


class ReleaseValidationTests(unittest.TestCase):
    version = "0.1.0"
    commit = "abcdef0123456789"

    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.directory = Path(temporary.name)

    def make_package(self, runtime="win-x64", *, remove=(), add=(), mode=0o755, version=None, docs=None):
        version = version or self.version
        archive = self.directory / f"Lantern-{version}-{runtime}{EXTENSIONS[runtime]}"
        meilisearch = MANIFEST["optional"][runtime]["meilisearch"]
        required = COMMON_FILES | PLATFORM_FILES[runtime] | {meilisearch, "bin/meilisearch/LICENSE"}
        files = dict.fromkeys((required | set(add)) - set(remove), b"content")
        if docs:
            files["docs/INSTALL.md"] = docs.encode("utf-8")
        files["VERSION"] = self.version.encode()
        if "config/appsettings.example.json" in files:
            files["config/appsettings.example.json"] = b"{}"
        files["manifest.json"] = json.dumps({
            "product": "Lantern", "version": self.version, "runtime": runtime,
            "commit": "abcdef0", "deployment": "self-contained", "buildTime": "2026-12-11T00:00:00Z",
            "components": {"dotnet": "10", "meilisearch": "1.57.0", "llamapure": "1.0.7", "embeddingModel": "granite.gguf"},
            "checksums": {"meilisearch": "ed7002b439e9ac845f22357d822bac1444730fbdb6016d3ec9432297b9ec9f73",
                          "embeddingModel": "not-included"},
        }).encode()
        if runtime == "win-x64":
            with zipfile.ZipFile(archive, "w") as package:
                for name, content in files.items():
                    package.writestr(name, content)
        else:
            with tarfile.open(archive, "w:gz") as package:
                for name, content in files.items():
                    entry = tarfile.TarInfo(name)
                    entry.mode = mode
                    entry.size = len(content)
                    package.addfile(entry, io.BytesIO(content))
        checksum = archive.with_name(archive.name + ".sha256")
        checksum.write_text(f"{sha256(archive)}  {archive.name}\n", encoding="ascii")
        return archive, checksum

    def validate(self, runtime="win-x64", *, directory=None):
        return validate_package(directory or self.directory, self.version, runtime, self.commit)

    def test_valid_windows_package(self):
        self.assertEqual(self.make_package(), self.validate())

    def test_multiple_targets(self):
        for runtime in EXTENSIONS:
            self.assertEqual(self.make_package(runtime), self.validate(runtime))

    def test_missing_archive(self):
        with self.assertRaisesRegex(ValueError, "Missing or empty release file"):
            self.validate()

    def test_empty_archive(self):
        archive, _ = self.make_package()
        archive.write_bytes(b"")
        with self.assertRaisesRegex(ValueError, "Missing or empty release file"):
            self.validate()

    def test_wrong_archive_name(self):
        self.make_package(version="1.0.0")
        with self.assertRaisesRegex(ValueError, "Lantern-0.1.0-win-x64.zip"):
            self.validate()

    def test_missing_required_contents(self):
        self.make_package(remove={"app/wwwroot/app.css"})
        with self.assertRaisesRegex(ValueError, "app/wwwroot/app.css"):
            self.validate()

    def test_unexpected_output_directory(self):
        self.make_package()
        with self.assertRaisesRegex(ValueError, "Missing or empty release file"):
            self.validate(directory=self.directory / "other")

    def test_linux_executable_permissions(self):
        self.make_package("linux-x64", mode=0o644)
        with self.assertRaisesRegex(ValueError, "Missing executable permission"):
            self.validate("linux-x64")

    def test_documented_script_paths_and_casing(self):
        for command in ("./start-Lantern.sh", "./scripts/start-lantern.sh", "./missing.sh", "./reset-admin.ps1"):
            with self.subTest(command=command):
                self.make_package("linux-x64", docs=f"```bash\n{command}\n```")
                with self.assertRaisesRegex(ValueError, "unsupported or missing release script"):
                    self.validate("linux-x64")

    def test_development_examples_are_not_release_requirements(self):
        self.make_package(docs="Source checkout: `scripts/setup-dev.ps1` <!-- source -->\n"
                               "```powershell source\n.\\scripts\\setup-dev.ps1\n```")
        self.validate()

    def test_missing_documented_script(self):
        self.make_package(remove={"scripts/Backup-Lantern.ps1"})
        with self.assertRaisesRegex(ValueError, "scripts/Backup-Lantern.ps1"):
            self.validate()

    def test_missing_bundled_search_license(self):
        self.make_package(remove={"bin/meilisearch/LICENSE"})
        with self.assertRaisesRegex(ValueError, "Missing Meilisearch license"):
            self.validate()

    def test_missing_versioned_linux_dependency(self):
        self.make_package("linux-x64", remove={"app/libggml-cpu.so.1"})
        with self.assertRaisesRegex(ValueError, r"app/libggml-cpu\.so\.1"):
            self.validate("linux-x64")

    def test_checksum_mismatch(self):
        _, checksum = self.make_package()
        checksum.write_text("wrong  Lantern-0.1.0-win-x64.zip\n", encoding="ascii")
        with self.assertRaisesRegex(ValueError, "SHA-256 or filename mismatch"):
            self.validate()

    def test_local_configuration_is_rejected(self):
        for name in ("app/appsettings.Development.Local.json", "app/appsettings.json",
                     "app/appsettings.Production.json", "config/appsettings.json", "config/.setup-pending",
                     "app/AppData/fixture.txt", "data/meilisearch/data.ms/lock.mdb", "data/lantern/lantern.db"):
            with self.subTest(name=name):
                self.make_package(add={name})
                with self.assertRaisesRegex(ValueError, "Local configuration or secrets"):
                    self.validate()

    def test_corrupt_archive_is_rejected_even_with_matching_checksum(self):
        archive, checksum = self.make_package()
        archive.write_bytes(b"broken archive")
        checksum.write_text(f"{sha256(archive)}  {archive.name}\n", encoding="ascii")
        with self.assertRaises(zipfile.BadZipFile):
            self.validate()

    def test_missing_or_empty_published_asset(self):
        files = self.make_package()
        release = {"tag_name": "v0.1.0", "draft": True, "assets": []}
        with self.assertRaisesRegex(ValueError, "Missing, incomplete"):
            validate_github_release(release, self.version, files)
        release["assets"] = [{"name": p.name, "size": 0, "state": "uploaded"} for p in files]
        with self.assertRaisesRegex(ValueError, "Missing, incomplete"):
            validate_github_release(release, self.version, files)

    def test_wrong_github_tag(self):
        files = self.make_package()
        with self.assertRaisesRegex(ValueError, "expected v0.1.0 draft"):
            validate_github_release({"tag_name": "v1.0.0", "draft": True, "assets": []}, self.version, files)

    def test_github_assets_match_local_files(self):
        files = self.make_package()
        assets = [{"name": p.name, "size": p.stat().st_size, "state": "uploaded",
                   "digest": f"sha256:{sha256(p)}"} for p in files]
        validate_github_release({"tag_name": "v0.1.0", "draft": True, "assets": assets}, self.version, files)
