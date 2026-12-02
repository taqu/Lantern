const KEY = 'lantern-theme';

function applyTheme(pref) {
    const html = document.documentElement;
    const dark = pref === 'dark' || (pref !== 'light' && window.matchMedia('(prefers-color-scheme: dark)').matches);
    html.setAttribute('data-theme', dark ? 'dark' : 'light');
    html.setAttribute('data-theme-pref', pref);
    html.setAttribute('data-bs-theme', dark ? 'dark' : 'light');
    syncToggleAria(pref);
}

function syncToggleAria(pref) {
    document.querySelectorAll('[data-theme-value]').forEach(btn => {
        btn.setAttribute('aria-pressed', btn.dataset.themeValue === pref ? 'true' : 'false');
    });
}

export function setTheme(pref) {
    localStorage.setItem(KEY, pref);
    applyTheme(pref);
}

export function getTheme() {
    return localStorage.getItem(KEY) || 'system';
}

window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => {
    const pref = localStorage.getItem(KEY) || 'system';
    if (pref === 'system') applyTheme('system');
});

window.lanternTheme = { set: setTheme, get: getTheme };

// Sync aria-pressed once DOM is available
if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', () => syncToggleAria(getTheme()));
} else {
    syncToggleAria(getTheme());
}
