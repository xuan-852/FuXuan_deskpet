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
    parser.add_argument("--judges", nargs="+", help="Use only these independent judges; missing votes remain missing")
    parser.add_argument("--min-judges", type=int, default=3)
    args = parser.parse_args()

    batch_dir: Path = args.batch_dir
    provenance = json.loads((batch_dir / "provenance.json").read_text(encoding="utf-8"))
    prov_by_id = {c["clip_id"]: c for c in provenance["clips"]}
    batch_path = batch_dir / "batch_manifest.json"
    image_fingerprints = {}
    if batch_path.exists():
        batch_manifest = json.loads(batch_path.read_text(encoding="utf-8-sig"))
        if batch_manifest.get("bind_votes_to_images"):
            for clip in batch_manifest["clips"]:
                digest = hashlib.sha256(Path(clip["image_path"]).read_bytes())
                if clip.get("views_path"):
                    digest.update(Path(clip["views_path"]).read_bytes())
                image_fingerprints[clip["clip_id"]] = digest.hexdigest()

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
        if args.judges and jname not in args.judges:
            continue
        if jname in judges:
            raise ValueError(f"Duplicate judge identity: {jname}")
        judges.append(jname)
        vote_hashes[jname] = hashlib.sha256(raw_bytes).hexdigest()[:16]
        seen_ids = set()
        for v in obj.get("votes", []):
            cid = v.get("clip_id")
            if cid in seen_ids:
                raise ValueError(f"Duplicate {jname} vote for {cid}")
            seen_ids.add(cid)
            if image_fingerprints and v.get("image_sha256") != image_fingerprints.get(cid):
                continue
            if cid in per_clip:
                per_clip[cid].append({"judge": jname, **v})

    min_agree = 3 if len(judges) >= 4 else max(2, (len(judges) + 1) // 2)
    required_judges = max(3, args.min_judges)
    curated_publishable = []
    curated_research = []
    rows = []

    for cid, meta in prov_by_id.items():
        votes = per_clip[cid]
        tags = Counter(v["action_tag"] for v in votes)
        clusters = Counter(SEMANTIC_CLUSTERS.get(v["action_tag"], v["action_tag"]) for v in votes)
        top_cluster, cluster_count = clusters.most_common(1)[0] if clusters else ("reject", 0)
        # Pick the winning fine tag strictly from votes belonging to the winning cluster.
        cluster_tags = Counter(
            v["action_tag"] for v in votes
            if SEMANTIC_CLUSTERS.get(v["action_tag"], v["action_tag"]) == top_cluster
        )
        top_tag, fine_count = cluster_tags.most_common(1)[0] if cluster_tags else ("reject", 0)
        mean_nat = round(sum(float(v["naturalness"]) for v in votes) / max(1, len(votes)), 2)
        mean_fit = round(sum(float(v["fuxuan_fit"]) for v in votes) / max(1, len(votes)), 2)
        reject_count = tags.get("reject", 0)
        artifacts = sorted({str(issue) for vote in votes for issue in vote.get("artifacts", [])})

        agree_count = fine_count if args.strict_exact else cluster_count
        passed = (
            top_tag != "reject"
            and top_cluster != "reject"
            and agree_count >= min_agree
            and reject_count == 0
            and mean_nat >= args.min_naturalness
            and mean_fit >= args.min_fit
            and len(votes) >= required_judges
            and not artifacts
        )
        reasons = []
        if len(votes) < required_judges: reasons.append("insufficient_judges")
        if reject_count or top_tag == "reject": reasons.append("judge_rejection")
        if agree_count < min_agree: reasons.append("insufficient_consensus")
        if mean_nat < args.min_naturalness: reasons.append("low_naturalness")
        if mean_fit < args.min_fit: reasons.append("low_character_fit")
        if artifacts: reasons.append("visual_artifacts")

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
            "sample_desc": votes[0].get("blind_desc", "") if votes else "",
            "artifacts": artifacts,
            "reject_reasons": reasons,
            "preview_status": "skeleton_screened" if passed else "needs_review_or_rejected",
        }
        for name in ("source_sha256", "source_url", "attribution", "group_id", "split", "normalized_npz", "support", "integrity"):
            if name in meta:
                record[name] = meta[name]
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
        f"- **Passed (Publishable Pool)**: `{len(curated_publishable)} / {len(rows)}`",
        f"- **Independent votes required**: `{required_judges}`; any reported artifact excludes the clip.",
        "- **Preview boundary**: skeleton screening requires a separate rendered-character review before final aesthetic approval.",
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
    (batch_dir / "curation_statistics.json").write_text(json.dumps({
        "total": len(rows), "passed": len(curated_research), "publishable": len(curated_publishable),
        "required_independent_judges": required_judges,
        "reject_reasons": dict(Counter(reason for row in rows for reason in row["reject_reasons"])),
        "artifacts": dict(Counter(issue for row in rows for issue in row["artifacts"])),
        "clips": rows,
        "limitation": "Skeleton previews cannot certify rendered character clothing, finger shape or final aesthetics.",
    }, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"Aggregated {len(rows)} clips from {len(judges)} judges -> passed={len(curated_research)} (publishable={len(curated_publishable)})")
    print(f"Report: {report_path}")


if __name__ == "__main__":
    main()
