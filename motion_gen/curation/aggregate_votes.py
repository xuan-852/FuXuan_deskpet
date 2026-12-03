"""Aggregate multi-VLM blind votes into license-separated V3 curated manifests."""
from __future__ import annotations

import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path


SEMANTIC_CLUSTERS = {
    "graceful_idle": "calm_poise",
    "gentle_sway": "calm_poise",
    "pondering": "calm_poise",
    "seated_relax": "seated",
    "expressive_gesture": "expressive",
    "curious_turn": "expressive",
    "locomotion_clean": "locomotion",
    "reject": "reject",
}


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("batch_dir", type=Path)
    parser.add_argument("--min-naturalness", type=float, default=3.2)
    parser.add_argument("--min-fit", type=float, default=3.4)
    parser.add_argument("--strict-exact", action="store_true", help="Require exact tag match instead of semantic cluster consensus")
    args = parser.parse_args()

    batch_dir: Path = args.batch_dir
    provenance = json.loads((batch_dir / "provenance.json").read_text(encoding="utf-8"))
    prov_by_id = {c["clip_id"]: c for c in provenance["clips"]}

    vote_files = sorted(batch_dir.glob("votes_*.json"))
    if not vote_files:
        raise SystemExit(f"No votes_*.json files found in {batch_dir}")

    judges: list[str] = []
    vote_hashes: dict[str, str] = {}
    per_clip: dict[str, list[dict]] = {cid: [] for cid in prov_by_id}
    for vf in vote_files:
        raw_bytes = vf.read_bytes()
        obj = json.loads(raw_bytes.decode("utf-8"))
        jname = obj.get("judge", vf.stem)
        judges.append(jname)
        vote_hashes[jname] = hashlib.sha256(raw_bytes).hexdigest()[:16]
        for v in obj.get("votes", []):
            cid = v.get("clip_id")
            if cid in per_clip:
                per_clip[cid].append({"judge": jname, **v})

    min_agree = 3 if len(judges) >= 4 else max(2, (len(judges) + 1) // 2)
    curated_publishable = []
    curated_research = []
    rows = []

    for cid, meta in prov_by_id.items():
        votes = per_clip[cid]
        if not votes:
            continue
        tags = Counter(v["action_tag"] for v in votes)
        clusters = Counter(SEMANTIC_CLUSTERS.get(v["action_tag"], v["action_tag"]) for v in votes)
        top_cluster, cluster_count = clusters.most_common(1)[0]
        # Pick the winning fine tag strictly from votes belonging to the winning cluster.
        cluster_tags = Counter(
            v["action_tag"] for v in votes
            if SEMANTIC_CLUSTERS.get(v["action_tag"], v["action_tag"]) == top_cluster
        )
        top_tag, fine_count = cluster_tags.most_common(1)[0]
        mean_nat = round(sum(float(v["naturalness"]) for v in votes) / len(votes), 2)
        mean_fit = round(sum(float(v["fuxuan_fit"]) for v in votes) / len(votes), 2)
        reject_count = tags.get("reject", 0)

        agree_count = fine_count if args.strict_exact else cluster_count
        passed = (
            top_tag != "reject"
            and top_cluster != "reject"
            and agree_count >= min_agree
            and reject_count == 0
            and mean_nat >= args.min_naturalness
            and mean_fit >= args.min_fit
        )

        record = {
            "clip_id": cid,
            "action_tag": top_tag,
            "semantic_cluster": top_cluster,
            "agreement": f"{agree_count}/{len(votes)}",
            "fine_agreement": f"{fine_count}/{len(votes)}",
            "fine_consensus": fine_count >= min_agree,
            "mean_naturalness": mean_nat,
            "mean_fuxuan_fit": mean_fit,
            "passed": passed,
            "dataset": meta["dataset"],
            "license_tag": meta["license_tag"],
            "source_name": meta["source_name"],
            "source_path": meta["source_path"],
            "start_frame": meta["start_frame"],
            "end_frame": meta["end_frame"],
            "sample_desc": votes[0].get("blind_desc", ""),
        }
        rows.append(record)
        if passed:
            curated_research.append(record)
            if meta["license_tag"] == "CC-BY-4.0-publishable":
                curated_publishable.append(record)

    (batch_dir / "v3_curated_publishable.json").write_text(
        json.dumps({"batch_id": provenance["batch_id"], "judges": judges, "vote_hashes": vote_hashes, "clips": curated_publishable}, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )
    (batch_dir / "v3_curated_research.json").write_text(
        json.dumps({"batch_id": provenance["batch_id"], "judges": judges, "vote_hashes": vote_hashes, "clips": curated_research}, ensure_ascii=False, indent=2),
        encoding="utf-8",
    )

    lines = [
        f"# Motion Curation Report — `{provenance['batch_id']}`",
        "",
        f"- **Judges ({len(judges)})**: {', '.join(judges)}",
        f"- **Consensus Threshold**: agreement `>= {min_agree}/{len(judges)}`, `naturalness >= {args.min_naturalness}`, `fuxuan_fit >= {args.min_fit}`, `reject == 0`",
        f"- **Passed (Research Pool)**: `{len(curated_research)} / {len(rows)}`",
        f"- **Passed (Publishable CC-BY-4.0 Pool)**: `{len(curated_publishable)} / {len(rows)}`",
        "",
        "| Clip | Pass | Consensus Tag | Agree | Nat | Fit | Dataset / License | Blind Desc |",
        "|---|---|---|---|---|---|---|---|",
    ]
    for r in sorted(rows, key=lambda x: (-int(x["passed"]), -x["mean_fuxuan_fit"], -x["mean_naturalness"])):
        mark = "PASS" if r["passed"] else "DROP"
        lines.append(
            f"| `{r['clip_id']}` | {mark} | `{r['action_tag']}` | {r['agreement']} | {r['mean_naturalness']} | {r['mean_fuxuan_fit']} | {r['dataset']} | {r['sample_desc'][:48]} |"
        )
    report_path = batch_dir / "curation_report.md"
    report_path.write_text("\n".join(lines) + "\n", encoding="utf-8")
    print(f"Aggregated {len(rows)} clips from {len(judges)} judges -> passed={len(curated_research)} (publishable={len(curated_publishable)})")
    print(f"Report: {report_path}")


if __name__ == "__main__":
    main()
