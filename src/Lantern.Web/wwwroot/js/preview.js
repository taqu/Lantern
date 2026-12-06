// Focus and overlay helpers for the search result preview panel.
// The panel is a non-modal side panel on wide screens and a modal overlay on narrow screens.
const OVERLAY_QUERY = '(max-width: 1199.98px)';
const FOCUSABLE = 'a[href], button:not([disabled]), iframe, input:not([disabled]), select, textarea, [tabindex]:not([tabindex="-1"])';

let opener = null;
let openerScroll = 0;
let active = null;

function isOverlay() {
    return window.matchMedia(OVERLAY_QUERY).matches;
}

function applyMode(panel) {
    const overlay = isOverlay();
    panel.setAttribute('role', overlay ? 'dialog' : 'complementary');
    if (overlay) panel.setAttribute('aria-modal', 'true');
    else panel.removeAttribute('aria-modal');
    document.body.classList.toggle('preview-overlay-open', overlay);
}

function onKeyDown(event) {
    if (event.key !== 'Tab' || !active || !isOverlay()) return;
    const items = Array.from(active.querySelectorAll(FOCUSABLE)).filter(el => el.offsetParent !== null);
    if (items.length === 0) return;
    const first = items[0];
    const last = items[items.length - 1];
    if (event.shiftKey && document.activeElement === first) {
        event.preventDefault();
        last.focus();
    } else if (!event.shiftKey && document.activeElement === last) {
        event.preventDefault();
        first.focus();
    }
}

let mediaListener = null;

export function attach(panel, heading) {
    if (!panel) return;
    if (active) detach();
    active = panel;
    applyMode(panel);
    panel.addEventListener('keydown', onKeyDown);
    const mql = window.matchMedia(OVERLAY_QUERY);
    mediaListener = () => applyMode(panel);
    mql.addEventListener('change', mediaListener);
    if (heading) heading.focus({ preventScroll: true });
}

export function rememberOpener() {
    opener = document.activeElement;
    openerScroll = window.scrollY;
}

export function focusElement(element) {
    if (element) element.focus({ preventScroll: true });
}

export function detach() {
    if (active) active.removeEventListener('keydown', onKeyDown);
    if (mediaListener) window.matchMedia(OVERLAY_QUERY).removeEventListener('change', mediaListener);
    mediaListener = null;
    active = null;
    document.body.classList.remove('preview-overlay-open');
}

export function restoreFocus() {
    const target = opener;
    const scroll = openerScroll;
    opener = null;
    requestAnimationFrame(() => {
        if (target && document.contains(target)) {
            target.focus({ preventScroll: true });
            window.scrollTo({ top: scroll, behavior: 'instant' });
        }
    });
}

export function supportsInlinePdf() {
    return navigator.pdfViewerEnabled !== false;
}

export function scrollToSection(id) {
    const el = document.getElementById(id);
    if (el) el.scrollIntoView({ block: 'start' });
}

export function focusById(id) {
    const el = document.getElementById(id);
    if (el) el.focus();
}
