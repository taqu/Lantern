"""Exercise the native launcher against an isolated, minimal release layout."""

import codecs
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]
WINDOWS = os.name == "nt"
TEMPLATE = codecs.BOM_UTF8 + (
    '{\r\n  "Security": {"RequireHttps": true}, "Title": "初期設定"\r\n}\r\n'
).encode()


class StartupTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if not WINDOWS:
            return
        temporary = tempfile.TemporaryDirectory()
        cls.addClassCleanup(temporary.cleanup)
        path = Path(temporary.name)
        source = path / "Fixture.cs"
        source.write_text("""
using System;
using System.IO;
class Fixture {
    static int Main(string[] args) {
        File.AppendAllText("../invocations", string.Join(" ", args) + "\\n");
        return args[0] == "setup" && File.Exists("../fail-setup") ? 9 : 0;
    }
}
""", encoding="utf-8")
        cls.fixture = path / "Lantern.Web.exe"
        compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
        subprocess.run([str(compiler), "/nologo", f"/out:{cls.fixture}", str(source)], check=True)

    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.cwd = Path(temporary.name)
        self.install = self.cwd / "Lantern 日本語 test"
        app = self.install / "app"
        config = self.install / "config"
        app.mkdir(parents=True)
        config.mkdir()
        self.template = config / "appsettings.example.json"
        self.settings = config / "appsettings.json"
        self.template.write_bytes(TEMPLATE)
        self.invocations = self.install / "invocations"
        self.env = dict(os.environ)
        self.env.pop("LANTERN_STORAGE_ROOT", None)
        if WINDOWS:
            self.env["ProgramData"] = str(self.cwd / "program data")
            launcher = self.install / "start-lantern.ps1"
            shutil.copyfile(self.fixture, app / "Lantern.Web.exe")
            meili = self.install / "bin/meilisearch/meilisearch.exe"
            meili.parent.mkdir(parents=True)
            meili.touch()
            self.command = ["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(launcher)]
        else:
            launcher = self.install / "start-lantern.sh"
            app_exe = app / "Lantern.Web"
            app_exe.write_text(
                '#!/usr/bin/env bash\nprintf "%s\\n" "$*" >> ../invocations\n'
                'if [[ "$1" == setup && -f ../fail-setup ]]; then exit 9; fi\n',
                encoding="utf-8",
            )
            app_exe.chmod(0o755)
            self.command = ["bash", str(launcher)]
        shutil.copyfile(ROOT / launcher.name, launcher)

    def launch(self, *, success=True):
        result = subprocess.run(self.command, cwd=self.cwd, env=self.env, capture_output=True, timeout=20)
        output = (result.stdout + result.stderr).decode("utf-8", errors="replace")
        self.assertEqual(result.returncode == 0, success, output)
        return output

    def test_first_start_copies_template_and_later_starts_preserve_edits(self):
        self.assertIn("Created initial configuration", self.launch())
        self.assertEqual(self.settings.read_bytes(), TEMPLATE)
        self.assertEqual(self.invocations.read_text().splitlines(), ["setup --portable", "--portable"])
        edited = TEMPLATE.replace("初期設定".encode(), "保存済み".encode())
        self.settings.write_bytes(edited)
        timestamp = self.settings.stat().st_mtime_ns
        self.template.unlink()
        self.launch()
        self.assertEqual(self.settings.read_bytes(), edited)
        self.assertEqual(self.settings.stat().st_mtime_ns, timestamp)
        self.assertEqual(self.invocations.read_text().splitlines(), ["setup --portable", "--portable", "--portable"])

    def test_missing_template_stops_before_launch(self):
        self.template.unlink()
        self.assertIn("Cannot use configuration template", self.launch(success=False))
        self.assertFalse(self.settings.exists())
        self.assertFalse(self.invocations.exists())

    def test_invalid_template_stops_before_launch(self):
        for invalid in (b"{ broken", b"[]", b'{"Title":"\xff"}'):
            with self.subTest(invalid=invalid):
                self.template.write_bytes(invalid)
                self.assertIn("Cannot use configuration template", self.launch(success=False))
                self.assertFalse(self.settings.exists())
                self.assertFalse(self.invocations.exists())

    def test_invalid_existing_configuration_stops_before_launch(self):
        self.settings.write_bytes(b'{"Security":')
        self.assertIn("Cannot read configuration", self.launch(success=False))
        self.assertEqual(self.settings.read_bytes(), b'{"Security":')
        self.assertFalse(self.invocations.exists())

    def test_existing_configuration_supports_application_json_syntax(self):
        settings = b'// Local settings\n{"Security": {"RequireHttps": true,}, "Title": "https://host/*",}'
        self.settings.write_bytes(settings)
        self.launch()
        self.assertEqual(self.settings.read_bytes(), settings)
        self.assertEqual(self.invocations.read_text().splitlines(), ["--portable"])

    def test_write_error_stops_before_launch(self):
        self.settings.with_name(".setup-pending").mkdir()
        self.assertIn("Cannot create", self.launch(success=False))
        self.assertFalse(self.settings.exists())
        self.assertFalse(self.invocations.exists())

    def test_failed_setup_is_retried_without_recopied_settings(self):
        fail_setup = self.install / "fail-setup"
        fail_setup.touch()
        self.assertIn("Lantern setup failed", self.launch(success=False))
        self.assertEqual(self.invocations.read_text().splitlines(), ["setup --portable"])
        fail_setup.unlink()
        self.template.unlink()
        self.launch()
        self.assertEqual(self.settings.read_bytes(), TEMPLATE)
        self.assertEqual(self.invocations.read_text().splitlines(), ["setup --portable", "setup --portable", "--portable"])


if __name__ == "__main__":
    unittest.main()
