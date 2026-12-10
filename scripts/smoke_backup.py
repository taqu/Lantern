"""Exercise offline recovery from an extracted Windows or Linux server archive."""

from contextlib import closing
import argparse
from html import unescape
from http.cookiejar import CookieJar
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import sqlite3
import subprocess
from tempfile import TemporaryDirectory
from urllib.request import HTTPCookieProcessor, ProxyHandler, build_opener
import zipfile

from smoke_release import (
    NoRedirect, completed_crawl, enqueue_file_crawl, eventually, initialize, launch,
    read_secret, request, require, save_diagnostics,
)


WINDOWS = os.name == "nt"
SUFFIX = ".exe" if WINDOWS else ""


def verify_migration(package, work):
    legacy = work / "旧 Lantern storage"
    destination = work / "移行 Lantern storage"
    for name in ("config", "database", "keys", "secrets", "meilisearch"):
        (legacy / name).mkdir(parents=True, exist_ok=True)
    (legacy / "config" / "appsettings.json").write_text("{}", encoding="utf-8")
    (legacy / "appsettings.json").write_text("{}", encoding="utf-8")
    database = legacy / "database" / "lantern.db"
    database.write_bytes(b"migration fixture")
    if WINDOWS:
        command = ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
                   str(package / "Migrate-Lantern.ps1"), "-LegacyRoot", str(legacy),
                   "-DestinationRoot", str(destination)]
        flag = "-Confirm"
    else:
        command = [str(package / "migrate-lantern.sh"), "--legacy-root", str(legacy), "--dest-root", str(destination)]
        flag = "--confirm"
    subprocess.run(command, cwd=work, check=True, capture_output=True, timeout=30)
    require(not destination.exists(), "Migration preview modified the destination")
    subprocess.run([*command, flag], cwd=work, check=True, capture_output=True, timeout=30)
    require((destination / "data" / "lantern" / "lantern.db").read_bytes() == database.read_bytes(),
            "Migration did not preserve both database copies")


def offline(package, action, archive, work, env, error=None):
    if WINDOWS:
        command = ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
                   str(package / "scripts" / ("Backup-Lantern.ps1" if action == "backup" else "Restore-Lantern.ps1")),
                   "-Stopped", "-Archive", str(archive)]
    else:
        command = [str(package / "app" / "Lantern.Web"), action, "--portable", "--stopped", str(archive)]
    result = subprocess.run(command, cwd=work, env=env, capture_output=True, text=True, timeout=90)
    if error is None:
        require(result.returncode == 0, f"{action} failed with code {result.returncode}: {result.stderr.strip()}")
    else:
        require(result.returncode != 0 and error in result.stderr,
                f"{action} should fail with {error!r}, got {result.returncode}: {result.stderr.strip()}")
    return result.stdout


def edit_archive(original, destination, edit):
    with zipfile.ZipFile(original) as source, zipfile.ZipFile(destination, "w") as output:
        files = {name: source.read(name) for name in source.namelist()}
        manifest = json.loads(files.pop("backup-manifest.json"))
        edit(files, manifest)
        for name, data in files.items():
            output.writestr(name, data)
        output.writestr("backup-manifest.json", json.dumps(manifest))


def login(client, url, password):
    code, _, page = request(client, url + "/account/login")
    require(code == 200, "Cannot open restored login page")
    token = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', page)
    require(token, "Login page missing the request token")
    code, headers, _ = request(client, url + "/account/sign-in", form={
        "username": "admin", "password": password, "__RequestVerificationToken": unescape(token[1])
    })
    require(code == 302 and headers.get("Location") == "/admin", "Restored administrator login failed")


def smoke(package, work, credentials):
    verify_migration(package, work)
    source = work / "Lantern 元 copy"
    restored = work / "Lantern 復元 copy"
    shutil.copytree(package, source)
    shutil.copytree(package, restored)
    config_path = source / "config" / "appsettings.json"
    recovered_config = restored / "config" / "appsettings.json"
    require(not config_path.exists(), "Use a fresh release extraction")
    password = secrets.token_urlsafe(24)
    credentials.add(password)
    env = {key: value for key, value in os.environ.items()
           if not key.upper().startswith(("MEILI_", "LANTERN_", "DOTNET_ENVIRONMENT", "ASPNETCORE_"))}
    env.update(LANTERN_ADMIN_USERNAME="admin", LANTERN_ADMIN_PASSWORD=password)
    config, master = initialize(source / "app" / f"Lantern.Web{SUFFIX}", env, work, config_path,
                                "外部 source storage", credentials)
    env.pop("LANTERN_ADMIN_USERNAME")
    env.pop("LANTERN_ADMIN_PASSWORD")
    database = Path(config["Storage"]["DatabasePath"])
    config_path.write_text(json.dumps(config), encoding="utf-8")
    ignored_override = work / "provider-order.sqlite"
    env["Storage__DatabasePath"] = str(ignored_override)
    url = config["Urls"]
    client = build_opener(ProxyHandler({}), NoRedirect(), HTTPCookieProcessor(CookieJar()))

    def ready():
        code, _, body = request(client, url + "/api/health")
        return code == 200 and json.loads(body)["components"]["meilisearch"] == "ready"

    corpus = work / "offline corpus"
    corpus.mkdir()
    marker = "RecoveryRoundTrip"
    (corpus / "recovery.txt").write_text(f"{marker} searchable document.", encoding="utf-8")
    archive = work / "backup 日本語.zip"
    with launch(source / "app" / f"Lantern.Web{SUFFIX}", env, work / "source.log",
                "Original deployment", "crawl and refuse a backup while running", "--portable") as process:
        eventually(ready, process)
        require(not ignored_override.exists(), "The environment unexpectedly overrode package configuration")
        offline(source, "backup", archive, work, env, "Cannot lock Lantern storage")
        _, job = enqueue_file_crawl(database, corpus)
        eventually(lambda: completed_crawl(database, job), process)
        eventually(lambda: marker in request(client, url + "/search?q=" + marker)[2], process)

    output = offline(source, "backup", archive, work, env)
    require(read_secret(master) not in output, "Backup printed the master key")
    require(archive.is_file(), "Backup did not create an artifact")
    if not WINDOWS:
        require(archive.stat().st_mode & 0o777 == 0o600, "Backup archive is not private")

    env["LANTERN_STORAGE_ROOT"] = str(work / "外部 restored storage")
    unsafe, damaged, incompatible = (work / name for name in ("unsafe.zip", "damaged.zip", "old.zip"))
    truncated = work / "truncated.zip"
    truncated.write_bytes(b"incomplete ZIP")
    edit_archive(archive, unsafe, lambda files, _: files.update({"../escape.txt": b"unsafe"}))
    edit_archive(archive, damaged, lambda files, _: files.update({"database.db": b"corrupt"}))
    edit_archive(archive, incompatible, lambda _, manifest: manifest.update(FormatVersion=99))
    for candidate, message in ((truncated, "archive integrity"), (unsafe, "unsafe archive path"), (damaged, "integrity verification"),
                               (incompatible, "same Lantern release")):
        offline(restored, "restore", candidate, work, env, message)
        require(not recovered_config.exists(), "Failed restore published a configuration")
        require(not (Path(env["LANTERN_STORAGE_ROOT"]) / "recovered").exists(), "Failed restore published data")
    if WINDOWS:
        unreadable = work / "unreadable.zip"
        def bad_windows_key(files, manifest):
            key = b"dpapi:Y2FuJ3QgZGVjcnlwdCB0aGlz"
            files["master-key.txt"] = key
            manifest["Files"]["master-key.txt"] = hashlib.sha256(key).hexdigest().upper()
        edit_archive(archive, unreadable, bad_windows_key)
        offline(restored, "restore", unreadable, work, env, "Windows secrets could not be opened")
        require(not recovered_config.exists(), "Undecryptable backup published a configuration")

    offline(restored, "restore", archive, work, env)
    offline(restored, "restore", archive, work, env, "fresh, uninitialized")
    recovered = Path(env["LANTERN_STORAGE_ROOT"]) / "recovered"
    require((recovered / "master-key.txt").read_bytes() == master.read_bytes(), "Master key changed")
    if not WINDOWS:
        require((recovered / "master-key.txt").stat().st_mode & 0o777 == 0o600, "Restored secret is not private")
        require((recovered / "secrets").stat().st_mode & 0o777 == 0o700, "Restored secret directory is not private")
    with closing(sqlite3.connect(recovered / "database.db")) as connection:
        require(connection.execute("PRAGMA integrity_check").fetchone() == ("ok",), "Restored SQLite is corrupt")
    with launch(restored / "app" / f"Lantern.Web{SUFFIX}", env, work / "restored.log",
                "Restored deployment", "sign in and search the recovered index", "--portable") as process:
        eventually(ready, process)
        login(client, url, password)
        eventually(lambda: marker in request(client, url + "/search?q=" + marker)[2], process)
    print("Recovery smoke passed.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    parser.add_argument("--diagnostics-dir", type=Path)
    args = parser.parse_args()
    if args.diagnostics_dir:
        args.diagnostics_dir.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(prefix="lantern-release-recovery-") as path:
        work = Path(path)
        credentials = set()
        failed = True
        try:
            smoke(args.package.resolve(), work, credentials)
            failed = False
        finally:
            exposed = save_diagnostics(work, args.diagnostics_dir, credentials, failed)
            if not failed:
                require(not exposed, "A recovery smoke log contained a credential")
