# Lantern Search Quality Evaluation (Development Only)

Development utilities for measuring Lantern hybrid search relevance.

These scripts are not part of the Lantern runtime. They require a running Lantern instance
with Meilisearch accessible.

## Scripts

| Script | Purpose |
|---|---|
| `evaluate_search.py` | Evaluate one search configuration against a labeled dataset |
| `compare_configurations.py` | Sweep multiple semantic ratios or thresholds and compare |
| `../validate-embeddings.py` | Validate embedding correctness against the official reference model |

## Quick start

### 1. Obtain a Meilisearch search API key

In a running Lantern development instance, the master key is in
`AppData/secrets/meilisearch_master_key.txt`. Use it with Meilisearch to generate
a search-scoped key, or use the master key directly for development.

### 2. Annotate queries with relevance judgments

Run the annotation helper to record live search rankings for manual labeling:

```
cd scripts/evaluation
python evaluate_search.py \
    --meilisearch http://127.0.0.1:7700 \
    --api-key <key> \
    --dataset datasets/relevance-v1.json \
    --mode hybrid \
    --semantic-ratio 0.5 \
    --threshold 0.0 \
    --annotate datasets/relevance-v1-annotate.json
```

Open `datasets/relevance-v1-annotate.json`. For each query, fill in `relevance` values
in `_candidate_judgments` using the scale below, then copy the filled entries to
`judgments` in `datasets/relevance-v1.json`.

| Grade | Meaning |
|---|---|
| 0 | Irrelevant — no meaningful connection |
| 1 | Weakly or indirectly related |
| 2 | Relevant |
| 3 | Highly relevant — exact or very strong match |

Assign relevance before evaluating candidate configurations to avoid overfitting.

### 3. Evaluate a single configuration

```
python evaluate_search.py \
    --meilisearch http://127.0.0.1:7700 \
    --api-key <key> \
    --dataset datasets/relevance-v1.json \
    --mode hybrid \
    --semantic-ratio 0.5 \
    --threshold 0.6 \
    --report report-hybrid-0.5-0.6.json
```

### 4. Compare threshold candidates

```
python compare_configurations.py \
    --meilisearch http://127.0.0.1:7700 \
    --api-key <key> \
    --dataset datasets/relevance-v1.json \
    --vary threshold \
    --fixed-ratio 0.5 \
    --report threshold-comparison.json
```

### 5. Compare semantic ratio candidates

```
python compare_configurations.py \
    --meilisearch http://127.0.0.1:7700 \
    --api-key <key> \
    --dataset datasets/relevance-v1.json \
    --vary ratio \
    --fixed-threshold 0.6 \
    --report ratio-comparison.json
```

## Metrics

| Metric | Description |
|---|---|
| Precision@K | Fraction of top-K results judged relevant (grade ≥ 1) |
| Recall | Fraction of known relevant documents retrieved |
| MRR | Mean Reciprocal Rank — position of first relevant result |
| nDCG@K | Normalized Discounted Cumulative Gain using graded relevance |

Queries without filled-in judgments are excluded from metric calculations but still
appear in the report with ranking scores.

## Embedding validation

Validate that the LlamaPure GGUF embedding server produces correct output:

```
cd scripts
python validate-embeddings.py --endpoint http://127.0.0.1:7701
```

Add `--no-reference` to skip the sentence-transformers comparison.

## Notes

- Reports may contain ranked document IDs and partial content. Do not commit reports
  containing sensitive indexed content.
- The `datasets/relevance-v1.json` file contains only placeholder judgments. Populate
  it with IDs and relevance values from your own Lantern index.
- Do not use `--api-key` with a master key in shared environments; use a search-scoped key.
