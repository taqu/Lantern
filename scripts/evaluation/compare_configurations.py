#!/usr/bin/env python3
"""
Lantern search configuration comparison utility (development only).

Runs evaluate_search.py across multiple semantic ratios and thresholds,
then produces a summary table comparing the configurations.

Usage:
    python compare_configurations.py \\
        --meilisearch http://127.0.0.1:7700 \\
        --api-key <search-key> \\
        --index lantern-chunks \\
        --embedder lantern-granite \\
        --dataset datasets/relevance-v1.json \\
        --report comparison.json

Requirements (development only):
    pip install requests  # optional; uses only stdlib

The dataset must contain filled-in relevance judgments.
To generate candidate judgments, run evaluate_search.py --annotate first.
"""
import argparse
import json
import subprocess
import sys
import os
from pathlib import Path


THRESHOLD_CANDIDATES = [0.0, 0.40, 0.50, 0.60, 0.65, 0.70, 0.75, 0.80, 0.85, 0.90]
SEMANTIC_RATIO_CANDIDATES = [0.0, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 1.0]


def run_evaluation(
    meilisearch: str,
    api_key: str,
    index: str,
    embedder: str,
    dataset: str,
    mode: str,
    semantic_ratio: float,
    threshold: float,
) -> dict:
    script = Path(__file__).parent / "evaluate_search.py"
    cmd = [
        sys.executable, str(script),
        "--meilisearch", meilisearch,
        "--api-key", api_key,
        "--index", index,
        "--embedder", embedder,
        "--mode", mode,
        "--semantic-ratio", str(semantic_ratio),
        "--threshold", str(threshold),
        "--dataset", dataset,
    ]
    result = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8")
    if result.returncode != 0:
        return {"error": result.stderr.strip() or result.stdout.strip()}

    # Re-run with --report to get JSON output
    import tempfile
    with tempfile.NamedTemporaryFile(suffix=".json", delete=False, mode="w") as tmp:
        tmp_path = tmp.name

    try:
        cmd2 = cmd + ["--report", tmp_path]
        subprocess.run(cmd2, capture_output=True, text=True, check=True)
        with open(tmp_path, encoding="utf-8") as f:
            return json.load(f)
    finally:
        try:
            os.unlink(tmp_path)
        except OSError:
            pass


def print_table(rows: list[dict], keys: list[str]) -> None:
    if not rows:
        return
    headers = ["mode", "ratio", "threshold"] + keys
    col_widths = [max(len(h), max(len(str(r.get(h, ""))) for r in rows)) for h in headers]
    fmt = "  ".join(f"{{:<{w}}}" for w in col_widths)
    print(fmt.format(*headers))
    print("  ".join("-" * w for w in col_widths))
    for r in rows:
        print(fmt.format(*[str(r.get(h, "")) for h in headers]))


def main():
    parser = argparse.ArgumentParser(description="Lantern search configuration comparison")
    parser.add_argument("--meilisearch", default="http://127.0.0.1:7700")
    parser.add_argument("--api-key", default="")
    parser.add_argument("--index", default="lantern-chunks")
    parser.add_argument("--embedder", default="lantern-granite")
    parser.add_argument("--dataset", default="datasets/relevance-v1.json")
    parser.add_argument("--report", metavar="FILE", help="Write full JSON report to file")
    parser.add_argument("--mode", choices=["hybrid", "keyword", "semantic", "all"], default="hybrid")
    parser.add_argument("--vary", choices=["threshold", "ratio", "both"], default="threshold",
                        help="Which dimension to sweep (default: threshold at fixed ratio=0.5)")
    parser.add_argument("--fixed-ratio", type=float, default=0.5)
    parser.add_argument("--fixed-threshold", type=float, default=0.6)
    args = parser.parse_args()

    modes = ["hybrid", "keyword"] if args.mode == "all" else [args.mode]

    configurations = []
    if args.vary == "threshold":
        for t in THRESHOLD_CANDIDATES:
            for m in modes:
                configurations.append((m, args.fixed_ratio, t))
    elif args.vary == "ratio":
        for r in SEMANTIC_RATIO_CANDIDATES:
            for m in modes:
                configurations.append((m, r, args.fixed_threshold))
    else:  # both
        for r in SEMANTIC_RATIO_CANDIDATES:
            for t in THRESHOLD_CANDIDATES:
                for m in modes:
                    configurations.append((m, r, t))

    print(f"Running {len(configurations)} configurations...")
    all_results = []
    summary_rows = []

    for i, (mode, ratio, threshold) in enumerate(configurations):
        label = f"[{i+1}/{len(configurations)}] mode={mode} ratio={ratio} threshold={threshold}"
        print(f"  {label}...", flush=True)
        result = run_evaluation(
            args.meilisearch, args.api_key, args.index, args.embedder,
            args.dataset, mode, ratio, threshold,
        )
        all_results.append(result)
        agg = result.get("aggregate", {})
        row = {
            "mode": mode,
            "ratio": ratio,
            "threshold": threshold,
        }
        for k in ["precision_at_5", "precision_at_10", "recall", "mrr", "ndcg_at_10",
                  "total_relevant_returned", "total_irrelevant_returned",
                  "zero_result_queries", "median_latency_ms"]:
            row[k] = agg.get(k, "")
        summary_rows.append(row)
        if "error" in result:
            print(f"    ERROR: {result['error']}")
        else:
            print(f"    P@5={row.get('precision_at_5', '?')}  P@10={row.get('precision_at_10', '?')}  "
                  f"nDCG@10={row.get('ndcg_at_10', '?')}  irrelevant={row.get('total_irrelevant_returned', '?')}")

    print("\n── Summary ────────────────────────────────────────────────────────────────")
    metric_keys = ["precision_at_5", "precision_at_10", "recall", "mrr", "ndcg_at_10",
                   "total_irrelevant_returned", "zero_result_queries", "median_latency_ms"]
    print_table(summary_rows, metric_keys)

    full_report = {
        "configurations": configurations,
        "summary": summary_rows,
        "results": all_results,
    }

    if args.report:
        with open(args.report, "w", encoding="utf-8") as f:
            json.dump(full_report, f, indent=2, ensure_ascii=False)
        print(f"\nFull report written to {args.report}")


if __name__ == "__main__":
    main()
