(() => {
    let activePage = null;

    function initMcpTokenPage() {
        activePage?.abort();
        activePage = null;

        const display = document.getElementById('mcp-token-display');
        const revealBtn = document.getElementById('mcp-token-reveal');
        const copyBtn = document.getElementById('mcp-token-copy');
        if (!display || !revealBtn || !copyBtn) return;

        activePage = new AbortController();
        const { signal } = activePage;

        var fetched = null;
        var revealed = false;

        // Reset display state on each init (handles re-navigation).
        if (display) {
            display.textContent = '\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf';
            display.className = 'mcp-token-masked';
            display.setAttribute('aria-label', 'MCP token (masked)');
        }
        revealBtn.textContent = 'Reveal';
        copyBtn.textContent = 'Copy';

        function fetchToken(onSuccess) {
            fetch('/api/mcp/token', { credentials: 'same-origin', signal })
                .then(function (r) {
                    if (!r.ok) throw new Error('HTTP ' + r.status);
                    return r.json();
                })
                .then(function (d) {
                    if (signal.aborted) return;
                    if (!d || typeof d.token !== 'string' || !d.token)
                        throw new Error('Invalid response');
                    fetched = d.token;
                    onSuccess(fetched);
                })
                .catch(function () {
                    if (!signal.aborted)
                        display.textContent = 'Could not retrieve token. Check that a public token has been generated.';
                });
        }

        function toggleReveal() {
            if (!display || !revealBtn) return;
            revealed = !revealed;
            if (revealed) {
                display.textContent = fetched;
                display.className = 'mcp-token-revealed';
                revealBtn.textContent = 'Hide';
            } else {
                display.textContent = '\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf';
                display.className = 'mcp-token-masked';
                revealBtn.textContent = 'Reveal';
            }
        }

        function doCopy(text) {
            var origText = copyBtn.textContent;
            function onSuccess() {
                copyBtn.textContent = 'Copied!';
                setTimeout(function () { copyBtn.textContent = origText; }, 2000);
            }
            function onFail(val) {
                window.prompt('Clipboard access is unavailable. Please copy the key manually:', val);
            }
            if (navigator.clipboard && navigator.clipboard.writeText) {
                navigator.clipboard.writeText(text).then(onSuccess, function () { fallbackCopy(text, onSuccess, onFail); });
            } else {
                fallbackCopy(text, onSuccess, onFail);
            }
        }

        function fallbackCopy(text, onSuccess, onFail) {
            var ta = document.createElement('textarea');
            ta.value = text;
            ta.style.cssText = 'position:fixed;top:-9999px;left:-9999px;';
            document.body.appendChild(ta);
            ta.focus(); ta.select();
            var ok = false;
            try { ok = document.execCommand('copy'); } catch (e) {}
            document.body.removeChild(ta);
            if (ok) { onSuccess(); } else { onFail(text); }
        }

        revealBtn.addEventListener('click', function () {
            if (fetched !== null) { toggleReveal(); return; }
            fetchToken(toggleReveal);
        }, { signal });

        copyBtn.addEventListener('click', function () {
            if (fetched !== null) { doCopy(fetched); return; }
            fetchToken(doCopy);
        }, { signal });
    }

    initMcpTokenPage();
    window.Blazor?.addEventListener('enhancedload', initMcpTokenPage);
})();

function lanternReveal(btn) {
    var w = btn.closest('.mcp-token-widget');
    var c = w.querySelector('.mcp-token-display');
    var t = w.dataset.token;
    if (w.dataset.revealed === '1') {
        c.textContent = '\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf\u25cf';
        c.className = 'mcp-token-display mcp-token-masked';
        w.dataset.revealed = '0';
        btn.textContent = 'Reveal';
    } else {
        if (!t) {
            c.textContent = 'Unable to retrieve token. Try reloading the page.';
            return;
        }
        c.textContent = t;
        c.className = 'mcp-token-display mcp-token-revealed';
        w.dataset.revealed = '1';
        btn.textContent = 'Hide';
    }
}

function lanternCopyWidget(btn) {
    var t = btn.closest('.mcp-token-widget').dataset.token;
    if (!t) {
        lanternCopyFeedback(btn, 'No value');
        return;
    }
    lanternCopyText(t,
        function() { lanternCopyFeedback(btn, 'Copied!'); },
        function(text) { window.prompt('Clipboard access is unavailable. Please copy the key manually:', text); }
    );
}

function lanternCopyFeedback(btn, label) {
    var orig = btn.textContent;
    btn.textContent = label;
    setTimeout(function() { btn.textContent = orig; }, 2000);
}

function lanternCopyText(text, onSuccess, onFail) {
    if (navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(text).then(onSuccess, function() { lanternFallbackCopy(text, onSuccess, onFail); });
    } else {
        lanternFallbackCopy(text, onSuccess, onFail);
    }
}

function lanternFallbackCopy(text, onSuccess, onFail) {
    var ta = document.createElement('textarea');
    ta.value = text;
    ta.style.cssText = 'position:fixed;top:-9999px;left:-9999px;';
    document.body.appendChild(ta);
    ta.focus(); ta.select();
    var ok = false;
    try { ok = document.execCommand('copy'); } catch(e) {}
    document.body.removeChild(ta);
    if (ok) { onSuccess(); } else { onFail(text); }
}
