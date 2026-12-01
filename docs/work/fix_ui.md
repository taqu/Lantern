# Fix Search Mode Selector Disappearing After Search

## 1. Objective

Fix a UI regression in Lantern where the Keyword and Hybrid search mode options disappear after performing the first search.

The search mode selector must remain available on both the initial search page and the search results page.

Users must be able to switch between Keyword and Hybrid search without returning to the initial search page.

## 2. Reproduction Steps

1. Start Lantern.
2. Enable and configure hybrid search.
3. Open the initial search page.
4. Verify that the Keyword and Hybrid search mode options are visible.
5. Enter a search query.
6. Execute the search.
7. Observe that the search mode selector is no longer visible.

Expected behavior:

The Keyword and Hybrid search mode options remain visible after the search, and the currently selected mode is preserved.

## 3. Investigate the Root Cause

Inspect the existing search UI implementation, including:

- Initial search page.
- Search results page.
- Shared search form components.
- Search mode selector components.
- Search page models and ViewModels.
- Query parameter binding.
- Search capability detection.
- Embedding server availability detection.
- Blazor component lifecycle and state management.
- Conditional rendering and CSS rules.

Determine whether the issue is caused by:

- Missing initialization of search capabilities on the results page.
- Different search form implementations between the initial page and the results page.
- Incorrect conditional rendering.
- State loss during navigation or component re-rendering.
- Incorrect hybrid search availability detection.
- Missing or incorrectly bound `mode` query parameters.
- Search result-dependent UI visibility.
- CSS or layout differences.

Do not assume the root cause before inspecting the implementation.

## 4. Fix Search Mode Selector Visibility

Ensure that the search mode selector is consistently rendered on both the initial search page and the search results page.

When hybrid search is enabled and available, both options must be displayed:

- Keyword
- Hybrid

The visibility of the selector must not depend on:

- Whether a search has already been executed.
- The number of search results.
- Whether the current query returns zero results.
- Pagination state.
- The currently selected search mode.
- Whether the page was accessed directly or through navigation.

Preserve the existing UI design and styling.

Do not redesign unrelated search UI components.

## 5. Preserve Search Mode State

Use the existing search mode representation and query parameter conventions.

For example:

```text
/search?q=rendering&mode=keyword
/search?q=rendering&mode=hybrid
```

Verify the actual route and parameter names before modifying the implementation.

The selected search mode must remain consistent across:

- Search submission.
- Subsequent searches.
- Page refreshes.
- Direct URL navigation.
- Browser back and forward navigation.
- Pagination.
- Category changes.
- Filter changes.
- Sorting changes, if supported.

The displayed search mode must match the mode actually used by the backend.

Do not silently reset Hybrid mode to Keyword mode.

## 6. Support Search Mode Switching

Allow users to switch search modes directly from the search results page.

When switching modes:

- Preserve the current search query.
- Preserve applicable categories and filters.
- Reset pagination to the first page.
- Execute the search using the newly selected mode, following the existing interaction model.
- Update the URL to reflect the selected mode.
- Update the selected state of the search mode selector.

Users must not be required to navigate back to the initial search page.

## 7. Unify Search Capability Detection

Ensure that the initial search page and the search results page use the same source of truth for determining hybrid search availability.

Distinguish between:

- Hybrid search configured and enabled.
- Hybrid search administratively disabled.
- Embedding server temporarily unavailable.
- Hybrid search execution failure.

Do not hide the search mode selector merely because an individual hybrid search fails.

Preserve the existing intended behavior when hybrid search is administratively disabled.

When hybrid search is temporarily unavailable, provide an appropriate disabled state or an actionable error message.

Do not silently execute a keyword search while presenting the result as a hybrid search.

Do not introduce an administrator permission requirement for ordinary hybrid searches.

## 8. Consolidate Duplicate Search UI Implementations

If the initial search page and the search results page contain duplicated search form implementations, consider consolidating them into a shared component.

The shared component should receive or manage:

- Current search query.
- Selected search mode.
- Available search modes.
- Search capability state.
- Search submission behavior.

Reuse existing components whenever possible.

Avoid unnecessary architectural changes if the issue can be resolved through a smaller correction.

## 9. Regression Tests

Add automated regression tests using the existing test infrastructure.

Cover at least the following scenarios:

| Scenario | Expected behavior |
|---|---|
| Initial search page | Both modes visible when enabled |
| Keyword search | Selector remains visible |
| Hybrid search | Selector remains visible |
| Zero search results | Selector remains visible |
| Keyword to Hybrid | Query preserved and mode updated |
| Hybrid to Keyword | Query preserved and mode updated |
| Subsequent search | Selected mode preserved |
| Pagination | Selected mode preserved |
| Category change | Selected mode preserved |
| Filter change | Selected mode preserved |
| Page refresh | Selected mode restored |
| Direct URL access | Correct mode selected |
| Hybrid search failure | Selector does not disappear |
| Hybrid disabled | Existing intended behavior preserved |
| Non-admin user | Hybrid search available when enabled |

Include UI-level regression tests rather than relying exclusively on backend search service tests.

## 10. Production Release Verification

Verify the fix using the actual published release package.

Run the application in the Production environment without forcing:

```text
ASPNETCORE_ENVIRONMENT=Development
```

Verify both Keyword and Hybrid search using an ordinary non-administrator user.

Ensure the behavior is consistent between Development and Production environments.

## 11. Acceptance Criteria

The implementation is complete when:

1. The search mode selector remains visible after executing a search when hybrid search is enabled.
2. The selected search mode is preserved.
3. Users can switch modes from the search results page.
4. The current search query is preserved when switching modes.
5. Zero-result searches do not hide the selector.
6. Pagination and filter changes preserve the selected mode.
7. Temporary hybrid search failures do not remove the selector.
8. The displayed search mode matches the backend execution mode.
9. Ordinary users can use hybrid search without administrator permissions.
10. Regression tests pass.
11. The fix works in the published Production release package.

## 12. Implementation Report

Provide a report containing:

- Identified root cause.
- Modified files.
- Search UI and state management changes.
- Search capability detection changes, if any.
- Regression tests added.
- Development verification results.
- Production release verification results.
- Remaining limitations or unresolved issues.

Keep the implementation focused on correcting the regression. Avoid unrelated refactoring.

