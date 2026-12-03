#!/usr/bin/env python3
"""
Lantern search quality evaluation utility (development only).

Evaluates hybrid and keyword search against a labeled relevance dataset,
computing precision@K, recall, MRR, nDCG, and latency metrics.

Calls Meilisearch directly (the same API Lantern uses internally).

Usage:
    python evaluate_search.py \\
        --meilisearch http://127.0.0.1:7700 \\
        --api-key <search-key> \\
        --index lantern-chunks \\
        --embedder lantern-granite \\
        --mode hybrid \\
        --semantic-ratio 0.5 \\
        --threshold 0.6 \\
        --dataset datasets/relevance-v1.json \\
        --report report.json

Requirements (development only):
    pip install requests

The dataset must be populated with documentId judgments from your Lantern index.
Run with --annotate to record rankings from a live run for manual labeling.
"""
import argparse
import json
import math
import sys
import time
import urllib.request
import urllib.error
from typing import Optional

DEFAULT_LIMIT = 20
AT_K = [5, 10]


# ── Meilisearch client ────────────────────────────────────────────────────────

def search(
    endpoint: str,
    api_key: str,
    index: str,
    query: str,
    mode: str,
    embedder: str,
    semantic_ratio: float,
    threshold: float,
    limit: int = DEFAULT_LIMIT,
    show_ranking_score: bool = True,
) -> dict:
    body = {
        "q": query,
        "limit": limit,
        "distinct": "documentId",
        "filter": "documentId EXISTS AND documentId IS NOT NULL AND documentId IS NOT EMPTY",
        "showRankingScore": show_ranking_score,
    }
    if mode == "hybrid":
        body["hybrid"] = {"embedder": embedder, "semanticRatio": semantic_ratio}
        if threshold > 0.0:
            body["rankingScoreThreshold"] = threshold
    elif mode == "semantic":
        body["hybrid"] = {"embedder": embedder, "semanticRatio": 1.0}
        if threshold > 0.0:
            body["rankingScoreThreshold"] = threshold

    url = f"{endpoint}/indexes/{index}/search"
    data = json.dumps(body).encode()
    req = urllib.request.Request(
        url,
        data=data,
        headers={
            "Content-Type": "application/json",
            "Authorization": f"Bearer {api_key}",
        },
        method="POST",
    )
    t0 = time.perf_counter()
    with urllib.request.urlopen(req, timeout=30) as resp:
        result = json.loads(resp.read())
    elapsed_ms = (time.perf_counter() - t0) * 1000
    result["_elapsed_ms"] = elapsed_ms
    return result


# ── Metrics ───────────────────────────────────────────────────────────────────

def dcg(gains: list[float]) -> float:
    return sum(g / math.log2(i + 2) for i, g in enumerate(gains))


def ndcg_at_k(ranked_ids: list[str], judgments: dict[str, int], k: int) -> float:
    gains = [judgments.get(doc_id, 0) for doc_id in ranked_ids[:k]]
    ideal = sorted(judgments.values(), reverse=True)[:k]
    ideal_dcg = dcg([float(g) for g in ideal])
    if ideal_dcg == 0:
        return 0.0
    return dcg([float(g) for g in gains]) / ideal_dcg


def precision_at_k(ranked_ids: list[str], judgments: dict[str, int], k: int, cutoff: int = 1) -> float:
    top = ranked_ids[:k]
    if not top:
        return 0.0
    return sum(1 for doc_id in top if judgments.get(doc_id, 0) >= cutoff) / len(top)


def recall(ranked_ids: list[str], judgments: dict[str, int], cutoff: int = 1) -> float:
    relevant = {doc_id for doc_id, rel in judgments.items() if rel >= cutoff}
    if not relevant:
        return 0.0
    return len(relevant & set(ranked_ids)) / len(relevant)


def mrr(ranked_ids: list[str], judgments: dict[str, int], cutoff: int = 1) -> float:
    for i, doc_id in enumerate(ranked_ids):
        if judgments.get(doc_id, 0) >= cutoff:
            return 1.0 / (i + 1)
    return 0.0


# ── Evaluation ────────────────────────────────────────────────────────────────

def evaluate_query(
    endpoint: str,
    api_key: str,
    index: str,
    q: dict,
    mode: str,
    embedder: str,
    semantic_ratio: float,
    threshold: float,
) -> dict:
    query = q["query"]
    judgments = {j["documentId"]: j["relevance"] for j in q.get("judgments", [])}

    try:
        result = search(endpoint, api_key, index, query, mode, embedder, semantic_ratio, threshold)
    except urllib.error.URLError as e:
        return {"query_id": q["id"], "query": query, "error": str(e)}

    hits = result.get("hits", [])
    ranked_ids = [h.get("documentId", "") for h in hits if h.get("documentId")]
    scores = [h.get("_rankingScore") for h in hits]
    elapsed_ms = result.get("_elapsed_ms", 0)

    has_judgments = bool(judgments)

    out = {
        "query_id": q["id"],
        "query": query,
        "language": q.get("language"),
        "category": q.get("category"),
        "mode": mode,
        "semantic_ratio": semantic_ratio,
        "threshold": threshold,
        "hit_count": len(ranked_ids),
        "elapsed_ms": round(elapsed_ms, 1),
        "hits": [
            {
                "rank": i + 1,
                "documentId": doc_id,
                "score": scores[i],
                "relevance": judgments.get(doc_id),
                "content": hits[i].get("content", "")[:120],
                "title": hits[i].get("title", ""),
            }
            for i, doc_id in enumerate(ranked_ids)
        ],
    }

    if has_judgments:
        out["metrics"] = {}
        for k in AT_K:
            out["metrics"][f"precision_at_{k}"] = round(precision_at_k(ranked_ids, judgments, k), 4)
        out["metrics"]["recall"] = round(recall(ranked_ids, judgments), 4)
        out["metrics"]["mrr"] = round(mrr(ranked_ids, judgments), 4)
        for k in AT_K:
            out["metrics"][f"ndcg_at_{k}"] = round(ndcg_at_k(ranked_ids, judgments, k), 4)
        out["metrics"]["relevant_returned"] = sum(1 for d in ranked_ids if judgments.get(d, 0) >= 1)
        out["metrics"]["irrelevant_returned"] = sum(1 for d in ranked_ids if judgments.get(d, 0) == 0)
        known_relevant = {d for d, r in judgments.items() if r >= 1}
        out["metrics"]["excluded_relevant"] = len(known_relevant - set(ranked_ids))

    return out


def aggregate_metrics(results: list[dict]) -> dict:
    scored = [r for r in results if "metrics" in r and "error" not in r]
    if not scored:
        return {}

    keys = [k for k in scored[0]["metrics"] if k not in ("relevant_returned", "irrelevant_returned", "excluded_relevant")]
    agg = {k: round(sum(r["metrics"][k] for r in scored) / len(scored), 4) for k in keys}
    agg["total_relevant_returned"] = sum(r["metrics"]["relevant_returned"] for r in scored)
    agg["total_irrelevant_returned"] = sum(r["metrics"]["irrelevant_returned"] for r in scored)
    agg["total_excluded_relevant"] = sum(r["metrics"]["excluded_relevant"] for r in scored)
    agg["zero_result_queries"] = sum(1 for r in results if r.get("hit_count", 0) == 0 and "error" not in r)
    agg["error_queries"] = sum(1 for r in results if "error" in r)
    latencies = [r["elapsed_ms"] for r in results if "error" not in r]
    if latencies:
        latencies.sort()
        agg["median_latency_ms"] = round(latencies[len(latencies) // 2], 1)
        p95_idx = max(0, int(len(latencies) * 0.95) - 1)
        agg["p95_latency_ms"] = round(latencies[p95_idx], 1)
    return agg


# ── Annotate mode (record live rankings for manual labeling) ─────────────────

def run_annotate(
    endpoint: str,
    api_key: str,
    index: str,
    dataset: dict,
    mode: str,
    embedder: str,
    semantic_ratio: float,
    threshold: float,
    output_path: str,
) -> None:
    print(f"\nAnnotation run — mode={mode} ratio={semantic_ratio} threshold={threshold}")
    annotated = dict(dataset)
    annotated["queries"] = []

    for q in dataset["queries"]:
        try:
            result = search(endpoint, api_key, index, q["query"], mode, embedder, semantic_ratio, threshold, limit=20)
        except urllib.error.URLError as e:
            print(f"  ERROR [{q['id']}]: {e}")
            annotated["queries"].append(q)
            continue

        hits = result.get("hits", [])
        print(f"\n  [{q['id']}] {q['query']!r}  ({len(hits)} hits, {result.get('_elapsed_ms', 0):.0f} ms)")
        new_judgments = []
        for i, h in enumerate(hits[:20]):
            doc_id = h.get("documentId", "")
            score = h.get("_rankingScore", "?")
            title = h.get("title", "")[:60]
            content = h.get("content", "")[:80]
            # Preserve existing judgment if present
            existing = next((j for j in q.get("judgments", []) if j["documentId"] == doc_id), None)
            if existing:
                rel = existing["relevance"]
                print(f"    [{i+1:2d}] score={score:.4f}  rel={rel}  {title!r}")
            else:
                print(f"    [{i+1:2d}] score={score:.4f}  rel=?  {title!r}")
                print(f"          {content!r}")
            new_judgments.append({
                "documentId": doc_id,
                "relevance": existing["relevance"] if existing else None,
                "_title": title,
                "_score": float(score) if isinstance(score, (int, float)) else None,
            })

        q_copy = dict(q)
        q_copy["_candidate_judgments"] = new_judgments
        q_copy["judgments"] = q.get("judgments", [])
        annotated["queries"].append(q_copy)

    with open(output_path, "w", encoding="utf-8") as f:
        json.dump(annotated, f, indent=2, ensure_ascii=False)
    print(f"\nAnnotation template written to {output_path}")
    print("Fill in relevance values (0=irrelevant, 1=weak, 2=relevant, 3=highly relevant)")
    print("then copy _candidate_judgments entries (with relevance filled in) to 'judgments'.")


# ── Main ──────────────────────────────────────────────────────────────────────

def main():
    parser = argparse.ArgumentParser(description="Lantern search quality evaluation")
    parser.add_argument("--meilisearch", default="http://127.0.0.1:7700")
    parser.add_argument("--api-key", default="", help="Meilisearch search API key")
    parser.add_argument("--index", default="lantern-chunks")
    parser.add_argument("--embedder", default="lantern-granite")
    parser.add_argument("--mode", choices=["hybrid", "keyword", "semantic"], default="hybrid")
    parser.add_argument("--semantic-ratio", type=float, default=0.5)
    parser.add_argument("--threshold", type=float, default=0.6)
    parser.add_argument("--dataset", default="datasets/relevance-v1.json")
    parser.add_argument("--report", metavar="FILE", help="Write JSON report to file")
    parser.add_argument("--annotate", metavar="FILE",
                        help="Run annotation mode: write candidate judgments to FILE for manual labeling")
    args = parser.parse_args()

    with open(args.dataset, encoding="utf-8") as f:
        dataset = json.load(f)

    if args.annotate:
        run_annotate(
            args.meilisearch, args.api_key, args.index, dataset,
            args.mode, args.embedder, args.semantic_ratio, args.threshold,
            args.annotate,
        )
        return

    print(f"Evaluating mode={args.mode} ratio={args.semantic_ratio} threshold={args.threshold}")
    print(f"Dataset: {args.dataset} ({len(dataset['queries'])} queries)")

    query_results = []
    for q in dataset["queries"]:
        r = evaluate_query(
            args.meilisearch, args.api_key, args.index, q,
            args.mode, args.embedder, args.semantic_ratio, args.threshold,
        )
        status = f"  [{r['query_id']}] {r.get('hit_count', 'ERR')} hits  {r.get('elapsed_ms', 0):.0f} ms"
        if "metrics" in r:
            m = r["metrics"]
            status += f"  P@5={m.get('precision_at_5', '?'):.3f}  nDCG@10={m.get('ndcg_at_10', '?'):.3f}"
        elif "error" in r:
            status += f"  ERROR: {r['error']}"
        print(status)
        query_results.append(r)

    agg = aggregate_metrics(query_results)

    report = {
        "configuration": {
            "mode": args.mode,
            "semantic_ratio": args.semantic_ratio,
            "threshold": args.threshold,
            "embedder": args.embedder,
            "index": args.index,
        },
        "dataset_version": dataset.get("version"),
        "query_results": query_results,
        "aggregate": agg,
    }

    if agg:
        print("\n── Aggregate metrics ──────────────────────────────────────")
        for k, v in agg.items():
            print(f"  {k}: {v}")

    if args.report:
        with open(args.report, "w", encoding="utf-8") as f:
            json.dump(report, f, indent=2, ensure_ascii=False)
        print(f"\nReport written to {args.report}")


if __name__ == "__main__":
    main()
