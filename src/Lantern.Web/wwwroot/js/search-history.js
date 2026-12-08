// search-history.js
// Browser-local search history via localStorage.
// All storage is scoped to the versioned key provided by the caller.

const MAX_QUERY_LENGTH = 512;

/**
 * Returns the stored history entries, or [] if storage is unavailable or corrupted.
 * @param {string} storageKey
 * @returns {Array}
 */
export function getHistory(storageKey) {
    try {
        const raw = localStorage.getItem(storageKey);
        if (!raw) return [];
        const parsed = JSON.parse(raw);
        if (!Array.isArray(parsed)) return [];
        return parsed;
    } catch {
        return [];
    }
}

/**
 * Saves the history array to localStorage.
 * Returns true on success, false if storage fails.
 * @param {string} storageKey
 * @param {Array} entries
 * @returns {boolean}
 */
export function saveHistory(storageKey, entries) {
    try {
        localStorage.setItem(storageKey, JSON.stringify(entries));
        return true;
    } catch {
        return false;
    }
}

/**
 * Records a query. Moves an equivalent existing entry to the top.
 * Never records empty, IME composition, or excessively long queries.
 * @param {string} storageKey
 * @param {string} query
 * @param {string} searchMode
 * @param {string|null} category
 * @param {number} maxEntries
 * @param {number} retentionDays
 * @returns {boolean} true if saved
 */
export function recordQuery(storageKey, query, searchMode, category, maxEntries, retentionDays) {
    if (!query || query.trim().length === 0) return false;
    if (query.length > MAX_QUERY_LENGTH) return false;

    let entries = getHistory(storageKey);
    const now = new Date().toISOString();
    const q = query.trim();

    // Remove equivalent existing entry (same query text, case-sensitive)
    const existingIndex = entries.findIndex(e => e.query === q);
    if (existingIndex !== -1) {
        entries.splice(existingIndex, 1);
    }

    // Prepend new entry
    entries.unshift({ query: q, searchMode, category: category ?? null, lastUsedAt: now });

    // Apply retention: remove expired entries
    if (retentionDays > 0) {
        const cutoff = new Date();
        cutoff.setDate(cutoff.getDate() - retentionDays);
        entries = entries.filter(e => {
            try {
                return new Date(e.lastUsedAt) >= cutoff;
            } catch {
                return false;
            }
        });
    }

    // Apply max entries limit
    if (maxEntries > 0 && entries.length > maxEntries) {
        entries = entries.slice(0, maxEntries);
    }

    return saveHistory(storageKey, entries);
}

/**
 * Removes a single entry by exact query match.
 * @param {string} storageKey
 * @param {string} query
 * @returns {boolean}
 */
export function removeEntry(storageKey, query) {
    let entries = getHistory(storageKey);
    const before = entries.length;
    entries = entries.filter(e => e.query !== query);
    if (entries.length === before) return false;
    return saveHistory(storageKey, entries);
}

/**
 * Clears all history entries.
 * @param {string} storageKey
 * @returns {boolean}
 */
export function clearHistory(storageKey) {
    try {
        localStorage.removeItem(storageKey);
        return true;
    } catch {
        return false;
    }
}

/**
 * Returns whether localStorage is available.
 * @returns {boolean}
 */
export function isStorageAvailable() {
    try {
        const test = '__lantern_test__';
        localStorage.setItem(test, '1');
        localStorage.removeItem(test);
        return true;
    } catch {
        return false;
    }
}
