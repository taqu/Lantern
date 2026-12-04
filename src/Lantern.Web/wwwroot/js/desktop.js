// Lantern Desktop Helper activation (UX-8).
// A desktop action button carries only a document ID, an operation and an optional passage ID.
// On the user's click this script asks the server for a short-lived launch ticket and then
// navigates to the lantern:// activation URI within the same user gesture. It never probes
// whether the Helper is installed, never retries automatically and stores nothing.

let installed = false;
let toast = null;
let expiryTimer = null;

function config() {
    return document.getElementById('lantern-desktop');
}

function text(name) {
    const root = config();
    return (root && root.dataset[name]) || '';
}

function showToast(message, isError, activationUri, expiresAt) {
    if (!toast) {
        toast = document.createElement('div');
        toast.className = 'desktop-toast';
        toast.setAttribute('role', 'status');
        toast.setAttribute('aria-live', 'polite');
        document.body.appendChild(toast);
    }
    clearTimeout(expiryTimer);
    toast.replaceChildren();
    toast.classList.toggle('error', !!isError);

    const body = document.createElement('span');
    body.textContent = message;
    toast.appendChild(body);

    if (activationUri) {
        // A second explicit gesture for browsers that block activation after the ticket request.
        const again = document.createElement('a');
        again.href = activationUri;
        again.className = 'desktop-toast-action';
        again.textContent = text('msgAgain');
        toast.appendChild(again);
        const remaining = Math.max(0, new Date(expiresAt).getTime() - Date.now());
        expiryTimer = setTimeout(() => again.remove(), remaining);
    }

    const close = document.createElement('button');
    close.type = 'button';
    close.className = 'desktop-toast-close';
    close.setAttribute('aria-label', 'Close');
    close.textContent = '×';
    close.addEventListener('click', hideToast);
    toast.appendChild(close);
}

function hideToast() {
    clearTimeout(expiryTimer);
    if (toast) { toast.remove(); toast = null; }
}

async function activate(button) {
    const root = config();
    if (!root || button.disabled) return;
    const menu = button.closest('details.desktop-menu');
    if (menu) menu.open = false;
    button.disabled = true;
    showToast(text('msgRequesting'), false);
    try {
        const response = await fetch(root.dataset.endpoint, {
            method: 'POST',
            credentials: 'same-origin',
            cache: 'no-store',
            headers: { 'Content-Type': 'application/json', 'RequestVerificationToken': root.dataset.token },
            body: JSON.stringify({
                documentId: button.dataset.desktopDoc,
                operation: button.dataset.desktopOp,
                chunkId: button.dataset.desktopChunk || null,
            }),
        });
        let payload = null;
        try { payload = await response.json(); } catch { payload = null; }
        if (!response.ok || !payload || typeof payload.activationUri !== 'string' || !payload.activationUri.startsWith('lantern://open?')) {
            const code = payload && payload.error ? ` (${payload.error})` : ` (${response.status})`;
            showToast(text('msgFailed') + code, true);
            return;
        }
        showToast(text('msgRequested'), false, payload.activationUri, payload.expiresAt);
        // Top-level navigation to the registered scheme; the browser shows its own confirmation.
        window.location.href = payload.activationUri;
    } catch {
        showToast(text('msgFailed'), true);
    } finally {
        button.disabled = false;
    }
}

export function install() {
    if (installed) return;
    installed = true;
    document.addEventListener('click', event => {
        const button = event.target.closest('[data-desktop-op]');
        if (!button) return;
        event.preventDefault();
        event.stopPropagation();
        activate(button);
    });
    document.addEventListener('keydown', event => {
        if (event.key === 'Escape') {
            const open = document.querySelector('details.desktop-menu[open]');
            if (open) { open.open = false; open.querySelector('summary')?.focus(); }
        }
    });
}
