# Lantern UX-9 — Search Assistance and Query Discovery

## 1. Objective

Improve Lantern's search experience by introducing responsive, context-aware, and privacy-preserving search assistance.

Users must be able to discover relevant search terms, reuse previous queries, identify indexed technical terminology, and recover from unsuccessful searches without repeatedly entering complete search queries manually.

UX-9 focuses on the search input experience rather than document ranking or document presentation.

The implementation must support:

- Search autocomplete.
- Recent search history.
- Index-derived query suggestions.
- Technical terminology discovery.
- Document title and filename suggestions.
- Keyboard navigation.
- Japanese IME input.
- Zero-result search assistance.
- Optional spelling correction suggestions.

Preserve Lantern's lightweight, local, offline-capable, and on-premises architecture.

Do not introduce mandatory additional embedding models, LLM inference, external autocomplete services, or centralized user behavior tracking.

## 2. Background

Previous Lantern UX phases established the following capabilities:

| Phase | Capability |
|---|---|
| UX-1 | Query-aware snippets and keyword highlighting |
| UX-2 | Hybrid Search relevance tuning |
| UX-3 | Product branding and visual identity |
| UX-4 | Secure original document access |
| UX-5 | Integrated document previews |
| UX-6 | Structured source locations |
| UX-7 | Multiple matching passages |
| UX-8 | Desktop Helper and native application integration |
| Integration-1 | Native MCP integration |

UX-9 must improve the discovery process before a search is executed.

Technical document collections frequently contain specialized terminology that users may remember only partially.

Examples include:

- Light Probe
- Light Probe Proxy Volume
- Temporal Anti-Aliasing
- Screen Space Reflections
- Shader Management
- Linearly Transformed Cosines
- SV_Position
- Texture2D
- LIT_NUM_ADDITIVE_LIGHTS_3
- 間接照明
- 球面収差

Lantern should help users discover these terms while preserving their ability to enter unrestricted search queries.

## 3. Design Principles

The implementation must follow these principles:

- Search assistance is optional.
- Users remain in control of the final search query.
- Suggestions must originate from authorized and explainable sources.
- Search suggestions must not fabricate technical terminology.
- Search history must remain local to the browser by default.
- Search history must not be shared between users automatically.
- Suggestions must respect applicable source and document access restrictions.
- Ordinary search must remain functional when suggestions are unavailable.
- Autocomplete must not generate query embeddings on every keystroke.
- Japanese IME composition must not trigger unintended searches.
- Technical identifiers must preserve their original spelling and punctuation.
- Suggestions must not silently rewrite submitted queries.
- Existing search mode and category selections must remain preserved.
- Search assistance must remain responsive for large document collections.
- No external network services are required.
- Existing search ranking behavior must remain unchanged.

Do not turn the search input into an AI chat interface.

## 4. Implementation Stages

Complete UX-9 through independently reviewable stages.

| Stage | Purpose |
|---|---|
| UX-9.1 | Existing search input architecture investigation |
| UX-9.2 | Local search history |
| UX-9.3 | Index-derived suggestion retrieval |
| UX-9.4 | Suggestion ranking and deduplication |
| UX-9.5 | Autocomplete user interface |
| UX-9.6 | Keyboard navigation and Japanese IME support |
| UX-9.7 | Zero-result and spelling assistance |
| UX-9.8 | Configuration, privacy, and security |
| UX-9.9 | Performance and regression verification |
| UX-9.10 | Documentation and Production release integration |

Reuse existing components and services wherever appropriate.

Avoid unrelated architectural refactoring.

# UX-9.1 — Existing Search Input Architecture Investigation

## 5. Inspect the Existing Implementation

Before making changes, inspect:

- Search home page.
- Search results page.
- Shared search input components.
- Search form submission behavior.
- Search query URL handling.
- Search mode selection.
- Search mode persistence.
- Category filtering.
- SearchService.
- Meilisearch request construction.
- Searchable attributes.
- Filterable attributes.
- Existing typo tolerance settings.
- Existing synonym settings.
- Indexed document titles.
- Indexed filenames.
- Indexed headings and section metadata.
- Canonical document identifiers.
- Document-level deduplication.
- Existing browser storage utilities.
- Existing JavaScript interop.
- Blazor rendering and prerendering configuration.
- Authentication and authorization.
- Crawler-level access policies.
- UX-2 relevance evaluation framework.
- UX-3 design system.
- Existing English and Japanese localization.
- Existing browser and integration tests.

Determine:

1. Whether the search home and results pages share a search input component.
2. Whether search submissions currently trigger browser navigation or interactive component updates.
3. Whether browser-local search history already exists.
4. Which indexed fields are suitable for suggestions.
5. Whether titles and headings are repeated across chunk records.
6. Whether existing Meilisearch distinct settings affect candidate retrieval.
7. Whether native prefix matching provides sufficient suggestion quality.
8. Whether document metadata can be retrieved without exposing restricted content.
9. Whether search mode and category state can be preserved during suggestion selection.
10. Whether the existing architecture can support IME-aware input handling.

Record the existing behavior before introducing changes.

## 6. Establish Baseline Measurements

Measure representative:

- Search home rendering time.
- Search result rendering time.
- Ordinary Keyword Search latency.
- Ordinary Hybrid Search latency.
- Query embedding request count.
- Meilisearch request count.
- Existing search input responsiveness.
- Browser-to-server communication overhead.

Use these measurements when evaluating UX-9.

Do not claim improved responsiveness without comparing equivalent workloads.

# UX-9.2 — Local Search History

## 7. Search History Architecture

Implement browser-local search history.

Prefer existing browser storage infrastructure.

LocalStorage is an acceptable initial persistence mechanism when appropriate.

Requirements:

- Store history within the current Lantern origin and deployment scope.
- Do not synchronize history across browsers or devices by default.
- Do not transmit complete history to the server.
- Do not create a server-side query history database.
- Do not aggregate queries across users.
- Do not require administrator authentication for ordinary history management.

Browser-local storage is a convenience mechanism, not a secure secret store.

Document that other users of the same browser profile may be able to access stored history.

If Lantern supports authenticated user identities, isolate history by the appropriate identity scope or disable persistence when isolation cannot be established reliably.

Do not expose one authenticated user's history to another user after logout or account switching.

## 8. Search History Data Model

Introduce or extend a minimal history model.

Illustrative model:

```csharp
public sealed record SearchHistoryEntry(
    string Query,
    string SearchMode,
    string? Category,
    DateTimeOffset LastUsedAt
);
```

Adapt the model to the existing architecture.

Store only the minimum information required to restore useful search context.

Do not store:

- Document content.
- Retrieved passages.
- Ranking scores.
- Embedding vectors.
- Authentication tokens.
- Administrative credentials.
- MCP tokens.
- Desktop Helper launch tickets.

Use a versioned browser storage key.

For example:

```text
lantern.search-history.v1
```

Include deployment and identity scoping where necessary.

Do not assume that origin-level browser storage provides isolation between different Lantern deployments hosted under different PathBase values.

## 9. History Recording Policy

Record queries only when a user explicitly executes a search.

Do not record:

- Every keystroke.
- Incomplete autocomplete input.
- IME composition text.
- Automatically generated suggestions.
- Cancelled searches.
- MCP client searches.
- Administrative diagnostic searches.
- Background evaluation queries.

Define how repeated queries with different modes or categories are represented.

Prefer moving an existing equivalent history entry to the most recent position rather than creating unnecessary duplicates.

Preserve the original submitted query for display.

Do not aggressively normalize case, punctuation, or Unicode characters in ways that merge distinct technical identifiers.

## 10. History Limits and Retention

Bound the number and lifetime of stored history entries.

Suggested initial values:

```text
Maximum history entries: 50
Maximum visible recent entries: 5
History retention period: 90 days
```

These values are initial implementation candidates.

Requirements:

- Remove expired entries.
- Remove the oldest entries when the limit is exceeded.
- Bound individual query lengths.
- Handle malformed stored data safely.
- Handle browser storage quota failures.
- Handle unavailable LocalStorage.
- Avoid unbounded storage growth.

History failure must not prevent ordinary search.

## 11. Recent Search Suggestions

When the search input receives focus with an empty query, display a bounded list of recent searches if history is enabled.

When the user enters a partial query, optionally display matching history entries.

Example:

```text
Recent searches

Light Probe
Global Illumination
Shadow Map
間接照明
```

Rank recent entries using recency and an appropriate deterministic text matching policy.

Do not require Meilisearch requests to display local search history.

Do not generate embeddings to rank local history.

## 12. History Management

Provide user controls for:

- Deleting an individual history entry.
- Clearing all search history.
- Enabling or disabling history recording.

When history is disabled through the privacy control, stop recording new entries and remove stored history according to the documented policy.

Make the clearing behavior explicit to the user.

Do not merely hide the history dropdown while continuing to record queries.

Provide a discreet preference control using the existing Lantern design system.

For shared or sensitive workstation deployments, allow administrators to disable browser-local history entirely.

Administrator policy must take precedence over user preferences.

# UX-9.3 — Index-Derived Suggestion Retrieval

## 13. Suggestion Sources

Support the following suggestion categories where reliable indexed data is available:

| Source | Priority |
|---|---|
| Recent searches | Required |
| Document titles | Required |
| Filenames | Required |
| Section headings | Recommended |
| Slide titles | Recommended |
| Existing technical terminology metadata | Recommended |
| Existing authorized category vocabulary | Optional |
| Dedicated terminology extraction | Conditional |
| Cross-user popular searches | Excluded |
| LLM-generated suggestions | Excluded |

Do not introduce fabricated search suggestions.

Every index-derived candidate must have an authorized source or a separately approved public vocabulary.

## 14. Search Assistance Architecture

Introduce or extend a dedicated suggestion service.

Suggested name:

```text
SearchSuggestionService
```

Conceptual architecture:

```text
Search Input
    |
    +-- Local Search History
    |
    +-- Search Suggestion Service
            |
            +-- Input validation
            +-- Authorization
            +-- Category restriction
            +-- Lexical candidate retrieval
            +-- Candidate ranking
            +-- Deduplication
            +-- Response limits
```

Keep suggestion retrieval separate from ordinary document retrieval.

Reuse existing search clients and authorization services.

Do not implement a second independent document search engine.

## 15. Initial Retrieval Strategy

Prefer retrieving suggestion candidates from existing indexed document metadata.

Evaluate:

- Document title prefix matching.
- Filename prefix matching.
- Heading prefix matching.
- Existing structured terminology fields.
- Existing Meilisearch lexical matching behavior.

Use the actual bundled Meilisearch version and .NET client capabilities.

Where supported, restrict searchable and retrieved attributes to those required for suggestion generation.

An illustrative request is:

```json
{
  "q": "Light",
  "attributesToSearchOn": [
    "title",
    "fileName",
    "heading"
  ],
  "attributesToRetrieve": [
    "documentId",
    "title",
    "fileName",
    "heading"
  ],
  "limit": 20
}
```

The field names and request structure are illustrative.

Use the actual schema and supported request parameters.

Apply all mandatory authorization and category filters.

Do not expose complete document bodies merely to generate short search suggestions.

## 16. Meilisearch Compatibility

Inspect the active Meilisearch version before selecting the suggestion retrieval strategy.

Verify:

- Prefix matching behavior.
- Typo tolerance behavior.
- Searchable attribute restrictions.
- Retrieved attribute restrictions.
- Distinct behavior.
- Filter support.
- Ranking behavior.
- Search result limits.
- Facet search behavior, if considered.

Do not assume that Meilisearch provides a dedicated general-purpose autocomplete API.

Do not assume that matching document titles automatically produces useful query completions.

Determine whether the existing index can provide sufficiently accurate candidates before introducing another index.

Do not change Production index settings on every autocomplete request.

## 17. Technical Terminology Suggestions

Where reliable terminology metadata already exists, use it to generate useful technical query suggestions.

Examples:

```text
Light Probe
Lightmap
Light Culling
Directional Light
Spherical Harmonics
Temporal Anti-Aliasing
Linearly Transformed Cosines
```

Prefer complete meaningful terms over arbitrary substrings extracted from document bodies.

Do not generate every possible word sequence from every indexed chunk.

Avoid unbounded n-gram generation.

Do not suggest random sentence fragments merely because they contain the current prefix.

If no suitable terminology source exists, use title, filename, and heading suggestions as the initial implementation.

Introduce automatic terminology extraction only if the simpler strategy is insufficient.

## 18. Optional Terminology Index

A dedicated suggestion index may be evaluated if existing metadata retrieval cannot provide acceptable quality or performance.

Potential records:

```json
{
  "id": "suggestion-001",
  "text": "Light Probe",
  "kind": "TechnicalTerm",
  "normalizedText": "light probe",
  "sourceDocumentIds": [
    "document-001"
  ],
  "category": "Documents"
}
```

This schema is illustrative.

If a dedicated index is introduced:

- Do not duplicate complete document bodies.
- Preserve reliable source attribution.
- Preserve source authorization.
- Support document updates.
- Support document deletion.
- Support crawler removal.
- Support permission revocation.
- Bound vocabulary size.
- Avoid retaining terms that no longer have authorized sources.
- Prevent duplicate records.
- Keep the indexing process incremental where practical.

A suggestion must not remain visible merely because it was once derived from a document that has since been deleted or restricted.

If authorization cannot be enforced reliably at the suggestion-record level, do not use a shared terminology index for restricted content.

Do not introduce a dedicated index unless its benefits are demonstrated.

## 19. Document Title and Filename Suggestions

Support suggestions derived from actual indexed document titles and filenames.

Examples:

```text
CEDEC2012
Lighting.hlsl
Rendering Architecture.pdf
ShaderManagementPostmortem.ppt
```

Document-derived suggestions should normally populate or execute a search query.

Do not automatically open or download a document when a user selects an ordinary autocomplete suggestion.

If direct document navigation is introduced later, distinguish it clearly from search suggestions and enforce the corresponding document access policy.

Do not expose original filesystem paths in the suggestion dropdown by default.

## 20. Category-Aware Suggestions

Preserve the selected Lantern search category.

When a category is selected, restrict index-derived candidates to documents permitted within that category.

Examples may include:

- Documents.
- Web.
- News.
- Papers.
- Patents.
- Source code.

Use the actual category definitions configured in Lantern.

Do not introduce new categories solely for UX-9.

Local history may be filtered by category or displayed separately.

Document the selected policy.

Category selection must not be treated as an authorization mechanism.

Apply mandatory access filters independently.

## 21. Keyword-Based Autocomplete

Use lightweight lexical retrieval for autocomplete regardless of the currently selected ordinary search mode.

For example:

```text
Selected search mode: Hybrid

User enters:
Light Pr

Autocomplete:
Light Probe
Light Probe Proxy Volume

User submits:
Light Probe

Ordinary search:
Existing Hybrid Search pipeline
```

Requirements:

- No query embedding generation during ordinary autocomplete.
- No semantic search on every keystroke.
- No cross-encoder inference.
- No runtime LLM inference.
- No additional embedding model.
- No external autocomplete provider.

The suggestion retrieval mode must not change the user's selected ordinary search mode.

# UX-9.4 — Suggestion Ranking and Deduplication

## 22. Suggestion Representation

Introduce or extend a structured suggestion model.

Illustrative model:

```csharp
public enum SearchSuggestionKind
{
    RecentSearch,
    TechnicalTerm,
    DocumentTitle,
    FileName,
    SectionHeading,
    SpellingSuggestion
}

public sealed record SearchSuggestion(
    string Text,
    SearchSuggestionKind Kind,
    string? Category
);
```

Adapt the model to existing conventions.

Keep internal ranking information separate from ordinary UI presentation.

Do not expose unnecessary document identifiers or internal search engine metadata.

## 23. Suggestion Ranking Policy

Use deterministic and explainable candidate ranking.

Potential ranking signals include:

1. Exact prefix match.
2. Complete-token prefix match.
3. Recent local search usage.
4. Meaningful technical term match.
5. Document title match.
6. Filename match.
7. Section heading match.
8. Weaker lexical or typo-tolerant match.

Keep local history and index-derived candidates visually distinguishable.

Do not assume that an index-derived candidate is popular merely because it appears in many chunks.

Do not rank suggestions using cross-user behavior by default.

Do not introduce arbitrary ranking scores without evaluating suggestion quality.

## 24. Technical Identifier Handling

Preserve meaningful technical syntax.

Examples:

```text
std::vector
std::unique_ptr
SV_Position
Texture2D
D3D12_RESOURCE_STATE
vkCmdDrawIndexed
foo_bar
C++
C#
shader.hlsl
RenderTarget
LIT_NUM_ADDITIVE_LIGHTS_3
```

Requirements:

- Preserve underscores.
- Preserve periods.
- Preserve namespace separators.
- Preserve meaningful punctuation.
- Preserve original capitalization.
- Preserve Unicode identifiers.
- Avoid unintended token splitting.
- Avoid destructive normalization.

Use normalization only where it improves matching without changing the original displayed or submitted term.

Do not treat every punctuation character as irrelevant.

Evaluate identifier matching against the actual Meilisearch tokenization behavior.

## 25. Multilingual Suggestions

Support English and Japanese suggestions.

Requirements:

- Preserve Japanese text.
- Support mixed-language technical terms.
- Handle full-width and half-width characters appropriately.
- Preserve original source spelling.
- Support Japanese prefixes where the available lexical retrieval mechanism permits.
- Avoid assuming that Japanese words are separated by whitespace.

Do not automatically translate a suggestion.

Do not generate romanized equivalents unless they already exist in an approved vocabulary or validated existing feature.

Cross-language semantic query suggestions are outside the initial scope.

Ordinary Hybrid Search must continue to provide its existing multilingual semantic retrieval capabilities.

## 26. Deduplicate Suggestions

Deduplicate equivalent suggestions before presentation.

Potential duplicates:

```text
Light Probe
Light Probe
light probe
Light Probe
```

However, preserve meaningful distinctions for case-sensitive programming identifiers.

Do not aggressively collapse identifiers such as:

```text
Texture2D
texture2D
texture2d
```

Use a conservative documented normalization policy.

If an identical candidate appears in both local history and index-derived suggestions, avoid unnecessary duplicate presentation.

Prefer retaining its appropriate history indication when useful.

## 27. Chunk-Level Frequency Bias

Lantern indexes documents as chunks.

A long presentation may contain hundreds of chunks with the same document title.

Do not allow repeated metadata from a large document to dominate suggestion ranking.

Where frequency is used:

- Prefer unique canonical document occurrences.
- Avoid counting repeated titles from each chunk as independent evidence.
- Preserve meaningful terminology occurring across several distinct documents.
- Apply authorization before evaluating occurrence counts.

Do not expose unauthorized document counts through suggestion ranking metadata.

## 28. Candidate Limits

Maintain bounded suggestion retrieval.

Suggested initial limits:

```text
Retrieved candidates: 30
Visible index-derived suggestions: 8
Visible recent searches: 5
Maximum displayed suggestion rows: 10
```

These values are initial evaluation candidates.

Return fewer suggestions when insufficient meaningful candidates exist.

Do not include low-quality candidates merely to fill the dropdown.

Do not issue unbounded additional searches to increase the suggestion count.

# UX-9.5 — Autocomplete User Interface

## 29. Shared Search Input Component

Use a shared search input component where appropriate.

Potential components:

```text
SearchInput
SearchSuggestionDropdown
SearchSuggestionItem
RecentSearchList
SearchHistoryPreferences
```

Reuse existing components whenever possible.

Both search home and search results pages must provide consistent search assistance behavior.

Preserve:

- Search query state.
- Search mode state.
- Category selection.
- Existing submission behavior.
- Existing URL handling.
- Existing responsive layout.
- Lantern branding.

Do not introduce two incompatible autocomplete implementations.

## 30. Suggestion Dropdown

Display suggestions directly beneath the search input.

Conceptual layout:

```text
+---------------------------------------------+
| Light Pr                              Search |
+---------------------------------------------+
| Recent searches                             |
|   Light Probe                            ×  |
|                                             |
| Search suggestions                          |
|   Light Probe Proxy Volume                  |
|   Light Probe Placement                     |
|   Light Probe Interpolation                 |
|                                             |
| Document titles                             |
|   Light Probe Rendering Guidelines          |
+---------------------------------------------+
```

Use compact icons and readable typography.

Clearly distinguish:

- Local search history.
- General search suggestions.
- Document title suggestions.
- Optional spelling suggestions.

Avoid unnecessary cards and decorative elements.

Preserve sufficient visible space for the underlying search results.

## 31. Suggestion Highlighting

Highlight the portion of a candidate corresponding to the current input where reliable.

Example:

```text
Input:
Light Pr

Suggestion:
Light Probe Proxy Volume
```

Use safe structured text rendering.

Do not inject arbitrary HTML into suggestion text.

Preserve the original candidate spelling.

Do not fabricate matches when the candidate was retrieved through typo tolerance or another non-literal matching mechanism.

Autocomplete highlighting must remain separate from the UX-1 document snippet highlighting semantics.

## 32. Suggestion Selection

Define consistent selection behavior.

Recommended initial behavior:

- Clicking a suggestion executes the corresponding query.
- Enter executes the selected suggestion when one is actively selected.
- Enter executes the user's current text when no suggestion is selected.
- Selecting a suggestion preserves the currently selected search mode.
- Selecting a suggestion preserves current category filters.
- Selecting a suggestion resets result pagination according to existing search behavior.

Do not automatically select the first suggestion when the dropdown opens.

Do not silently replace user-entered text.

Optionally provide a separate action to insert a suggestion into the search field without submitting it.

Clearly distinguish query completion from query execution.

## 33. History Selection Context

Search history entries may contain the previously used search mode and category.

Use a predictable restoration policy.

The recommended default is to reuse the historical query text while preserving the currently selected search mode and category.

If full historical context restoration is provided, make it an explicit separate operation.

Do not unexpectedly switch a user from Keyword Search to Hybrid Search merely because a previous search used Hybrid mode.

## 34. Dropdown Visibility

Show the dropdown when:

- The search input receives focus.
- Recent searches are available.
- The user enters a sufficient query prefix.
- Meaningful suggestions are available.

Close or invalidate the dropdown when:

- A search is submitted.
- Escape is pressed.
- The user clicks outside the relevant search control.
- Navigation occurs.
- Search context changes.
- The feature is disabled.

Do not allow an asynchronous suggestion response to reopen a dropdown that the user intentionally closed.

Avoid unnecessary flickering while typing.

## 35. Empty and Loading States

Handle:

- Empty search history.
- No available suggestions.
- Suggestion retrieval in progress.
- Suggestion service unavailable.
- Cancelled suggestion requests.

Keep loading indicators subtle.

Do not block typing while suggestions are loading.

Do not show a large error panel when autocomplete fails.

Ordinary search submission must remain available.

If Meilisearch is unavailable, preserve local history functionality where possible.

## 36. Responsive Design

Use the UX-3 Lantern design system.

Support:

- Desktop layouts.
- Narrow browser windows.
- Browser zoom.
- Light theme.
- Dark theme.
- System theme.
- Long technical terms.
- Long filenames.
- Japanese and mixed-language suggestions.

The dropdown must not cause horizontal page overflow.

Handle long candidate text using safe wrapping or truncation.

Provide access to the complete suggestion when necessary.

Do not clip important selection controls.

# UX-9.6 — Keyboard Navigation and Japanese IME Support

## 37. Keyboard Navigation

Implement conventional autocomplete keyboard behavior.

| Key | Behavior |
|---|---|
| Arrow Down | Select the next available suggestion |
| Arrow Up | Select the previous available suggestion |
| Enter | Submit the selected suggestion or current query |
| Escape | Close the dropdown without modifying the query |
| Tab | Preserve normal focus navigation |

Optional query completion shortcuts may be evaluated separately.

Do not override standard operating system or browser editing shortcuts unnecessarily.

Preserve cursor movement inside the search input.

Do not consume arrow keys when the dropdown is inactive unless required by existing behavior.

## 38. Accessible Combobox Behavior

Use appropriate accessible combobox and listbox semantics.

Follow applicable accessibility practices for:

- Expanded state.
- Controlled suggestion list.
- Active descendant.
- Option selection.
- Accessible names.
- Screen reader announcements.
- Visible keyboard focus.

Keep DOM focus in the search input where appropriate.

Avoid unnecessary focus movement between suggestions.

History deletion controls must remain accessible without accidentally executing the associated query.

Use a semantic structure compatible with the selected accessibility pattern.

## 39. Japanese IME Composition

Correct Japanese IME behavior is a mandatory requirement.

Handle browser composition events, including:

```text
compositionstart
compositionupdate
compositionend
```

Use relevant keyboard composition state where supported.

While composition is active:

- Do not execute ordinary search.
- Do not commit autocomplete selections.
- Do not intercept Enter used to confirm Japanese conversion.
- Do not intercept arrow keys used for IME candidate selection.
- Do not generate network suggestions for unstable intermediate composition text.

After composition completes, update suggestions using the committed input.

Do not assume that browser event ordering is identical across platforms.

Inspect actual Blazor event handling and JavaScript interop behavior.

## 40. Japanese Input Test Scenarios

Verify input sequences such as:

```text
User types:
kansetsushoumei

IME composition:
かんせつしょうめい

IME conversion:
間接照明

User confirms conversion:
Enter

Expected:
The converted text is committed without executing Lantern Search.
```

A subsequent explicit search action may execute the committed query.

Also test:

- Japanese conversion candidate navigation.
- Mixed Japanese and English queries.
- Repeated conversion.
- Conversion cancellation.
- Composition followed by query editing.
- Composition followed by suggestion selection.
- Full-width and half-width characters.

Avoid duplicate suggestion requests caused by both composition-end and subsequent input events.

Verify behavior using actual Japanese IMEs where available.

Synthetic browser events alone are not sufficient to claim complete native IME compatibility.

# UX-9.7 — Zero-Result and Spelling Assistance

## 41. Zero-Result Search Assistance

Improve the existing empty-result experience without changing search relevance settings.

When no documents satisfy the current query, provide useful recovery actions.

Potential actions include:

- Edit the search query.
- Select an available query suggestion.
- Remove an active category filter.
- Try the same query in another search mode.
- Use fewer search terms.
- Select a verified spelling suggestion.

All alternative searches must require explicit user interaction.

Do not automatically weaken the UX-2 ranking score threshold.

Do not automatically switch Hybrid Search to Keyword Search.

Do not automatically remove mandatory access restrictions.

A zero-result search is a valid outcome.

## 42. Spelling Suggestions

Evaluate conservative spelling correction support.

Suggested presentation:

```text
No results found for:
Ligth Probe

Did you mean:
Light Probe
```

Only display a correction when a suitable candidate is supported by authorized indexed terminology or an approved vocabulary.

Do not fabricate corrections.

Do not automatically execute the corrected query.

Do not claim that Meilisearch's typo tolerance necessarily provides a separate corrected-query result.

Inspect the actual search engine response and supported capabilities.

If reliable correction cannot be implemented using existing infrastructure, omit Did You Mean functionality and report the limitation.

## 43. Technical Term Protection

Spelling correction must not damage valid technical identifiers.

Examples:

```text
BRDF
LTC
HLSL
MSAA
TAA
SV_Position
vkCmdDrawIndexed
LIT_NUM_ADDITIVE_LIGHTS_3
```

A term that is absent from a general-purpose dictionary is not necessarily misspelled.

Do not automatically expand acronyms.

Do not automatically rewrite code identifiers.

Apply conservative correction eligibility rules.

Prefer exact authorized corpus evidence.

Keep correction suggestions optional and user-controlled.

## 44. Alternative Search Mode Suggestions

Where useful, allow users to explicitly try the same query using the other available search mode.

Example:

```text
No matching documents found in Keyword Search.

Try Hybrid Search
```

Only display the action when the alternative mode is available.

Do not imply that the alternative mode is guaranteed to produce results.

Preserve query and category context.

Do not issue a second expensive search solely to advertise an unverified result count.

The alternative search must use the established UX-2 relevance policy.

## 45. Optional Filter Relaxation Assistance

If a user-selected category filter is active, provide an explicit option to search across all otherwise authorized categories.

Do not automatically remove user-selected filters.

Never relax mandatory authorization filters.

Do not describe hidden or unauthorized categories in recovery suggestions.

Do not expose counts from inaccessible indexes or documents.

# UX-9.8 — Configuration, Privacy, and Security

## 46. Search Assistance Configuration

Introduce or extend a minimal configuration model.

Illustrative configuration:

```json
{
  "Search": {
    "Assistance": {
      "Enabled": true,
      "Autocomplete": {
        "Enabled": true,
        "MinimumQueryLength": 2,
        "DebounceMilliseconds": 200,
        "CandidateLimit": 30,
        "MaxSuggestions": 8,
        "RequestTimeoutMilliseconds": 1500,
        "MaxQueryCharacters": 512
      },
      "History": {
        "Allowed": true,
        "DefaultEnabled": false,
        "MaxEntries": 50,
        "MaxVisibleEntries": 5,
        "RetentionDays": 90
      },
      "SpellingSuggestions": {
        "Enabled": false
      },
      "ZeroResultAssistance": {
        "Enabled": true
      }
    }
  }
}
```

The configuration structure and numeric values are illustrative.

Reuse existing configuration conventions.

Requirements:

- Validate all configured ranges.
- Preserve administrator overrides.
- Apply consistent defaults in Development and Production.
- Document configuration precedence.
- Include applicable settings in distributed release packages.
- Allow administrators to disable individual capabilities.
- Preserve ordinary search when assistance is disabled.

Do not introduce unnecessary configuration properties.

## 47. Privacy Defaults

Use privacy-preserving defaults.

Recommended initial policy:

- Autocomplete enabled.
- Browser-local history available.
- Persistent history recording disabled until explicitly enabled by the user.
- Server-side query history disabled.
- Cross-user history aggregation disabled.
- Query logging disabled by default.
- External suggestion providers disabled.
- Automatic spelling correction disabled.

Administrator policy may prohibit persistent history even when a user wishes to enable it.

Do not automatically enable historical tracking during an application upgrade.

## 48. Suggestion Endpoint

Introduce a dedicated endpoint only if required by the existing Blazor architecture.

Suggested conceptual route:

```http
POST /api/search/suggestions
```

Illustrative request:

```json
{
  "prefix": "Light Pr",
  "category": "Documents"
}
```

Illustrative response:

```json
{
  "suggestions": [
    {
      "text": "Light Probe",
      "kind": "TechnicalTerm"
    },
    {
      "text": "Light Probe Proxy Volume",
      "kind": "TechnicalTerm"
    }
  ]
}
```

An internal application service call may be more appropriate for the existing interactive server architecture.

Use the smallest maintainable approach.

Requirements:

- Validate input length.
- Validate category values.
- Enforce current authorization.
- Apply request and response limits.
- Support cancellation.
- Avoid exposing raw search engine responses.
- Preserve reverse proxy and PathBase compatibility.

Do not expose privileged Meilisearch credentials.

## 49. Authorization Requirements

Autocomplete is an information disclosure surface.

A suggestion can reveal confidential information even without exposing the complete source document.

Examples include:

- Confidential project names.
- Unreleased product names.
- Private source code identifiers.
- Restricted document titles.
- Internal directory names.

Every index-derived suggestion must respect the current authorized search scope.

Do not assume that document title visibility is equivalent to permission to expose all derived terminology.

Use explicit field exposure and suggestion-source policies.

If a source contains mixed-access documents and candidate authorization cannot be verified, exclude it from suggestion retrieval.

Fail closed rather than exposing unauthorized terminology.

## 50. Prevent Suggestion Enumeration Abuse

Autocomplete must not become an unrestricted index vocabulary enumeration endpoint.

Apply appropriate:

- Minimum prefix requirements.
- Maximum query lengths.
- Candidate limits.
- Response size limits.
- Per-client rate limits.
- Concurrent request limits.
- Authorization filters.

Do not return unrestricted document lists for an empty prefix.

Empty-input assistance should normally consist only of permitted local recent history.

Recognize that rate limiting cannot prevent all enumeration of information that is intentionally accessible.

Do not claim that suggestion limits make exposed data confidential.

## 51. Safe Content Rendering

Treat all suggestions as untrusted text.

Prevent:

- HTML injection.
- JavaScript injection.
- Malicious SVG.
- Attribute injection.
- Unsafe links.
- Invalid highlight marker handling.

Use normal Razor encoding.

Do not use raw MarkupString for untrusted suggestion text.

Selecting a suggestion must populate or submit a search query.

A suggestion must not execute a command, activate a custom URI, download a file, or invoke the Desktop Helper.

## 52. Browser Storage Security

Handle browser-local history carefully.

Requirements:

- Store only necessary search history fields.
- Do not store authentication tokens.
- Do not store document content.
- Do not expose stored history to external scripts.
- Handle corrupted storage safely.
- Handle multiple browser tabs where practical.
- Apply identity and deployment scoping where supported.
- Respect history deletion and disable operations.

Do not use browser storage as an authorization mechanism.

Do not claim that LocalStorage provides encryption or confidentiality.

Private or shared-browser installations should be able to prohibit history persistence.

## 53. Caching and Authorization

If suggestion caching is introduced, use bounded storage.

Potential cache key components:

- Effective query prefix.
- Category.
- Index identity.
- Authorization scope.
- Suggestion configuration.
- Relevant content revision.

Never share restricted candidates across incompatible authorization scopes.

Invalidate or refresh cached suggestions after:

- Document deletion.
- Crawler removal.
- Source access revocation.
- Relevant index updates.
- Authentication changes.
- Suggestion policy changes.

If timely authorization-safe cache invalidation cannot be guaranteed, do not cache restricted suggestion results.

Avoid inappropriate shared HTTP caching.

## 54. Logging Policy

Use bounded structured diagnostics.

Potential fields:

- Suggestion request duration.
- Candidate count.
- Returned suggestion count.
- Request cancellation.
- Timeout events.
- Cache hit or miss.
- Rate-limit events.

Do not log raw query prefixes by default.

Do not log:

- Complete local search history.
- Retrieved private terminology.
- Full document contents.
- API keys.
- Authorization headers.
- Administrative credentials.
- Complete embedding vectors.

Allow sensitive query logging only through explicitly enabled administrator diagnostics.

Do not introduce telemetry or external analytics dependencies.

# UX-9.9 — Performance and Regression Verification

## 55. Debounce Policy

Introduce or reuse input debouncing.

Suggested initial delay:

```text
200 milliseconds
```

Evaluate a practical range such as:

```text
100–300 milliseconds
```

Requirements:

- Avoid issuing a backend request for every keystroke.
- Avoid querying during active IME composition.
- Cancel obsolete scheduled requests.
- Cancel in-flight requests where supported.
- Preserve responsive typing.
- Do not delay explicit search submission.

Use the existing Blazor rendering model appropriately.

Do not introduce unnecessary server round trips for every local UI state change.

## 56. Stale Response Prevention

Asynchronous suggestion requests may complete out of order.

For example:

```text
Request A:
Light

Request B:
Light Probe

Request B completes first.

Request A completes later.
```

The response for Request A must not replace the suggestions belonging to Request B.

Use an appropriate combination of:

- Cancellation tokens.
- Monotonically increasing request versions.
- Current input validation.
- Current category validation.
- Component lifecycle validation.

Cancellation alone may not be sufficient to prevent late responses.

Do not update disposed components.

Do not reopen a closed dropdown because of an obsolete response.

## 57. Minimum Query Length

Use a configurable minimum query length for index-derived suggestions.

An initial candidate is two committed Unicode characters.

Evaluate appropriate handling for Japanese input.

A meaningful Japanese term may be shorter than an equivalent English term.

Do not count UTF-16 surrogate halves as independent user-visible characters.

Document whether the limit is based on Unicode scalar values, grapheme clusters, or another defined representation.

Do not apply the autocomplete minimum length to ordinary search submission.

Users must still be able to search for valid short technical identifiers.

## 58. Resource Requirements

Avoid:

- Query embedding generation during autocomplete.
- Additional inference models.
- One request per keystroke.
- Unbounded vocabulary retrieval.
- Full-document retrieval for suggestions.
- Repeated document parsing.
- Source file reads.
- Automatic recrawling.
- Large browser caches.
- Unbounded server caches.
- External network dependencies.

Reuse existing HTTP connection pooling.

Preserve asynchronous execution and cancellation.

Ordinary search must not incur additional suggestion requests after submission unless the user explicitly begins another query-editing interaction.

## 59. Performance Targets

Establish realistic performance targets using the existing local deployment environment.

Suggested initial goals:

| Metric | Initial target |
|---|---:|
| Local history availability | Within 50 ms |
| Backend suggestion response P95 | Within 200 ms |
| Input-to-dropdown P95, including debounce | Within 400 ms |
| Query embedding requests during autocomplete | 0 |
| Maximum concurrent suggestion requests per input | 1 active logical request |
| Ordinary search overhead | No material regression |

These values are evaluation targets, not guaranteed performance.

Measure actual behavior.

Distinguish:

- Browser rendering time.
- Debounce delay.
- Network latency.
- Search engine latency.
- Candidate processing time.
- End-to-end interaction latency.

If targets cannot be achieved, report the measured bottleneck and justify the selected trade-off.

## 60. Suggestion Quality Evaluation

Extend or reuse the UX-2 evaluation infrastructure where appropriate.

Create a deterministic suggestion evaluation dataset.

Illustrative fixture:

```json
{
  "prefix": "Light Pr",
  "category": "Documents",
  "expectedCandidates": [
    "Light Probe",
    "Light Probe Proxy Volume"
  ],
  "irrelevantCandidates": [
    "Libre Writer",
    "test"
  ]
}
```

Include:

- English technical prefixes.
- Japanese prefixes.
- Mixed-language terms.
- Source code identifiers.
- Filenames.
- Document titles.
- Section headings.
- Typographical errors.
- Short prefixes.
- No-match prefixes.
- Restricted-source terminology.

Assign expected relevance before evaluating candidate ranking.

Do not optimize exclusively for graphics-related terminology.

## 61. Suggestion Evaluation Metrics

Measure suitable metrics such as:

- Expected candidate recall@K.
- Precision@K.
- Mean Reciprocal Rank.
- Duplicate suggestion rate.
- Irrelevant suggestion rate.
- Authorized source compliance.
- Prefix matching correctness.
- Technical identifier preservation.
- End-to-end suggestion latency.
- Query embedding request count.

Do not claim complete vocabulary recall when only a limited evaluation dataset is available.

If a terminology index is introduced, compare its quality and maintenance cost against the existing-index retrieval approach.

## 62. Representative Evaluation Queries

Include representative examples:

| Input prefix | Expected candidate type |
|---|---|
| Light Pr | Light Probe |
| Global Ill | Global Illumination |
| Temporal Anti | Temporal Anti-Aliasing |
| Screen Space | Screen Space Reflections |
| SV_ | SV_Position |
| Texture2 | Texture2D |
| std::vec | std::vector |
| vkCmdDraw | vkCmdDrawIndexed |
| Lighting.hl | Lighting.hlsl |
| 間接 | 間接照明 |
| 光源 | Authorized lighting terminology |
| 球面収 | 球面収差 |

These examples must correspond to actual controlled fixture data.

Do not require a suggestion to appear when the corresponding term is absent from all authorized sources.

## 63. Unit Tests

Add unit tests covering:

### Search History

- History recording after explicit submission.
- No recording during typing.
- Duplicate entry handling.
- Recency ordering.
- Individual entry deletion.
- Clear all history.
- Disabled history.
- Maximum entry count.
- Expired entries.
- Malformed stored data.
- Identity isolation.

### Suggestion Processing

- Valid input prefix.
- Empty prefix.
- Minimum query length.
- Maximum query length.
- Exact prefix matching.
- Technical identifier preservation.
- Japanese text preservation.
- Unicode normalization.
- Duplicate candidate removal.
- Candidate limits.
- Category preservation.

### Asynchronous Behavior

- Debounce.
- Cancellation.
- Out-of-order responses.
- Closed dropdown state.
- Changed category.
- Changed query.
- Component disposal.

### Configuration

- Disabled feature.
- Invalid numeric values.
- Administrator overrides.
- History prohibited by deployment policy.
- Spelling suggestions disabled.

## 64. Meilisearch Integration Tests

Use the actual bundled Meilisearch version.

Verify:

- Prefix-based metadata retrieval.
- Title suggestions.
- Filename suggestions.
- Heading suggestions where implemented.
- Requested attribute restrictions.
- Category filters.
- Mandatory authorization filters.
- Candidate retrieval limits.
- Repeated chunk metadata handling.
- Distinct behavior.
- Technical identifier tokenization.
- Japanese prefix behavior.
- Missing suggestion results.

Use isolated test indexes.

Do not modify Production index settings during tests.

Verify that autocomplete requests do not generate query embeddings.

## 65. Browser and UI Tests

Verify:

- Search home autocomplete.
- Search result autocomplete.
- Recent search presentation.
- History deletion.
- History clearing.
- History disable behavior.
- Suggestion selection.
- Ordinary search submission.
- Keyboard navigation.
- Enter behavior.
- Escape behavior.
- Category preservation.
- Keyword mode preservation.
- Hybrid mode preservation.
- Loading state.
- Empty suggestion state.
- Suggestion service failure.
- Rapid typing.
- Rapid focus changes.
- Stale response prevention.
- Light theme.
- Dark theme.
- System theme.
- Browser zoom.
- Responsive layout.
- Accessible combobox behavior.

Use existing browser automation infrastructure where available.

## 66. Japanese IME Verification

Perform automated composition-event tests.

Additionally perform actual manual IME verification in supported environments where available.

Target representative environments:

- Windows with Microsoft Japanese IME.
- Linux with a supported Japanese input method.
- Mozilla Firefox.
- Google Chrome.
- Microsoft Edge.

Verify:

- Composition start.
- Intermediate composition.
- Conversion candidate selection.
- Enter used to confirm conversion.
- Composition completion.
- Explicit search submission after conversion.
- Mixed Japanese and English input.

Clearly distinguish simulated composition testing from real operating system IME testing.

Do not claim that untested browser and IME combinations are supported without qualification.

## 67. Security Regression Tests

Add direct backend and UI tests covering:

- Unauthorized terminology disclosure.
- Restricted document title suggestions.
- Restricted filename suggestions.
- Cross-category authorization bypass.
- Cross-user history leakage.
- Cross-deployment storage leakage.
- Arbitrary index selection.
- Filter injection.
- Excessive request sizes.
- Excessive candidate limits.
- Rate-limit enforcement.
- Malicious suggestion content.
- HTML and script injection.
- Unsafe suggestion links.
- Stale authorization caches.
- Deleted document terminology.
- Revoked crawler access.
- Sensitive query logging.
- Unauthorized cache reuse.

Use controlled fixtures containing distinguishable restricted terms.

Verify that restricted terms cannot be retrieved through partial prefixes, typo-tolerant matches, or alternate suggestion categories.

Do not rely exclusively on UI hiding.

## 68. Representative Test Fixtures

### Fixture A — Technical Terminology

Indexed authorized documents contain:

```text
Light Probe
Light Probe Proxy Volume
Global Illumination
Temporal Anti-Aliasing
```

Expected:

- Relevant prefixes produce meaningful suggestions.
- Complete technical terms are preserved.
- Unrelated candidates do not dominate the dropdown.

### Fixture B — Source Code

Indexed files include:

```text
Lighting.hlsl
RenderTarget.cpp
ShaderCompiler.cs
```

Available technical metadata includes:

```text
SV_Position
Texture2D
std::vector
```

Expected:

- Filenames and identifiers remain intact.
- Punctuation and underscores are preserved.
- Valid identifiers are not automatically corrected.

### Fixture C — Japanese Content

Indexed documents contain:

```text
間接照明
間接光
光源
球面収差
```

Expected:

- Japanese suggestions are readable.
- Input composition does not execute searches prematurely.
- Committed Japanese input can retrieve supported candidates.

### Fixture D — Repeated Chunk Metadata

A single presentation contains hundreds of indexed chunks with the same document title.

Expected:

- The title does not appear hundreds of times.
- Repeated metadata does not unfairly dominate suggestion ranking.

### Fixture E — Restricted Terminology

A restricted document contains a unique internal project name.

Expected:

- Unauthorized users cannot discover that name through autocomplete.
- Cached suggestions respect permission revocation.

### Fixture F — Shared Browser

Two authenticated users use the same browser profile.

Expected:

- One user's history is not presented to the other.
- Logout and identity changes apply the documented history policy.

### Fixture G — Suggestion Service Failure

Meilisearch is temporarily unavailable during input.

Expected:

- Typing remains responsive.
- Local recent history remains available where permitted.
- Ordinary search retains its existing service-unavailable behavior.
- Autocomplete does not crash the search page.

## 69. Preserve Search Relevance

UX-9 must not alter the established UX-2 search quality configuration.

Preserve:

- Semantic ratio.
- Ranking score threshold.
- Embedder distribution.
- Embedding model.
- Pooling behavior.
- Ranking rules.
- Ordinary searchable attributes.
- Representative passage selection.
- Document-level deduplication.

If suggestion retrieval needs different lexical settings, isolate those settings from ordinary search.

Do not weaken ordinary relevance filtering to produce more autocomplete candidates.

Do not automatically rewrite a submitted query.

## 70. Native MCP Compatibility

Preserve Integration-1 Native MCP behavior.

Do not automatically record MCP queries in browser-local history.

Do not aggregate MCP queries into popular search suggestions.

Do not expose user search history through MCP.

Do not change MCP ranking or authorization settings.

A future Lantern-specific suggestion MCP tool may be considered separately if a concrete use case exists.

Do not introduce such a tool during UX-9.

## 71. Accessibility and Localization

Use the existing UX-3 design system.

Preserve:

- Light theme.
- Dark theme.
- System theme.
- Shared typography.
- Shared SVG icons.
- Accessible focus indicators.
- Responsive layouts.

Suggested localized labels:

| English | Japanese |
|---|---|
| Recent searches | 最近の検索 |
| Search suggestions | 検索候補 |
| Clear history | 検索履歴を消去 |
| Remove from history | 履歴から削除 |
| Remember my searches | 検索履歴を保存する |
| Did you mean | もしかして |
| Try Hybrid Search | ハイブリッド検索を試す |
| Try Keyword Search | キーワード検索を試す |
| Search all categories | すべてのカテゴリを検索 |
| No suggestions available | 検索候補はありません |

Use existing localization resources.

Do not translate original indexed technical terminology automatically.

# UX-9.10 — Documentation and Production Release Integration

## 72. Backward Compatibility

Existing Lantern installations must remain functional without mandatory configuration changes.

Preserve:

- Existing document databases.
- Existing canonical document identifiers.
- Existing chunk identifiers.
- Existing search indexes.
- Existing embeddings.
- Existing crawler definitions.
- Existing search settings.
- Existing administrator credentials.
- Existing document access policies.
- Existing preview functionality.
- Existing MCP configuration.
- Existing Desktop Helper configuration.

Do not require recrawling or embedding regeneration solely to enable autocomplete or local history.

If a dedicated suggestion index is introduced, provide a controlled initialization and incremental update mechanism.

Do not automatically delete or recreate Production document indexes.

## 73. Documentation Updates

Update English and Japanese documentation.

Suggested locations:

```text
docs/
    en/
        usage/
            search-assistance.md
        administration/
            search-assistance-configuration.md
        development/
            suggestion-retrieval.md

    ja/
        usage/
            search-assistance.md
        administration/
            search-assistance-configuration.md
        development/
            suggestion-retrieval.md
```

Adapt the paths to existing repository conventions.

Document:

- Search autocomplete.
- Suggestion sources.
- Local search history.
- History privacy behavior.
- History deletion.
- History disable controls.
- Technical identifier support.
- Japanese IME behavior.
- Keyboard shortcuts.
- Category-aware suggestions.
- Zero-result assistance.
- Optional spelling suggestions.
- Administrator configuration.
- Authorization restrictions.
- Suggestion caching.
- Performance considerations.
- Browser limitations.
- Troubleshooting.

Update MkDocs navigation and relevant README sections.

Clearly explain that autocomplete uses lexical retrieval even when Hybrid Search is selected.

## 74. GitHub Actions Integration

Extend existing CI and release validation.

Add deterministic tests covering:

- Suggestion service configuration.
- Lexical suggestion retrieval.
- History processing.
- Authorization.
- Candidate limits.
- Technical terminology preservation.
- Composition event handling.
- Search state preservation.
- Ordinary search regression.

Do not require:

- External AI services.
- Additional embedding models.
- External autocomplete providers.
- Public internet connectivity.
- Real private document collections.

Use controlled fixtures.

Clean up temporary indexes and processes.

Preserve existing release archive generation and publication.

Do not weaken existing release validation.

## 75. Production Release Verification

Verify actual published Windows and Linux Lantern packages.

Do not force ASPNETCORE_ENVIRONMENT=Development.

Verify:

1. Lantern starts successfully.
2. Existing indexes remain compatible.
3. Autocomplete is available according to effective configuration.
4. Search suggestions originate from authorized sources.
5. Local history respects the configured privacy policy.
6. History can be cleared and disabled.
7. Search input remains responsive.
8. Rapid typing does not create unbounded requests.
9. Japanese composition does not prematurely execute searches.
10. Search mode remains preserved.
11. Category selection remains preserved.
12. Ordinary Keyword Search remains functional.
13. Ordinary Hybrid Search remains functional.
14. Autocomplete does not generate embeddings.
15. Zero-result assistance does not silently change search policy.
16. Restricted terminology is not exposed.
17. Existing document preview remains functional.
18. Existing matching passage functionality remains functional.
19. Existing Desktop Helper behavior remains functional.
20. Existing MCP behavior remains functional.
21. Existing branding and themes remain consistent.
22. All required assets are locally available.
23. No mandatory external service is introduced.

Preserve existing Production smoke tests.

Do not report a scenario as verified when the required environment was unavailable.

## 76. Suggested Source Organization

The following structure is illustrative:

```text
src/
    Lantern.Core/
        Search/
            SearchSuggestion.cs
            SearchSuggestionKind.cs
            SearchAssistanceOptions.cs

    Lantern.Infrastructure/
        Search/
            SearchSuggestionService.cs
            SuggestionCandidateRanker.cs
            SuggestionDeduplicator.cs

    Lantern.Web/
        Components/
            Search/
                SearchInput.razor
                SearchSuggestionDropdown.razor
                SearchSuggestionItem.razor
                RecentSearchList.razor
                SearchHistoryPreferences.razor
                ZeroResultAssistance.razor

        Services/
            Search/
                SearchAssistanceService.cs

        Endpoints/
            SearchSuggestionEndpoints.cs

        wwwroot/
            js/
                search-assistance.js
                search-history.js

            css/
                search-assistance.css

tests/
    Lantern.UnitTests/
        Search/
            Assistance/

    Lantern.IntegrationTests/
        Search/
            Assistance/

scripts/
    evaluation/
        evaluate_suggestions.py

docs/
    en/
        usage/
            search-assistance.md

    ja/
        usage/
            search-assistance.md
```

Adapt the implementation to the actual repository structure.

Do not create every suggested class, service, or endpoint unless it has a clear responsibility.

Reuse existing search components, browser storage utilities, and Meilisearch request builders.

## 77. Preserve Existing Features

Do not regress:

- UX-1 query-aware snippets.
- UX-2 Hybrid Search relevance.
- UX-3 Lantern branding.
- UX-4 Document Access API.
- UX-5 Document Preview.
- UX-6 Source Location.
- UX-7 Multiple Matching Passages.
- UX-8 Desktop Helper.
- Integration-1 Native MCP integration.
- Keyword Search.
- Hybrid Search.
- Search mode persistence.
- Category filtering.
- Pagination.
- Document-level deduplication.
- Existing document title links.
- Download.
- Copy Path.
- Copy Dir.
- Copy URL.
- Existing administrator authentication.
- Existing crawler scheduling.
- Existing access policies.
- English and Japanese localization.

## 78. Non-Goals

The following items are outside the scope of UX-9:

- Replacing Meilisearch.
- Embedding model replacement.
- Semantic autocomplete on every keystroke.
- LLM-generated query suggestions.
- Automatic query rewriting.
- Automatic query expansion.
- Automatic synonym generation.
- AI chat integration.
- RAG chat.
- Personalized user profiling.
- Cross-user search history aggregation.
- Global popular query analytics.
- External telemetry.
- External autocomplete services.
- Mandatory new terminology extraction models.
- Full document content retrieval through suggestions.
- Original file activation through autocomplete.
- Custom MCP tools.
- Similar document retrieval.
- Mandatory index rebuilding.
- Mandatory full-corpus embedding regeneration.

Similar document retrieval belongs to UX-10.

## 79. Prohibited Workarounds

Do not:

- Generate an embedding for every typed character.
- Execute Hybrid Search for every autocomplete request.
- Execute a backend request during active IME composition.
- Submit a search when Enter confirms Japanese conversion.
- Automatically select the first suggestion without user interaction.
- Silently replace the submitted query.
- Automatically weaken relevance thresholds.
- Automatically switch search modes.
- Remove mandatory authorization filters.
- Fabricate terminology.
- Fabricate spelling corrections.
- Expose restricted document titles.
- Expose unauthorized source code identifiers.
- Expose private filesystem paths unnecessarily.
- Store user history on the server without explicit design approval.
- Share browser history across user identities.
- Continue recording history after it is disabled.
- Introduce cross-user behavioral tracking.
- Render untrusted suggestion text as raw HTML.
- Execute custom URI schemes from suggestion text.
- Allow stale responses to overwrite current suggestions.
- Use unbounded candidate retrieval.
- Use unbounded history storage.
- Use unbounded caches.
- Change Production index settings on each request.
- Automatically recrawl documents.
- Automatically rebuild Production indexes.
- Regenerate existing embeddings unnecessarily.
- Introduce mandatory external runtime dependencies.
- Force Development mode.
- Disable failing regression tests.
- Fabricate suggestion quality or performance measurements.

## 80. Acceptance Criteria

UX-9 is complete when:

### Search Assistance

- [ ] Search autocomplete works on the search home page.
- [ ] Search autocomplete works on the search results page.
- [ ] Suggestions originate from actual authorized indexed data.
- [ ] Document title suggestions work.
- [ ] Filename suggestions work.
- [ ] Available technical terminology is preserved.
- [ ] Candidate retrieval and output remain bounded.
- [ ] Duplicate suggestions are removed conservatively.

### Search History

- [ ] Browser-local search history works.
- [ ] History is recorded only after explicit search submission.
- [ ] History can be enabled and disabled.
- [ ] Individual entries can be removed.
- [ ] All history can be cleared.
- [ ] History retention and storage limits are enforced.
- [ ] Administrator privacy policy is respected.
- [ ] History is not shared across incompatible user scopes.
- [ ] No centralized search history database is required.

### Input Experience

- [ ] Keyboard navigation works.
- [ ] Enter behavior is predictable.
- [ ] Escape closes suggestions without changing the query.
- [ ] Japanese IME composition is handled correctly.
- [ ] Confirming Japanese conversion does not submit a search.
- [ ] Technical identifiers preserve meaningful punctuation.
- [ ] Rapid typing remains responsive.
- [ ] Obsolete responses cannot overwrite current suggestions.
- [ ] Search submission remains available when suggestions fail.

### Search Integration

- [ ] Keyword mode remains preserved.
- [ ] Hybrid mode remains preserved.
- [ ] Category filters remain preserved.
- [ ] Ordinary search ranking remains unchanged.
- [ ] Autocomplete does not generate embeddings.
- [ ] Zero-result recovery actions require explicit user interaction.
- [ ] Optional spelling suggestions do not silently rewrite queries.

### Security and Privacy

- [ ] Unauthorized indexed terminology is not disclosed.
- [ ] Restricted document metadata is not disclosed.
- [ ] Mandatory authorization filters are enforced.
- [ ] Request and response limits are enforced.
- [ ] Suggestion caches respect authorization boundaries.
- [ ] Untrusted suggestions cannot execute code.
- [ ] Search history is not exposed through MCP.
- [ ] Sensitive query logging is disabled by default.
- [ ] Security regression tests pass.

### Performance and Deployment

- [ ] Suggestion latency is measured.
- [ ] Ordinary search performance remains acceptable.
- [ ] No additional mandatory model is introduced.
- [ ] No external autocomplete service is required.
- [ ] Existing indexes remain compatible.
- [ ] Unnecessary recrawling and embedding regeneration are avoided.
- [ ] Lantern branding and themes remain functional.
- [ ] Windows Production verification succeeds.
- [ ] Linux Production verification succeeds.
- [ ] English and Japanese documentation is updated.

Do not report UX-9 as complete if Japanese IME input causes unintended search submissions, autocomplete exposes unauthorized terminology, or ordinary search performance materially regresses without an explained and approved trade-off.

## 81. Implementation Report

Provide a final implementation report containing the following sections.

### Executive Summary

- Implemented search assistance capabilities.
- Main usability improvements.
- Selected suggestion architecture.
- Main privacy decisions.
- Remaining limitations.

### Existing Architecture Analysis

- Existing search input behavior.
- Existing search state management.
- Available indexed metadata.
- Existing Meilisearch capabilities.
- Existing browser storage mechanisms.
- Existing authorization boundaries.

### Suggestion Retrieval

- Candidate sources.
- Meilisearch request construction.
- Prefix matching behavior.
- Technical identifier handling.
- Japanese matching behavior.
- Candidate ranking.
- Deduplication.
- Category filtering.
- Candidate and response limits.
- Dedicated suggestion index evaluation, if applicable.

### Search History

- Storage mechanism.
- Deployment and identity scoping.
- Recording policy.
- Retention policy.
- Deletion behavior.
- Privacy controls.
- Browser storage failure handling.

### User Interface

- Search home integration.
- Search results integration.
- Suggestion dropdown.
- Keyboard navigation.
- Accessibility.
- Theme integration.
- Zero-result assistance.
- Optional spelling suggestions.

Provide representative screenshots.

### Japanese IME Verification

Report:

- Tested operating systems.
- Tested browsers.
- Tested input methods.
- Automated composition-event results.
- Actual native IME verification results.
- Remaining compatibility limitations.

### Suggestion Quality

Report measured:

- Candidate recall@K.
- Precision@K.
- Mean Reciprocal Rank.
- Duplicate suggestion rate.
- Irrelevant suggestion rate.
- Technical identifier preservation.
- Japanese suggestion quality.
- Authorized source compliance.

Provide representative examples for Light Pr, SV_, and 間接.

### Security and Privacy Verification

- Suggestion authorization.
- Restricted terminology tests.
- History isolation.
- Cache isolation.
- Safe rendering.
- Rate limiting.
- Query logging policy.
- Permission revocation handling.
- Remaining privacy limitations.

### Performance

Provide measured results for:

| Metric | Before | After |
|---|---|---|
| Ordinary search median latency | Measured | Measured |
| Ordinary search P95 latency | Measured | Measured |
| Ordinary search request count | Measured | Measured |
| Query embedding requests per ordinary search | Measured | Measured |

Also report:

- Local history retrieval latency.
- Backend suggestion median latency.
- Backend suggestion P95 latency.
- End-to-end autocomplete latency.
- Debounce delay.
- Candidate processing time.
- Cancellation behavior.
- Suggestion request frequency.
- Query embedding requests during autocomplete.
- Cache memory consumption, if applicable.

### Release Integration

- Modified files.
- New configuration settings.
- Index settings changes.
- Migration requirements.
- Re-embedding requirements.
- Unit test results.
- Integration test results.
- Browser test results.
- Windows verification.
- Linux verification.
- GitHub Actions results.
- Production smoke test results.
- Documentation changes.

### Follow-Up Recommendations

Identify remaining limitations and future improvements.

Potential topics include:

- UX-10 Similar Documents.
- Improved technical vocabulary extraction.
- Optional semantic query suggestions.
- Additional language-specific tokenization support.
- Administrator-managed terminology dictionaries.
- Improved spelling assistance.

Clearly distinguish verified implementation results, design decisions, assumptions, unsupported scenarios, and untested environments.

Never fabricate relevance measurements, privacy guarantees, compatibility results, or performance measurements.
