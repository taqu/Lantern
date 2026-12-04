# Matching Passages

[日本語版](matching-passages.ja.md) · Developer reference: [passage-retrieval.md](passage-retrieval.md)

Search results still show one result per document, with the passage that ranked best (the
*representative passage*). When a document has other relevant passages — for example a
presentation that discusses Light Probes on slides 12, 28 and 46 — select **Show matching
passages** under the result to see them without opening the document.

## Using it

- **Show matching passages** expands a result; **Hide matching passages** collapses it. The
  button exposes its state to assistive technology (`aria-expanded`) and works with Tab and Enter.
- Nothing is loaded until you expand a result. The search page never requests passages for
  every result.
- The result card keeps its representative passage. The expanded list shows the **other**
  distinct passages, with their page, slide, worksheet range or lines
  ([Source locations](source-locations.md)), the query terms highlighted where they literally
  occur, and **Preview this passage**, which opens the [document preview](document-preview.md)
  at that passage (a PDF opens at its page).
- **Relevance** (default) orders passages by the search engine's ranking inside the document;
  **Best match** marks the top one. **Source order** orders them as they appear in the document
  (page, slide, row and line order). Switching order never runs another search.
- The first few passages are shown; **Show more** reveals the rest of what was found.
- Expanding a result never changes the result list, its order or its representative passage.
  A new search, mode, category or page closes every expanded result.

The list is bounded, not exhaustive: Lantern examines a limited number of candidate passages
per document (30 by default) and returns at most 10 distinct passages. "Showing the best matches
found; the list is limited" means a limit was reached; it does not prove that more relevant
passages exist. Matching passages are not a way to read a whole document — use the preview for
that.

## Which passages are shown

- **Keyword mode:** passages whose body text matches the query, with the search engine's normal
  prefix and typo tolerance. A match in the document title alone (which every passage repeats)
  does not make a passage match.
- **Hybrid mode:** the engine's hybrid ranking with the same semantic ratio and threshold as the
  search, plus a passage policy: a passage is shown when its text contains a query term
  literally, or when its semantic score is at least `SemanticOnlyThreshold` (0.86). This keeps
  relevant passages in other languages (an English query can show a Japanese passage, without
  highlights) while leaving out short unrelated text such as closing slides.
- Lantern never adds unrelated passages to fill the list and never lowers thresholds when few
  passages are found.
- **Duplicates** are removed conservatively: the same indexed passage, passages that cover the
  same original source lines or worksheet rows (verified line maps, 70 % overlap of the smaller
  one), or identical text at the same recorded location. Two different passages on the same
  page or slide are both kept, and identical text at different places is kept.

### Why a stricter hybrid policy

The document-level threshold (0.6) decides which *documents* are relevant. Inside one document
almost every passage of a relevant document clears it, because the document title is part of
every passage's embedding and short texts score in a narrow band. Measured on a labelled set
(3 documents in English and Japanese, 17 passages, 7 queries, graded 0–3; real Granite model):

| Policy | Passages shown | Relevant | Irrelevant | Precision | Recall |
|---|---|---|---|---|---|
| Inherited threshold 0.6 only | 119 | 15 | 104 | 0.13 | 1.00 |
| Absolute score ≥ 0.84 | 12 | 9 | 3 | 0.75 | 0.60 |
| Relative to best passage (−0.10) | 99 | 14 | 85 | 0.14 | 0.93 |
| Literal term or score ≥ 0.82 | 25 | 12 | 13 | 0.48 | 0.80 |
| **Literal term or score ≥ 0.86 (default)** | **14** | **10** | **4** | **0.71** | **0.67** |

The set is small: treat the numbers as evidence for the policy, not as a general quality claim.
Lowering `SemanticOnlyThreshold` (for example to 0.82) shows more semantic passages at the cost
of more noise; `null` shows everything above the inherited threshold.

## Access

Matching passages are indexed text beyond the result snippet, so they follow the
[document preview](document-preview.md) policy, checked again on every expansion:
`DocumentAccess:Enabled`, the crawler's **Allow document access**, the file still existing in
the crawler root, `DocumentPreview:Enabled` and `AllowExtractedTextPreview`, and for web pages
`AllowWebContentPreview`. Revoking access or deleting the file takes effect on the next
expansion. Results that may not show more text have no expansion button. If the document was
re-indexed after you searched, Lantern asks you to search again instead of mixing old and new
passages.

MCP clients are unchanged: native MCP search already returns individual passages and is not
given this feature.

## Configuration

```json
"MatchingPassages": {
  "Enabled": true,
  "InitialPassageCount": 3,
  "MaxPassagesPerDocument": 10,
  "CandidateLimit": 30,
  "RankingScoreThreshold": null,
  "SemanticOnlyThreshold": 0.86,
  "OverlapThreshold": 0.7,
  "MaxSnippetCharacters": 600,
  "MaxResponseCharacters": 10000
}
```

| Setting | Default | Meaning |
|---|---|---|
| `Enabled` | `true` | Master switch. Requires Hybrid Search (the passage index) and the preview text policy |
| `InitialPassageCount` | `3` | Passages shown before **Show more** (1–`MaxPassagesPerDocument`) |
| `MaxPassagesPerDocument` | `10` | Distinct passages returned per document (1–50) |
| `CandidateLimit` | `30` | Passages examined per expansion, in one search request (`MaxPassagesPerDocument`–200) |
| `RankingScoreThreshold` | `null` | Hybrid threshold; `null` inherits `HybridSearch:RankingScoreThreshold`. A value can only make it stricter |
| `SemanticOnlyThreshold` | `0.86` | Hybrid passages without a literal query term need this score (0–1, or `null`) |
| `OverlapThreshold` | `0.7` | Share of the smaller passage's verified source lines that makes it a duplicate (0–1] |
| `MaxSnippetCharacters` | `600` | Characters per passage snippet (100–5000) |
| `MaxResponseCharacters` | `10000` | Characters per expansion (`MaxSnippetCharacters`–200000) |

Invalid values stop Lantern at startup. Precedence is the usual Lantern order (packaged
`appsettings.json`, then `config/appsettings.json`, then environment variables such as
`MatchingPassages__Enabled=false`). Changes require a restart. No index change, recrawl or
re-embedding is needed: the feature uses the existing passage index.

## Troubleshooting

| Symptom | Cause |
|---|---|
| No **Show matching passages** button | Feature disabled, Hybrid Search disabled (no passage index), document access or text preview not allowed for the source, or a web page without `AllowWebContentPreview` |
| "No additional matching passages." | The document has no other passage that satisfies the policy, or it is indexed as a single passage |
| "Matching passages are not available for this document." | Access was revoked or is not allowed |
| "This document changed after you searched." | It was re-indexed; search again |
| "Matching passages are temporarily unavailable." | Meilisearch could not be reached; use Retry |
| Legacy documents show fewer duplicates removed | Documents indexed before structured source locations have no verified line maps; duplicates are then only removed when the text and location are identical ([refresh](source-locations.md#upgrading-existing-installations)) |
