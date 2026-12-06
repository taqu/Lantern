(() => {
    const key = 'lantern-theme';
    const choices = ['light', 'system', 'dark'];
    const media = window.matchMedia('(prefers-color-scheme: dark)');
    const root = document.documentElement;
    const selector = 'button[data-theme-value]';
    const normalize = value => choices.includes(value) ? value : 'system';
    let preference = 'system';
    let storage;

    try {
        storage = window.localStorage;
        preference = normalize(storage.getItem(key));
    } catch {
        // Keep an in-memory preference when storage is unavailable.
    }

    function applyColors() {
        const dark = preference === 'dark' || (preference === 'system' && media.matches);
        const effective = dark ? 'dark' : 'light';
        if (root.dataset.theme !== effective) root.dataset.theme = effective;
        if (root.dataset.bsTheme !== effective) root.dataset.bsTheme = effective;
        if (root.dataset.themePref !== preference) root.dataset.themePref = preference;
    }

    function syncButton(button) {
        button.setAttribute('aria-pressed', String(button.dataset.themeValue === preference));
    }

    function applyPreference(value) {
        preference = normalize(value);
        applyColors();
        document.querySelectorAll(selector).forEach(syncButton);
    }

    applyColors();

    document.addEventListener('click', event => {
        const button = event.target instanceof Element && event.target.closest(selector);
        if (!button) return;

        applyPreference(button.dataset.themeValue);
        try {
            storage?.setItem(key, preference);
        } catch {
            // Theme controls still work for the current document.
        }
    });

    media.addEventListener('change', () => {
        if (preference === 'system') applyColors();
    });

    window.addEventListener('storage', event => {
        if (event.storageArea === storage && (event.key === key || event.key === null)) {
            applyPreference(event.newValue);
        }
    });

    // Static rendering and Blazor page updates can both insert fresh controls.
    const observer = new MutationObserver(records => {
        for (const record of records) {
            for (const node of record.addedNodes) {
                if (node.nodeType !== Node.ELEMENT_NODE) continue;
                if (node.matches(selector)) syncButton(node);
                node.querySelectorAll(selector).forEach(syncButton);
            }
            // Blazor can also reuse the existing button during enhanced navigation.
            if (record.target === root && record.type === 'attributes') {
                applyColors();
            } else if (record.type === 'attributes' && record.target.matches(selector)) {
                const pressed = String(record.target.dataset.themeValue === preference);
                if (record.target.getAttribute('aria-pressed') !== pressed) syncButton(record.target);
            }
        }
    });
    observer.observe(root, {
        childList: true,
        subtree: true,
        // Enhanced navigation reconciles the root's attributes with the server document.
        attributeFilter: ['aria-pressed', 'data-theme', 'data-bs-theme', 'data-theme-pref']
    });
})();
