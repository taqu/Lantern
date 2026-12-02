// Run against the seeded release smoke instance. Requires Node 22+ and Chromium.
import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { readFile } from "node:fs/promises";
import { setTimeout as delay } from "node:timers/promises";

const [browser, profile, baseUrl] = process.argv.slice(2);
const chrome = spawn(browser, [
    "--headless", "--disable-gpu", "--no-first-run", "--no-default-browser-check",
    "--remote-debugging-port=0", `--user-data-dir=${profile}`, "about:blank",
], { stdio: "ignore", windowsHide: true });

async function waitFor(check, description) {
    const deadline = Date.now() + 15_000;
    while (Date.now() < deadline) {
        const result = await check();
        if (result) return result;
        await delay(100);
    }
    throw new Error(`Timed out waiting for ${description}`);
}

let socket;
try {
    const port = await waitFor(async () => {
        if (chrome.exitCode) throw new Error(`Chromium exited with code ${chrome.exitCode}`);
        try {
            return (await readFile(`${profile}/DevToolsActivePort`, "utf8")).split("\n")[0];
        } catch (error) {
            if (error.code !== "ENOENT") throw error;
        }
    }, "Chromium DevTools");
    const tabs = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
    socket = new WebSocket(tabs.find(tab => tab.type === "page").webSocketDebuggerUrl);
    await new Promise((resolve, reject) => {
        socket.addEventListener("open", resolve, { once: true });
        socket.addEventListener("error", reject, { once: true });
    });

    let nextId = 0;
    const pending = new Map();
    socket.addEventListener("message", ({ data }) => {
        const { id, result, error } = JSON.parse(data);
        pending.get(id)?.(result, error);
    });

    async function command(method, params = {}) {
        const id = ++nextId;
        return await new Promise((resolve, reject) => {
            const timer = setTimeout(() => {
                pending.delete(id);
                reject(new Error(`DevTools command timed out: ${method}`));
            }, 5000);
            pending.set(id, (result, error) => {
                clearTimeout(timer);
                pending.delete(id);
                if (error) reject(new Error(error.message));
                else resolve(result);
            });
            socket.send(JSON.stringify({ id, method, params }));
        });
    }

    async function evaluate(expression) {
        const response = await command("Runtime.evaluate", { expression, returnByValue: true });
        if (response.exceptionDetails) throw new Error(response.exceptionDetails.exception?.description);
        return response.result.value;
    }

    const click = selector => evaluate(`document.querySelector(${JSON.stringify(selector)}).click()`);
    const select = mode => click(`input[name="search-mode"][value="${mode}"]`);
    async function switchToHybrid() {
        // Prerendered controls can appear before the server circuit attaches their events.
        await waitFor(async () => {
            if (await evaluate("location.search.includes('mode=hybrid')")) return true;
            await evaluate(`(() => {
                const radio = document.querySelector('input[value="Hybrid"]');
                if (radio.checked) radio.dispatchEvent(new Event("change", { bubbles: true }));
                else radio.click();
            })()`);
        }, "the interactive Hybrid switch");
    }
    async function checkPage({ mode, query, page, category = null, result }) {
        await waitFor(() => evaluate(`(() => {
            const params = new URLSearchParams(location.search);
            return params.get("mode") === ${JSON.stringify(mode.toLowerCase())}
                && params.get("q") === ${JSON.stringify(query)}
                && params.get("page") === "${page}"
                && params.get("category") === ${JSON.stringify(category)}
                && document.querySelectorAll('input[name="search-mode"]').length === 2
                && document.querySelector('input[name="search-mode"]:checked')?.value === "${mode}"
                && document.querySelector(".search-results")?.textContent.includes(${JSON.stringify(result)})
                && !document.querySelector(".search-button")?.disabled;
        })()`), `${mode} query "${query}", page ${page}, category ${category ?? "All"}`);
    }

    const path = "/search?q=quokka&page=2&mode=keyword&category=release-smoke";
    await command("Page.navigate", { url: baseUrl + path });
    const keyword = { mode: "Keyword", query: "quokka", page: 2, category: "release-smoke", result: "Smoke category" };
    await checkPage(keyword);
    await switchToHybrid();
    const hybrid = { ...keyword, mode: "Hybrid", page: 1 };
    await checkPage(hybrid);
    await select("Keyword");
    await checkPage({ ...keyword, page: 1 });
    await evaluate("history.back()");
    await checkPage(hybrid);
    await evaluate("history.forward()");
    await checkPage({ ...keyword, page: 1 });
    await select("Hybrid");
    await checkPage(hybrid);

    await evaluate(`(() => {
        const input = document.querySelector("#search-input");
        input.value = "rendering";
        input.dispatchEvent(new Event("input", { bubbles: true }));
        input.form.requestSubmit();
    })()`);
    const subsequent = { ...hybrid, query: "rendering" };
    await checkPage(subsequent);
    await evaluate('document.querySelector("#search-input").form.requestSubmit()');
    await checkPage(subsequent);
    await click(".pagination a:last-child");
    const paginated = { ...subsequent, page: 2 };
    await checkPage(paginated);
    await command("Page.reload");
    await checkPage(paginated);
    assert.equal(await evaluate("document.querySelector('#search-input').value"), "rendering");
    await command("Page.navigate", { url: baseUrl + "/search?q=Light&page=1&mode=keyword&category=release-light" });
    const light = { mode: "Keyword", query: "Light", page: 1, category: "release-light", result: "Rendering Architecture" };
    await checkPage(light);
    await switchToHybrid();
    await checkPage({ ...light, mode: "Hybrid", result: "Global Illumination" });
    console.log("Browser search mode switching, history, subsequent submission, pagination, and refresh passed.");
} finally {
    if (socket?.readyState === WebSocket.OPEN)
        socket.send(JSON.stringify({ id: 0, method: "Browser.close" }));
    socket?.close();
    chrome.kill();
}
