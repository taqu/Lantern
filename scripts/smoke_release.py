"""Exercise an extracted Lantern release with isolated data and bundled Meilisearch."""

import argparse
from ctypes import CDLL
from contextlib import contextmanager
from copy import deepcopy
from http.cookiejar import CookieJar
from http.client import HTTPConnection
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import re
import secrets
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


@contextmanager
def launch(executable, env, log, *arguments):
    with log.open("wb") as output:
        process = subprocess.Popen([executable, *arguments], cwd=executable.parent,
                                   env=env, stdout=output, stderr=subprocess.STDOUT,
                                   start_new_session=os.name != "nt",
                                   creationflags=subprocess.CREATE_NEW_PROCESS_GROUP if os.name == "nt" else 0)
    try:
        yield process
    finally:
        if process.poll() is None:
            try:
                if os.name == "nt":
                    process.send_signal(signal.CTRL_BREAK_EVENT)
                else:
                    process.terminate()
                process.wait(timeout=10)
            except (OSError, subprocess.TimeoutExpired):
                if os.name == "nt":
                    subprocess.run(["taskkill", "/F", "/T", "/PID", str(process.pid)],
                                   check=False, capture_output=True)
                else:
                    os.killpg(process.pid, signal.SIGKILL)
                process.wait(timeout=10)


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


def verify_transport(executable, env, log, config_path, config, cert, key, token, password):
    isolated = deepcopy(config)
    isolated["Embedding"]["Enabled"] = isolated["HybridSearch"]["Enabled"] = False
    isolated["MeilisearchProcess"]["Managed"] = False
    backend_port = port()
    http = f"http://127.0.0.1:{backend_port}"
    https = f"https://127.0.0.1:{port()}"
    isolated["Urls"] = http
    with tls_proxy(backend_port, cert, key) as proxy:
        for environment, base_url, require_https, trusted_proxy in (
            ("Development", http, False, False),
            ("Development", https, False, False),
            ("Production", https, True, False),
            ("Production", proxy, True, True),
        ):
            isolated["Security"] = {"RequireHttps": require_https, "TrustedProxies": "127.0.0.1" if trusted_proxy else ""}
            isolated.pop("Kestrel", None)
            if base_url == https:
                isolated["Kestrel"] = {"Endpoints": {"Http": {"Url": http}, "Https": {
                    "Url": https, "Certificate": {"Path": str(cert), "KeyPath": str(key)}}}}
            config_path.write_text(json.dumps(isolated), encoding="utf-8")
            test_env = env | ({"ASPNETCORE_ENVIRONMENT": "Development"} if environment == "Development" else {})
            tls = ssl.create_default_context(cafile=str(cert))
            client = build_opener(ProxyHandler({}), NoRedirect(), HTTPCookieProcessor(CookieJar()), HTTPSHandler(context=tls))
            with launch(executable, test_env, log) as process:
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
                assert response[0] == 302 and response[1]["Location"] == "/admin"
                name = "__Host-Lantern.Admin=" if require_https else "Lantern.Admin="
                cookie = next(c for c in response[1].get_all("Set-Cookie") if c.startswith(name))
                assert ("; secure" in cookie.lower()) == secure
                status, _, body = request(client, base_url + "/admin/system")
                assert status == 200 and re.search(rf">\s*{environment}\s*</dd>", body)
                if require_https:
                    assert request(client, http + "/account/login")[0] == 400
                    if not trusted_proxy:
                        assert request(client, http + "/account/login", headers={
                            "X-Forwarded-For": "192.0.2.11", "X-Forwarded-Proto": "https"})[0] == 400
            print(f"{environment} {base_url.split(':')[0].upper()}, RequireHttps={require_https}"
                  f"{' through TLS proxy' if trusted_proxy else ''}: passed")

    isolated["Security"]["TrustedProxies"] = ""
    config_path.write_text(json.dumps(isolated), encoding="utf-8")
    with launch(executable, env, log) as process:
        assert process.wait(timeout=30) != 0
    assert "Security:RequireHttps needs a bound Kestrel HTTPS endpoint" in log.read_text(encoding="utf-8")


def smoke(package, work, model, cert, key, browser=None):
    suffix = ".exe" if os.name == "nt" else ""
    executable = package / "app" / f"Lantern.Web{suffix}"
    if os.name != "nt":
        CDLL(str(executable.parent / "libllama.so"))
    config_path = package / "config" / "appsettings.json"
    if config_path.exists():
        raise ValueError("Use a fresh extraction with no existing config/appsettings.json")

    password = secrets.token_urlsafe(24)
    master_key = secrets.token_hex(24)
    key_path = work / "master-key"
    key_path.write_text(master_key, encoding="utf-8")
    web_url = f"http://127.0.0.1:{port()}"
    meili_port = port()
    while web_url.endswith(f":{meili_port}"):
        meili_port = port()
    meili_url = f"http://127.0.0.1:{meili_port}"
    embedding_port = port()
    while embedding_port == meili_port or web_url.endswith(f":{embedding_port}"):
        embedding_port = port()
    embedding_url = f"http://127.0.0.1:{embedding_port}/embed"
    config = json.loads((config_path.parent / "appsettings.example.json").read_text(encoding="utf-8-sig"))
    config.update({
        "Urls": web_url,
        "Storage": {"DatabasePath": str(work / "lantern.db"), "DataProtectionKeysPath": str(work / "keys")},
        "SecretStore": {"Directory": str(work / "secrets")},
    })
    config["Meilisearch"].update({"Url": meili_url, "ApiKeyFile": ""})
    config["MeilisearchProcess"].update({
        "ExecutablePath": f"../bin/meilisearch/meilisearch{suffix}",
        "MasterKeyFile": str(key_path), "DataDirectory": str(work / "meili"), "Port": meili_port,
        "RestartDelaySeconds": 1,
    })
    if model:
        config["Embedding"].update({"Enabled": True, "ModelPath": str(model), "Port": embedding_port})
        config["HybridSearch"]["Enabled"] = True
    env = {k: v for k, v in os.environ.items()
           if k.upper() not in {"ASPNETCORE_ENVIRONMENT", "DOTNET_ENVIRONMENT", "LANTERN_DEV_RESET_ADMIN"}}
    env.update(LANTERN_ADMIN_USERNAME="admin", LANTERN_ADMIN_PASSWORD=password)
    client = build_opener(ProxyHandler({}), NoRedirect(), HTTPCookieProcessor(CookieJar()))
    public_client = build_opener(ProxyHandler({}), NoRedirect())
    log = work / "lantern.log"
    failure_log = work / "meili-failure.log"
    transport_log = work / "transport.log"

    def get(path):
        return request(client, web_url + path)

    def post(path, **form):
        return request(client, web_url + path, form=form)

    def token(result):
        assert result[0] == 200, result[0]
        match = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', result[2])
        assert match, "Antiforgery token missing"
        return unescape(match[1])

    def login():
        page = get("/account/login")
        response = post("/account/sign-in", username="admin", password=password,
                        __RequestVerificationToken=token(page))
        assert response[0] == 302 and response[1]["Location"] == "/admin"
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

    def verify_search_browser(environment):
        print(f"Checking interactive search in {environment}.", flush=True)
        subprocess.run(["node", str(Path(__file__).with_name("smoke_search_ui.mjs")),
                        str(browser), str(work / f"chrome-{environment}"), web_url],
                       check=True, timeout=120)

    try:
        with config_path.open("x", encoding="utf-8") as stream:
            json.dump(config, stream)
        with launch(executable, env, log) as process:
            def ready():
                status, _, body = get("/api/health")
                if status == 200:
                    components = json.loads(body)["components"]
                    return (components["meilisearch"] == "ready" and components["meilisearchProcess"] == "running"
                            and (not model or components["hybridSearch"] is True))
                return False

            eventually(ready, process, timeout=120 if model else 60)
            assert get("/admin/settings")[0] == 302
            page = get("/account/login")
            assert any(".AspNetCore.Antiforgery" in cookie and "; secure" not in cookie.lower()
                       for cookie in page[1].get_all("Set-Cookie", []))
            login()
            for path in ("/admin", "/admin/crawlers", "/admin/jobs", "/admin/index", "/admin/settings", "/admin/system"):
                assert get(path)[0] == 200, path
            assert re.search(r">\s*Production\s*</dd>", get("/admin/system")[2])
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
            assert "Quokka rendering" in public_search("/search?q=quokka", "Keyword")
            assert "No documents matched" in public_search("/search?q=nomatch123456", "Keyword")
            if model:
                chunk_index = config["HybridSearch"]["ChunkIndexName"]
                uid = meili(f"/indexes/{chunk_index}/documents?primaryKey=id",
                            [dict(sample, documentId=sample["id"], sectionTitle="Optimization")])["taskUid"]
                eventually(task_finished, process)
                hybrid = meili(f"/indexes/{chunk_index}/search", {"q": "GPU performance", "hybrid": {
                    "embedder": config["HybridSearch"]["EmbedderName"], "semanticRatio": 1.0}})
                assert hybrid["hits"][0]["id"] == sample["id"] and hybrid["semanticHitCount"] == 1
                assert "Quokka rendering" in public_search("/search?q=GPU%20performance&mode=hybrid", "Hybrid")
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
                    verify_search_browser("Production")
            if cert:
                verify_transport(executable, env, transport_log, config_path, config, cert, key, token, password)
                assert get("/admin/settings")[0] == 302
                login()

            diagnostic = log.read_text(encoding="utf-8", errors="replace")
            pid = int(re.search(r"Meilisearch ready on .*\(PID (\d+),", diagnostic)[1])
            key_path.write_text("invalid", encoding="utf-8")
            try:
                os.kill(pid, signal.SIGTERM)
                def restarts_exhausted():
                    status, _, body = get("/admin/system")
                    assert status == 200
                    return "Automatic restarts exhausted (3/3)" in body and "master key file" in body
                eventually(restarts_exhausted, process, timeout=30)
            finally:
                key_path.write_text(master_key, encoding="utf-8")
            diagnostic = log.read_text(encoding="utf-8", errors="replace")
            assert "attempt 3/3" in diagnostic and "attempt 4/3" not in diagnostic

        if browser:
            dev_env = env | {"ASPNETCORE_ENVIRONMENT": "Development"}
            with launch(executable, dev_env, work / "lantern-development.log") as process:
                eventually(ready, process, timeout=120)
                verify_search_browser("Development")

        with socket.socket() as occupied:
            occupied.bind(("127.0.0.1", 0))
            occupied.listen()
            conflict_port = occupied.getsockname()[1]
            config["MeilisearchProcess"].update({"Port": conflict_port, "DataDirectory": str(work / "conflict-db")})
            config["Meilisearch"]["Url"] = f"http://127.0.0.1:{conflict_port}"
            config_path.write_text(json.dumps(config), encoding="utf-8")
            with launch(executable, env, failure_log) as process:
                assert process.wait(timeout=45) != 0
            diagnostic = failure_log.read_text(encoding="utf-8", errors="replace")
            assert "Meilisearch stderr:" in diagnostic and "exit code 1" in diagnostic
            assert "startup failed after" in diagnostic and "port conflict" in diagnostic
            assert f"127.0.0.1:{conflict_port}" in diagnostic and "Working directory:" in diagnostic
            assert master_key not in diagnostic and password not in diagnostic
        assert master_key not in log.read_text(encoding="utf-8", errors="replace")
        print(f"{os.name}: Production release login, settings, antiforgery, Blazor transport, "
              f"managed Meilisearch, keyword search, bind-failure diagnostics, and restart exhaustion passed"
              f"{'; hybrid search and normalized embedding passed' if model else ''}.")
    except Exception:
        for path in (log, failure_log, transport_log):
            if path.exists():
                diagnostic = path.read_text(encoding="utf-8", errors="replace")
                print(diagnostic[-6000:].replace(master_key, "[redacted]").replace(password, "[redacted]"))
        raise
    finally:
        config_path.unlink(missing_ok=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path, help="Fresh extracted release directory")
    parser.add_argument("--model", type=Path, help="Granite GGUF for native embedding and hybrid search")
    parser.add_argument("--work-dir", type=Path, help="Create this work directory and retain logs/results")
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
    if args.work_dir:
        args.work_dir.mkdir()
        smoke(args.package.resolve(), args.work_dir.resolve(), model_path, cert_path, key_path, browser_path)
    else:
        with tempfile.TemporaryDirectory(prefix="lantern-release-smoke-") as temporary:
            smoke(args.package.resolve(), Path(temporary), model_path, cert_path, key_path, browser_path)
