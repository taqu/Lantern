#!/usr/bin/env python3
"""
Embedding validation utility (development only).

Compares LlamaPure GGUF embeddings (via the Lantern embedding server HTTP endpoint)
against the official IBM Granite reference implementation (sentence-transformers).

Usage:
    python validate-embeddings.py --endpoint http://127.0.0.1:7701 [--report report.json]

Requirements (development only, not part of the Lantern runtime):
    pip install sentence-transformers numpy

The official model must be downloaded separately:
    from sentence_transformers import SentenceTransformer
    SentenceTransformer("ibm-granite/granite-embedding-97m-multilingual-r2")
"""
import argparse
import json
import math
import sys
import urllib.request

OFFICIAL_MODEL = "ibm-granite/granite-embedding-97m-multilingual-r2"
EXPECTED_DIMS = 384

EVAL_CORPUS = {
    "query": "Light",
    "relevant": [
        "Light Probe",
        "Directional Light",
        "Point Light",
        "Indirect illumination",
        "間接光の概要",
        "光源から一度以上物体に反射して届く光",
        "大きな光源 小さな光源",
        "Wavelet Relighting",
    ],
    "potentially_related": [
        "望遠 広角",
        "球面収差の補正",
        "レンズのF値",
        "口径食の大きさと動き",
        "Shader Management",
    ],
    "irrelevant": [
        "最後に 御清聴ありがとうございました",
        "動画:",
        "デモ デモ 2",
        "Libre Writer",
        "Libre Writer。れぶれらいたー",
        "test 無題１",
        "[Sheet1] R1: test 無題１",
        "Imagire Day 2009",
        "Collision detection and rigid body simulation",
    ],
}

ADDITIONAL_QUERIES = [
    "Light Probe", "Shader", "Shadow Map", "Global Illumination",
    "GPU", "Render Target", "BRDF",
    "間接照明", "光源", "影の描画", "動的オブジェクトの間接照明",
]


def embed_via_server(text: str, endpoint: str) -> list[float]:
    payload = json.dumps({"text": text}).encode()
    req = urllib.request.Request(
        f"{endpoint}/embed",
        data=payload,
        headers={"Content-Type": "application/json"},
    )
    with urllib.request.urlopen(req, timeout=10) as resp:
        result = json.loads(resp.read())
    if "embedding" not in result:
        raise ValueError(f"Server returned unexpected response: {result}")
    return result["embedding"]


def cosine_similarity(a: list[float], b: list[float]) -> float:
    dot = sum(x * y for x, y in zip(a, b))
    norm_a = math.sqrt(sum(x * x for x in a))
    norm_b = math.sqrt(sum(x * x for x in b))
    if norm_a == 0 or norm_b == 0:
        return 0.0
    return dot / (norm_a * norm_b)


def validate_vector(vec: list[float], label: str) -> list[str]:
    errors = []
    if len(vec) != EXPECTED_DIMS:
        errors.append(f"{label}: expected {EXPECTED_DIMS} dims, got {len(vec)}")
    if any(not math.isfinite(v) for v in vec):
        errors.append(f"{label}: contains non-finite values")
    norm = math.sqrt(sum(v * v for v in vec))
    if not (0.9 < norm < 1.1):
        errors.append(f"{label}: L2 norm {norm:.4f} is outside expected [0.9, 1.1] range")
    return errors


def run_server_validation(endpoint: str) -> dict:
    print(f"\n=== LlamaPure server validation ({endpoint}) ===")
    results = {}
    query_vec = embed_via_server(EVAL_CORPUS["query"], endpoint)
    errors = validate_vector(query_vec, f"query '{EVAL_CORPUS['query']}'")
    if errors:
        for e in errors:
            print(f"  ERROR: {e}")
    else:
        print(f"  query embedding OK: {EXPECTED_DIMS} dims, unit norm")

    for group in ("relevant", "potentially_related", "irrelevant"):
        sims = []
        for passage in EVAL_CORPUS[group]:
            vec = embed_via_server(passage, endpoint)
            errs = validate_vector(vec, f"passage '{passage[:40]}'")
            for e in errs:
                print(f"  ERROR: {e}")
            sim = cosine_similarity(query_vec, vec)
            sims.append({"passage": passage, "cosine_similarity": sim})
        avg = sum(s["cosine_similarity"] for s in sims) / len(sims) if sims else 0
        print(f"\n  {group} (n={len(sims)}, mean={avg:.4f}):")
        for s in sorted(sims, key=lambda x: -x["cosine_similarity"]):
            print(f"    {s['cosine_similarity']:.4f}  {s['passage'][:60]}")
        results[group] = sims

    # Determinism check
    vec2 = embed_via_server(EVAL_CORPUS["query"], endpoint)
    max_diff = max(abs(a - b) for a, b in zip(query_vec, vec2))
    print(f"\n  Determinism check (max diff): {max_diff:.2e}")
    results["determinism_max_diff"] = max_diff
    return results


def run_reference_comparison(endpoint: str) -> dict:
    try:
        from sentence_transformers import SentenceTransformer
        import numpy as np
    except ImportError:
        print("\nSkipping reference comparison: sentence-transformers not installed.")
        print("Install with: pip install sentence-transformers numpy")
        return {}

    print(f"\n=== Reference comparison ({OFFICIAL_MODEL}) ===")
    model = SentenceTransformer(OFFICIAL_MODEL)

    all_texts = (
        [EVAL_CORPUS["query"]]
        + EVAL_CORPUS["relevant"]
        + EVAL_CORPUS["potentially_related"]
        + EVAL_CORPUS["irrelevant"]
    )

    ref_vecs = {t: model.encode(t, normalize_embeddings=True).tolist() for t in all_texts}
    srv_vecs = {t: embed_via_server(t, endpoint) for t in all_texts}

    results = []
    for text in all_texts:
        ref = ref_vecs[text]
        srv = srv_vecs[text]
        cosine = cosine_similarity(ref, srv)
        max_diff = max(abs(a - b) for a, b in zip(ref, srv))
        results.append({
            "text": text,
            "cosine_ref_vs_server": cosine,
            "max_abs_diff": max_diff,
        })
        print(f"  cos={cosine:.4f}  max_diff={max_diff:.2e}  {text[:60]}")

    avg_cosine = sum(r["cosine_ref_vs_server"] for r in results) / len(results)
    print(f"\n  Average reference vs server cosine similarity: {avg_cosine:.4f}")
    print(f"  (Expected > 0.99 for a losslessly quantized model; > 0.95 for typical Q4-Q8 quantization)")
    return {"texts": results, "avg_cosine": avg_cosine}


def main():
    parser = argparse.ArgumentParser(description="Lantern embedding validation utility")
    parser.add_argument("--endpoint", default="http://127.0.0.1:7701",
                        help="Lantern embedding server endpoint")
    parser.add_argument("--report", metavar="FILE", help="Write JSON report to file")
    parser.add_argument("--no-reference", action="store_true",
                        help="Skip official reference model comparison")
    args = parser.parse_args()

    report = {}
    report["server"] = run_server_validation(args.endpoint)
    if not args.no_reference:
        report["reference_comparison"] = run_reference_comparison(args.endpoint)

    if args.report:
        with open(args.report, "w", encoding="utf-8") as f:
            json.dump(report, f, indent=2, ensure_ascii=False)
        print(f"\nReport written to {args.report}")


if __name__ == "__main__":
    main()
