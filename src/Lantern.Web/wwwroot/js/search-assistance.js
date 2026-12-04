// search-assistance.js
// Manages the search input for autocomplete: debounce, IME composition events,
// and keyboard navigation callbacks to Blazor.
// Keeps composition state in JS so Blazor never sees intermediate IME text.

let _dotNetRef = null;
let _debounceTimer = null;
let _debounceMs = 200;
let _isComposing = false;
let _currentInput = null;

/**
 * Install event listeners on the search input.
 * Safe to call repeatedly — always removes previous listeners first.
 * @param {string} inputId   ID of the <input> element.
 * @param {object} dotNetRef DotNetObjectReference for invoking C# methods.
 * @param {number} debounceMs Debounce delay in milliseconds.
 */
export function install(inputId, dotNetRef, debounceMs) {
    uninstall();

    _dotNetRef = dotNetRef;
    _debounceMs = debounceMs ?? 200;

    const input = document.getElementById(inputId);
    if (!input) return;

    _currentInput = input;
    _isComposing = false;

    input.addEventListener('compositionstart', _onCompositionStart);
    input.addEventListener('compositionend', _onCompositionEnd);
    input.addEventListener('input', _onInput);
    input.addEventListener('keydown', _onKeydown);
    input.addEventListener('blur', _onBlur);
}

/**
 * Remove all event listeners and clear debounce timers.
 */
export function uninstall() {
    if (_currentInput) {
        _currentInput.removeEventListener('compositionstart', _onCompositionStart);
        _currentInput.removeEventListener('compositionend', _onCompositionEnd);
        _currentInput.removeEventListener('input', _onInput);
        _currentInput.removeEventListener('keydown', _onKeydown);
        _currentInput.removeEventListener('blur', _onBlur);
        _currentInput = null;
    }
    clearDebounce();
    _isComposing = false;
    _dotNetRef = null;
}

/**
 * Cancel any pending debounce. Call when a search is submitted so no
 * stale suggestion request fires after submission.
 */
export function cancelDebounce() {
    clearDebounce();
}

// ── Internal ───────────────────────────────────────────────────────────────

function _onCompositionStart() {
    _isComposing = true;
    clearDebounce();
}

function _onCompositionEnd(e) {
    _isComposing = false;
    // Schedule a suggestion query with the committed text after composition ends.
    scheduleQuery(e.target.value);
}

function _onInput(e) {
    // Skip during active IME composition — the intermediate text is unstable.
    if (_isComposing) return;
    scheduleQuery(e.target.value);
}

function _onKeydown(e) {
    if (!_dotNetRef) return;

    // Only intercept navigation keys that affect the suggestion dropdown.
    // Allow everything else to reach the browser and Blazor normally.
    switch (e.key) {
        case 'ArrowDown':
        case 'ArrowUp':
            // Do not let arrow keys move the text cursor during dropdown navigation.
            // Blazor will handle selection state via OnSuggestionKeydown.
            if (!_isComposing) {
                e.preventDefault();
                _dotNetRef.invokeMethodAsync('OnSuggestionKeydown', e.key);
            }
            break;
        case 'Escape':
            if (!_isComposing) {
                _dotNetRef.invokeMethodAsync('OnSuggestionKeydown', e.key);
            }
            break;
        case 'Enter':
            // During composition: Enter confirms the IME candidate — do not submit search.
            // The normal form onsubmit already handles Enter outside composition.
            // We only need to tell Blazor when the dropdown has a selected item.
            if (!_isComposing) {
                _dotNetRef.invokeMethodAsync('OnSuggestionKeydown', e.key);
            }
            break;
    }
}

function _onBlur() {
    clearDebounce();
    // Small delay so a click on a suggestion item is processed before closing.
    setTimeout(() => {
        if (_dotNetRef) {
            _dotNetRef.invokeMethodAsync('OnSuggestionInputBlur');
        }
    }, 150);
}

function scheduleQuery(value) {
    clearDebounce();
    const v = value;
    _debounceTimer = setTimeout(() => {
        _debounceTimer = null;
        if (_dotNetRef) {
            _dotNetRef.invokeMethodAsync('OnSuggestionQueryDebounced', v);
        }
    }, _debounceMs);
}

function clearDebounce() {
    if (_debounceTimer != null) {
        clearTimeout(_debounceTimer);
        _debounceTimer = null;
    }
}
