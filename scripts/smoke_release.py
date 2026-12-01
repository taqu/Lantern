"""Exercise an extracted Lantern release with isolated data and bundled Meilisearch."""

import argparse
import ctypes
from ctypes import CDLL, wintypes
from contextlib import contextmanager
from http.cookiejar import CookieJar
from http.client import HTTPConnection
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import signal
import socket
import ssl
import subprocess
import tempfile
from threading import Thread
import time
from html import unescape
from urllib.error import HTTPError, URLError
from urllib.parse import urlencode
from urllib.request import HTTPRedirectHandler, HTTPSHandler, HTTPCookieProcessor, ProxyHandler, Request, build_opener


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def request(client, url, *, form=None, payload=None, method=None, headers=None):
    headers = dict(headers or {})
    if form is not None:
        body = urlencode(form).encode()
        headers["Content-Type"] = "application/x-www-form-urlencoded"
    elif payload is not None:
        body = json.dumps(payload).encode()
        headers["Content-Type"] = "application/json"
    else:
        body = None
    try:
        response = client.open(Request(url, body, headers, method=method), timeout=10)
    except HTTPError as error:
        response = error
    with response:
        return response.code, response.headers, response.read().decode()


def port():
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        return listener.getsockname()[1]


def eventually(check, process, timeout=60):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if process.poll() is not None:
            raise RuntimeError(f"Lantern exited with code {process.returncode}")
        try:
            result = check()
            if result:
                return result
        except (URLError, ConnectionError, TimeoutError):
            pass
        time.sleep(0.25)
    raise TimeoutError("Release smoke check timed out")


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def scenario(name, expectation):
    print(f"[SMOKE] {name} | expected {expectation}", flush=True)


class WindowsJob:
    """Track descendants even if Lantern exits before cleanup begins."""

    def __init__(self, process):
        kernel = ctypes.WinDLL("kernel32", use_last_error=True)
        signatures = {
            "CreateJobObjectW": ([wintypes.LPVOID, wintypes.LPCWSTR], wintypes.HANDLE),
            "AssignProcessToJobObject": ([wintypes.HANDLE, wintypes.HANDLE], wintypes.BOOL),
            "QueryInformationJobObject": (
                [wintypes.HANDLE, ctypes.c_int, wintypes.LPVOID, wintypes.DWORD, wintypes.LPVOID],
                wintypes.BOOL),
            "TerminateJobObject": ([wintypes.HANDLE, wintypes.UINT], wintypes.BOOL),
            "CloseHandle": ([wintypes.HANDLE], wintypes.BOOL),
        }
        for name, (arguments, result) in signatures.items():
            function = getattr(kernel, name)
            function.argtypes, function.restype = arguments, result
        self.kernel = kernel
        self.handle = kernel.CreateJobObjectW(None, None)
        if not self.handle:
            raise ctypes.WinError(ctypes.get_last_error())
        if not kernel.AssignProcessToJobObject(self.handle, int(process._handle)):
            error = ctypes.WinError(ctypes.get_last_error())
            self.close()
            raise error

    def active(self):
        class Accounting(ctypes.Structure):
            _fields_ = [("times", ctypes.c_int64 * 4), ("page_faults", wintypes.DWORD),
                        ("total_processes", wintypes.DWORD), ("active_processes", wintypes.DWORD),
                        ("terminated_processes", wintypes.DWORD)]

        accounting = Accounting()
        if not self.kernel.QueryInformationJobObject(
                self.handle, 1, ctypes.byref(accounting), ctypes.sizeof(accounting), None):
            raise ctypes.WinError(ctypes.get_last_error())
        return accounting.active_processes

    def kill(self):
        if not self.kernel.TerminateJobObject(self.handle, 1):
            raise ctypes.WinError(ctypes.get_last_error())

    def close(self):
        self.kernel.CloseHandle(self.handle)


def group_active(pid):
    try:
        os.killpg(pid, 0)
        return True
    except ProcessLookupError:
        return False


def stop(process):
    if process.poll() is None:
        if os.name == "nt":
            process.send_signal(signal.CTRL_BREAK_EVENT)
        else:
            process.terminate()
    return process.wait(timeout=10)


@contextmanager
def launch(executable, env, log, name, expectation, *arguments):
    scenario(name, expectation)
    start = time.monotonic()
    # Redirect to disk so child output is drained independently of test progress.
    with log.open("wb") as output:
        process = subprocess.Popen([executable, *arguments], cwd=executable.parent,
                                   env=env, stdin=subprocess.DEVNULL, stdout=output, stderr=subprocess.STDOUT,
                                   start_new_session=os.name != "nt",
                                   creationflags=subprocess.CREATE_NEW_PROCESS_GROUP if os.name == "nt" else 0)
    print(f"[SMOKE] {name} | application PID {process.pid}", flush=True)
    job = None
    passed = False
    try:
        if os.name == "nt":
            try:
                job = WindowsJob(process)
            except OSError:
                if process.poll() is None:
                    raise
        yield process
        passed = True
    finally:
        forced = False
        leaked = False
        try:
            try:
                was_running = process.poll() is None
                exit_code = stop(process)
                if passed and was_running:
                    require(exit_code == 0, f"{name} shutdown returned {exit_code}")
            except (OSError, subprocess.TimeoutExpired):
                forced = True
        finally:
            try:
                active = job.active if job else (
                    (lambda: group_active(process.pid)) if os.name != "nt" else
                    (lambda: process.poll() is None))
                leaked = bool(active())
                if leaked:
                    if job:
                        job.kill()
                    elif os.name == "nt":
                        subprocess.run(["taskkill", "/F", "/T", "/PID", str(process.pid)],
                                       check=True, capture_output=True, timeout=10)
                    else:
                        os.killpg(process.pid, signal.SIGKILL)
                    process.wait(timeout=10)
                    deadline = time.monotonic() + 5
                    while active() and time.monotonic() < deadline:
                        time.sleep(0.05)
                require(not active(), f"{name} left a running process tree")
            finally:
                if job:
                    job.close()
                print(f"[SMOKE] {name} | PID {process.pid} | exit {process.poll()} | "
                      f"{time.monotonic() - start:.2f}s | outcome {'verified' if passed else 'failed'} | cleanup "
                      f"{'forced' if forced or leaked else 'clean'} | log {log.name}", flush=True)
        if passed:
            require(not forced and not leaked, f"{name} required forced process cleanup")


def diagnostic(log):
    return log.read_text(encoding="utf-8", errors="replace")


def expected_failure(process, log, reason, timeout, expected_code=1):
    try:
        exit_code = process.wait(timeout=timeout)
    except subprocess.TimeoutExpired as exc:
        raise RuntimeError(f"Lantern PID {process.pid} did not exit within {timeout}s after a fatal startup failure") from exc
    require(exit_code != 0 and (expected_code is None or exit_code == expected_code),
            f"Lantern PID {process.pid} returned unexpected exit code {exit_code}")
    output = diagnostic(log)
    require(reason in output, f"Lantern PID {process.pid} did not report {reason}")
    return output


@contextmanager
def tls_proxy(backend_port, cert, key):
    class Proxy(BaseHTTPRequestHandler):
        def forward(self):
            headers = {"Host": self.headers["Host"], "X-Forwarded-For": self.client_address[0],
                       "X-Forwarded-Proto": "https"}
            for name in ("Cookie", "Content-Type"):
                if name in self.headers:
                    headers[name] = self.headers[name]
            body = self.rfile.read(int(self.headers.get("Content-Length", 0)))
            connection = HTTPConnection("127.0.0.1", backend_port, timeout=10)
            try:
                connection.request(self.command, self.path, body, headers)
                response = connection.getresponse()
                self.send_response(response.status)
                for name, value in response.getheaders():
                    if name.lower() not in {"content-length", "transfer-encoding", "connection"}:
                        self.send_header(name, value)
                body = response.read()
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)
            finally:
                connection.close()

        do_GET = do_POST = forward

        def log_message(self, *_):
            pass

    with ThreadingHTTPServer(("127.0.0.1", 0), Proxy) as server:
        context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        context.load_cert_chain(cert, key)
        server.socket = context.wrap_socket(server.socket, server_side=True)
        thread = Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            yield f"https://127.0.0.1:{server.server_port}"
        finally:
            server.shutdown()
            thread.join()


def initialize(executable, env, work, config_path, name, credentials):
    config_path.unlink(missing_ok=True)
    data = work / name
    data.mkdir()
    with launch(executable, env, work / f"{name}-setup.log", f"{name} setup",
                "isolated installation initialized", "setup", "--portable", "--data-dir", str(data)) as process:
        require(process.wait(timeout=30) == 0, f"{name} setup failed")

    key_path = data / "secrets" / "meili-master-key.txt"
    require(key_path.is_file(), f"{name} setup did not generate the master key")
    credentials.add(key_path.read_text(encoding="ascii").strip())
    if os.name != "nt":
        require(key_path.stat().st_mode & 0o777 == 0o600, "Unexpected master key permissions")
        require(key_path.parent.stat().st_mode & 0o777 == 0o700, "Unexpected secrets directory permissions")

    config = json.loads(config_path.read_text(encoding="utf-8"))
    config["Logging"] = {"LogLevel": {"Default": "Information", "Microsoft.AspNetCore": "Warning",
                                     "Microsoft.EntityFrameworkCore.Database.Command": "Warning"}}
    web_port = port()
    meili_port = port()
    while meili_port == web_port:
        meili_port = port()
    config["Urls"] = f"http://127.0.0.1:{web_port}"
    config["Meilisearch"]["Url"] = f"http://127.0.0.1:{meili_port}"
    config["MeilisearchProcess"].update(Port=meili_port, RestartDelaySeconds=1)
    config["HybridSearch"] = {"Enabled": False, "EmbedderName": "lantern-granite", "ChunkIndexName": "lantern-chunks"}
    return config, key_path


def verify_transport(executable, env, work, config_path, cert, key, token, password, credentials):
    backend_port = port()
    http = f"http://127.0.0.1:{backend_port}"
    https = f"https://127.0.0.1:{port()}"
    with tls_proxy(backend_port, cert, key) as proxy:
        for name, base_url, require_https, trusted_proxy in (
            ("transport-http", http, False, False),
            ("transport-optional-https", https, False, False),
            ("transport-required-https", https, True, False),
            ("transport-tls-proxy", proxy, True, True),
        ):
            isolated, _ = initialize(executable, env, work, config_path, name, credentials)
            isolated["Urls"] = http
            isolated["Security"] = {"RequireHttps": require_https, "TrustedProxies": "127.0.0.1" if trusted_proxy else ""}
            if base_url == https:
                isolated["Kestrel"] = {"Endpoints": {"Http": {"Url": http}, "Https": {
                    "Url": https, "Certificate": {"Path": str(cert), "KeyPath": str(key)}}}}
            config_path.write_text(json.dumps(isolated), encoding="utf-8")
            tls = ssl.create_default_context(cafile=str(cert))
            client = build_opener(ProxyHandler({}), NoRedirect(), HTTPCookieProcessor(CookieJar()), HTTPSHandler(context=tls))
            with launch(executable, env, work / f"{name}.log", name, "Production login with the correct cookie policy",
                        "--portable") as process:
                if trusted_proxy:
                    def backend_ready():
                        assert request(client, http + "/account/login")[0] == 400
                        return True

                    eventually(backend_ready, process)

                def login_page():
                    result = request(client, base_url + "/account/login")
                    assert result[0] == 200, result[0]
                    return result

                page = eventually(login_page, process)
                secure = base_url.startswith("https:")
                cookie = next(c for c in page[1].get_all("Set-Cookie") if c.startswith(".AspNetCore.Antiforgery"))
                assert ("; secure" in cookie.lower()) == secure
                response = request(client, base_url + "/account/sign-in", form={
                    "username": "admin", "password": password, "__RequestVerificationToken": token(page)})
                require(response[0] == 302 and response[1]["Location"] == "/admin", f"{name} login failed")
                name = "__Host-Lantern.Admin=" if require_https else "Lantern.Admin="
                cookie = next(c for c in response[1].get_all("Set-Cookie") if c.startswith(name))
                assert ("; secure" in cookie.lower()) == secure
                status, _, body = request(client, base_url + "/admin/system")
                require(status == 200 and re.search(r">\s*Production\s*</dd>", body), f"{name} was not running in Production")
                if require_https:
                    assert request(client, http + "/account/login")[0] == 400
                    if not trusted_proxy:
                        assert request(client, http + "/account/login", headers={
                            "X-Forwarded-For": "192.0.2.11", "X-Forwarded-Proto": "https"})[0] == 400
    name = "transport-missing-https"
    isolated, _ = initialize(executable, env, work, config_path, name, credentials)
    isolated["Security"]["RequireHttps"] = True
    config_path.write_text(json.dumps(isolated), encoding="utf-8")
    log = work / f"{name}.log"
    with launch(executable, env, log, name, "fatal configuration error", "--portable") as process:
        expected_failure(process, log, "Security:RequireHttps needs a bound Kestrel HTTPS endpoint", 30, expected_code=None)


def verify_startup_failures(executable, env, work, config_path, credentials):
    for name, content, reason in (
        ("missing-master-key", None, "Meilisearch master key file is missing"),
        ("invalid-master-key", b"short", "Meilisearch master key file must contain at least 16 characters"),
        ("unreadable-master-key-format", b"\xff\x80" * 16, "Meilisearch master key file could not be read"),
    ):
        config, key_path = initialize(executable, env, work, config_path, name, credentials)
        if content is None:
            key_path.unlink()
        else:
            key_path.write_bytes(content)
        config_path.write_text(json.dumps(config), encoding="utf-8")
        log = work / f"{name}.log"
        with launch(executable, env, log, name, "fatal configuration error before Meilisearch launches",
                    "--portable") as process:
            output = expected_failure(process, log, reason, 15)
            require(output.count("Meilisearch startup failed after") == 1 and "Meilisearch child started" not in output,
                    f"{name} must be reported on the first attempt without spawning Meilisearch")

    name = "meilisearch-port-conflict"
    config, _ = initialize(executable, env, work, config_path, name, credentials)
    with socket.socket() as occupied:
        if os.name == "nt":
            occupied.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
        occupied.bind(("127.0.0.1", 0))
        occupied.listen()
        conflict_port = occupied.getsockname()[1]
        config["MeilisearchProcess"].update(Port=conflict_port, StartupTimeoutSeconds=5)
        config["Meilisearch"]["Url"] = f"http://127.0.0.1:{conflict_port}"
        config_path.write_text(json.dumps(config), encoding="utf-8")
        log = work / f"{name}.log"
        with launch(executable, env, log, name, "fatal port conflict with one startup attempt", "--portable") as process:
            output = expected_failure(process, log, "A port conflict", 45)
            require(output.count("Meilisearch startup failed after") == 1 and "classification configuration" in output,
                    "Meilisearch retried a confirmed port conflict")
            require(f"127.0.0.1:{conflict_port}" in output and "Working directory:" in output,
                    "Port conflict diagnostic did not identify the configured listen address and working directory")


def verify_runtime_failure(executable, env, work, config_path, password, token, credentials, *, invalid_key):
    name = "runtime-invalid-master-key" if invalid_key else "runtime-restart-exhaustion"
    config, key_path = initialize(executable, env, work, config_path, name, credentials)
    config_path.write_text(json.dumps(config), encoding="utf-8")
    web_url = config["Urls"]
    log = work / f"{name}.log"
    budget = config["MeilisearchProcess"]["MaxRestartAttempts"]
    client = build_opener(ProxyHandler({}), NoRedirect(), HTTPCookieProcessor(CookieJar()))

    def ready_pid(previous):
        pids = re.findall(r"Meilisearch ready on .*\(PID (\d+),", diagnostic(log))
        return int(pids[-1]) if len(pids) > previous else None

    with launch(executable, env, log, name, "Meilisearch stops and Lantern stays available in a degraded state",
                "--portable") as process:
        pid = eventually(lambda: ready_pid(0), process)

        def login_page():
            return request(client, web_url + "/account/login")

        page = eventually(login_page, process)
        status, _, _ = request(client, web_url + "/account/sign-in", form={
            "username": "admin", "password": password, "__RequestVerificationToken": token(page)})
        require(status == 302, "Degraded-state scenario could not sign in")

        if invalid_key:
            key_path.write_text("short", encoding="ascii")
        else:
            for attempt in range(budget):
                os.kill(pid, signal.SIGTERM)
                pid = eventually(lambda: ready_pid(attempt + 1), process, timeout=30)
        os.kill(pid, signal.SIGTERM)

        reason = "Automatic restarts stopped because of a configuration error" if invalid_key else (
            f"Automatic restarts exhausted ({budget}/{budget})")
        eventually(lambda: reason in diagnostic(log), process, timeout=30)
        status, _, body = request(client, web_url + "/admin/system")
        require(status == 200 and reason in body, "Administrator status did not report the runtime failure")
        status, _, body = request(client, web_url + "/api/health")
        health = json.loads(body)
        require(status == 200 and health["status"] == "degraded" and
                health["components"]["meilisearchProcess"] == "stopped" and
                health["components"]["meilisearch"] == "error",
                "Health endpoint did not report degraded service with Meilisearch stopped")
        status, _, body = request(client, web_url + "/search?q=quokka")
        require(status == 200 and "Search is temporarily unavailable" in body,
                "Search did not report that it was unavailable")
        output = diagnostic(log)
        require(output.count("Meilisearch child started") == (1 if invalid_key else budget + 1),
                "Runtime Meilisearch child count did not match the restart budget")
        require(output.count("Meilisearch startup failed after") == (1 if invalid_key else 0),
                "Runtime configuration errors should stop after the first validation")
        print(f"[SMOKE] {name} | PID {process.pid} | health degraded | search unavailable", flush=True)


def smoke(package, work, model, cert, key, password, credentials, browser=None):
    suffix = ".exe" if os.name == "nt" else ""
    executable = package / "app" / f"Lantern.Web{suffix}"
    if os.name != "nt":
        CDLL(str(executable.parent / "libllama.so"))
    config_path = package / "config" / "appsettings.json"
    if config_path.exists():
        raise ValueError("Use a fresh extraction with no existing config/appsettings.json")

    env = {k: v for k, v in os.environ.items()
           if not k.upper().startswith(("MEILI_", "LANTERN_ADMIN_", "LANTERN_DEV_")) and
           k.upper() not in {"ASPNETCORE_ENVIRONMENT", "DOTNET_ENVIRONMENT"}}
    env.update(LANTERN_ADMIN_USERNAME="admin", LANTERN_ADMIN_PASSWORD=password)
    client = build_opener(ProxyHandler({}), NoRedirect(), HTTPCookieProcessor(CookieJar()))
    public_client = build_opener(ProxyHandler({}), NoRedirect())
    log = work / "lantern.log"

    def get(path):
        return request(client, web_url + path)

    def post(path, **form):
        return request(client, web_url + path, form=form)

    def token(result):
        require(result[0] == 200, f"Login or form page returned HTTP {result[0]}")
        match = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', result[2])
        require(match, "Antiforgery token missing")
        return unescape(match[1])

    def login():
        page = get("/account/login")
        response = post("/account/sign-in", username="admin", password=password,
                        __RequestVerificationToken=token(page))
        require(response[0] == 302 and response[1]["Location"] == "/admin", "Administrator login failed")
        cookie = next(value for value in response[1].get_all("Set-Cookie", []) if value.startswith("Lantern.Admin="))
        assert "; secure" not in cookie.lower() and "; httponly" in cookie.lower() and "samesite=strict" in cookie.lower()

    def meili(path, payload=None):
        status, _, body = request(client, meili_url + path, payload=payload,
                                  headers={"Authorization": f"Bearer {master_key}"})
        assert status in {200, 202}, (path, status)
        return json.loads(body)

    def public_search(path, expected_mode=None):
        status, _, html = request(public_client, web_url + path)
        assert status == 200, (path, status)
        modes = re.findall(r'<input\b[^>]*name="search-mode"[^>]*>', html)
        assert len(modes) == (2 if model else 0), path
        if model:
            checked = [mode for mode in modes if re.search(r"\schecked(?:\s|=|>)", mode)]
            assert len(checked) == 1 and f'value="{expected_mode}"' in checked[0], path
        return html

    def verify_search_browser():
        scenario("Interactive search", "Production search works in Chromium")
        subprocess.run(["node", str(Path(__file__).with_name("smoke_search_ui.mjs")),
                        str(browser), str(work / "chrome-Production"), web_url],
                       check=True, timeout=120)

    try:
        config, key_path = initialize(executable, env, work, config_path, "production", credentials)
        master_key = key_path.read_text(encoding="ascii").strip()
        web_url, meili_url = config["Urls"], config["Meilisearch"]["Url"]
        if model:
            embedding_port = port()
            while any(url.endswith(f":{embedding_port}") for url in (web_url, meili_url)):
                embedding_port = port()
            embedding_url = f"http://127.0.0.1:{embedding_port}/embed"
            config["Embedding"].update(Enabled=True, ModelPath=str(model), Port=embedding_port)
            config["HybridSearch"]["Enabled"] = True
        config_path.write_text(json.dumps(config), encoding="utf-8")
        with launch(executable, env, log, "Production HTTP startup", "Lantern and Meilisearch healthy",
                    "--portable") as process:
            start = time.monotonic()
            def ready():
                status, _, body = get("/api/health")
                if status == 200:
                    components = json.loads(body)["components"]
                    return (components["meilisearch"] == "ready" and components["meilisearchProcess"] == "running"
                            and (not model or components["hybridSearch"] is True))
                return False

            eventually(ready, process, timeout=120 if model else 60)
            print(f"[SMOKE] Production HTTP startup | PID {process.pid} | ready and Meilisearch healthy "
                  f"in {time.monotonic() - start:.2f}s", flush=True)
            scenario("Administrator login", "Production login and administration work")
            assert get("/admin/settings")[0] == 302
            page = get("/account/login")
            assert any(".AspNetCore.Antiforgery" in cookie and "; secure" not in cookie.lower()
                       for cookie in page[1].get_all("Set-Cookie", []))
            login()
            for path in ("/admin", "/admin/crawlers", "/admin/jobs", "/admin/index", "/admin/settings", "/admin/system"):
                assert get(path)[0] == 200, path
            require(re.search(r">\s*Production\s*</dd>", get("/admin/system")[2]), "Lantern is not running in Production")
            action = "/admin/actions/settings"
            assert post(action, displayName="invalid")[0] == 400
            assert post(action, displayName="invalid", __RequestVerificationToken="invalid")[0] == 400
            result = post(action, displayName="Release Smoke",
                          __RequestVerificationToken=token(get("/admin/settings")))
            assert result[0] == 302 and result[1]["Location"] == "/admin/settings?saved=true"
            assert "Release Smoke" in get("/admin/settings")[2]

            status, _, body = request(client, web_url + "/_blazor/negotiate?negotiateVersion=1", method="POST")
            assert status == 200
            connection = web_url + "/_blazor?" + urlencode({"id": json.loads(body)["connectionToken"]})
            assert request(client, connection)[0] == 200
            with client.open(Request(connection, b'{"protocol":"blazorpack","version":1}\x1e'), timeout=10) as response:
                assert response.status == 200
            assert request(client, connection)[2] == "{}\x1e"
            assert request(client, connection, method="DELETE")[0] == 202

            assert post("/admin/actions/logout", __RequestVerificationToken=token(get("/admin/settings")))[0] == 302
            assert get("/admin/settings")[0] == 302
            login()

            scenario("Keyword search", "indexed document is found")
            index = config["Meilisearch"]["IndexName"]
            sample = {"id": "release-smoke", "title": "Quokka rendering", "content": "Graphics and shader optimization",
                      "path": "/fixtures/release-smoke.txt", "sourceType": "File"}
            uid = meili(f"/indexes/{index}/documents?primaryKey=id", [sample])["taskUid"]

            def task_finished():
                task = meili(f"/tasks/{uid}")
                assert task["status"] not in {"failed", "canceled"}, task.get("error")
                return task["status"] == "succeeded"

            eventually(task_finished, process)
            assert meili(f"/indexes/{index}/search", {"q": "quokka"})["hits"][0]["id"] == sample["id"]
            assert request(public_client, web_url + "/admin/settings")[0] == 302
            public_search("/search", "Keyword")
            require("Quokka rendering" in public_search("/search?q=quokka", "Keyword"), "Keyword search did not find the indexed document")
            assert "No documents matched" in public_search("/search?q=nomatch123456", "Keyword")
            if model:
                scenario("Hybrid search", "semantic hit and normalized embedding are available")
                chunk_index = config["HybridSearch"]["ChunkIndexName"]
                uid = meili(f"/indexes/{chunk_index}/documents?primaryKey=id",
                            [dict(sample, documentId=sample["id"], sectionTitle="Optimization")])["taskUid"]
                eventually(task_finished, process)
                hybrid = meili(f"/indexes/{chunk_index}/search", {"q": "GPU performance", "hybrid": {
                    "embedder": config["HybridSearch"]["EmbedderName"], "semanticRatio": 1.0}})
                require(hybrid["hits"][0]["id"] == sample["id"] and hybrid["semanticHitCount"] == 1,
                        "Hybrid search did not find the semantic hit")
                require("Quokka rendering" in public_search("/search?q=GPU%20performance&mode=hybrid", "Hybrid"),
                        "Production Hybrid Search did not render the semantic hit")
                status, _, body = request(client, embedding_url, payload={"text": "Hello world."})
                assert status == 200
                vector = json.loads(body)["embedding"]
                assert len(vector) == 384 and abs(sum(value * value for value in vector) - 1) < 0.001
                (work / "embedding.json").write_text(json.dumps(vector), encoding="utf-8")
                fixtures = [dict(sample, id=f"search-ui-{i}", title="Smoke category report.txt", sourceType="file",
                                 path=f"/fixtures/search-ui/{i}/report.txt", categoryIds=["release-smoke"],
                                 content="Quokka rendering performance. GPU shader and frame rate optimization.")
                            for i in range(24)]
                uid = meili(f"/indexes/{index}/documents", fixtures)["taskUid"]
                eventually(task_finished, process)
                chunks = [
                    dict(fixture, id=f"{fixture['id']}-chunk-{part}", documentId=fixture["id"],
                         uri="file://" + fixture["path"], sectionTitle="Optimization",
                         content=f"{fixture['content']} Chapter {part}: Rendering and shader efficiency.")
                    for i, fixture in enumerate(fixtures) for part in range(24 if i == 0 else 3)
                ]
                uid = meili(f"/indexes/{chunk_index}/documents", chunks)["taskUid"]
                eventually(task_finished, process)

                def paths(html):
                    return re.findall(r'<div class="result-path"[^>]*>([^<]+)</div>', html)

                search = "/search?q=quokka&category=release-smoke"
                keyword_paths = [path for page in (1, 2, 3)
                                 for path in paths(public_search(f"{search}&mode=keyword&page={page}", "Keyword"))]
                first_hybrid = public_search(f"{search}&mode=hybrid&page=1", "Hybrid")
                last_hybrid = public_search(f"{search}&mode=hybrid&page=2", "Hybrid")
                assert len(paths(first_hybrid)) == 20 and len(paths(last_hybrid)) == 4
                assert "Showing 20 documents on this page" in first_hybrid and "Showing 4 documents on this page" in last_hybrid
                assert "Copy Path" in first_hybrid and "Copy Dir" in first_hybrid
                assert len(set(keyword_paths)) == len(keyword_paths) == 24
                hybrid_paths = paths(first_hybrid) + paths(last_hybrid)
                assert len(set(hybrid_paths)) == len(hybrid_paths) == 24
                assert set(hybrid_paths) == set(keyword_paths)
                if browser:
                    verify_search_browser()

        if os.name == "nt":
            key_ring = Path(config["Storage"]["DataProtectionKeysPath"])
            require(any("DpapiXmlDecryptor" in diagnostic(path) for path in key_ring.glob("key-*.xml")),
                    "Windows administrator session keys were not protected with DPAPI")
            with launch(executable, env, work / "production-dpapi-restart.log", "Windows DPAPI key ring",
                        "same user can decrypt the persisted administrator session after restart", "--portable") as process:
                eventually(ready, process, timeout=120 if model else 60)
                require(get("/admin/settings")[0] == 200, "The administrator session did not survive restart")

        verify_startup_failures(executable, env, work, config_path, credentials)
        verify_runtime_failure(executable, env, work, config_path, password, token, credentials, invalid_key=True)
        verify_runtime_failure(executable, env, work, config_path, password, token, credentials, invalid_key=False)
        if cert:
            verify_transport(executable, env, work, config_path, cert, key, token, password, credentials)
    finally:
        config_path.unlink(missing_ok=True)


def save_diagnostics(work, destination, credentials, failed):
    for secret in work.glob("*/secrets/*.txt"):
        try:
            value = secret.read_text(encoding="utf-8").strip()
        except UnicodeError:
            continue
        if len(value) >= 16:
            credentials.add(value)
    credentials_in_log = False
    for log in work.glob("*.log"):
        output = diagnostic(log)
        for value in credentials:
            if value in output:
                credentials_in_log = True
                output = output.replace(value, "[redacted]")
        output = re.sub(r"(?i)\bBearer\s+[^\s,;]+", "Bearer [redacted]", output)
        if destination:
            (destination / log.name).write_text(output, encoding="utf-8")
        if failed and not log.name.endswith("-setup.log"):
            print(f"[SMOKE] {log.name} tail\n{output[-3000:]}", flush=True)
    return credentials_in_log


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path, help="Fresh extracted release directory")
    parser.add_argument("--model", type=Path, help="Granite GGUF for native embedding and hybrid search")
    parser.add_argument("--work-dir", type=Path, help="Create this directory and retain sanitized logs/results")
    parser.add_argument("--diagnostics-dir", type=Path, help="Directory for sanitized scenario logs")
    parser.add_argument("--cert", type=Path, help="PEM certificate trusted by this test, with SAN IP 127.0.0.1")
    parser.add_argument("--cert-key", type=Path, help="PEM private key for the test certificate")
    parser.add_argument("--browser", type=Path, help="Chromium executable for interactive search checks (requires Node 22+ and --model)")
    args = parser.parse_args()
    model_path = args.model.resolve(strict=True) if args.model else None
    if bool(args.cert) != bool(args.cert_key):
        parser.error("--cert and --cert-key must be used together")
    if args.browser and not model_path:
        parser.error("--browser requires --model")
    browser_path = args.browser.resolve(strict=True) if args.browser else None
    cert_path = args.cert.resolve(strict=True) if args.cert else None
    key_path = args.cert_key.resolve(strict=True) if args.cert_key else None
    if args.work_dir and args.diagnostics_dir:
        parser.error("--work-dir and --diagnostics-dir are mutually exclusive")
    destination = args.work_dir or args.diagnostics_dir
    if destination:
        destination.mkdir(parents=True, exist_ok=bool(args.diagnostics_dir))
    password = secrets.token_urlsafe(24)
    credentials = {password}
    with tempfile.TemporaryDirectory(prefix="lantern-release-smoke-") as temporary:
        work = Path(temporary).resolve()
        failed = True
        try:
            smoke(args.package.resolve(), work, model_path, cert_path, key_path, password, credentials, browser_path)
            failed = False
        finally:
            exposed = save_diagnostics(work, destination, credentials, failed)
            if not failed:
                require(not exposed, "An application log contained a credential. The exported copy is sanitized.")
                if args.work_dir and (work / "embedding.json").exists():
                    shutil.copyfile(work / "embedding.json", args.work_dir / "embedding.json")
    print("[SMOKE] Production release scenarios passed", flush=True)
