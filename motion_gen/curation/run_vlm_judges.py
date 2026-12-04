"""Run automated VLM blind judges (a6api.vip flash models) over a batch_manifest.json."""
from __future__ import annotations

import argparse
import base64
from concurrent.futures import ThreadPoolExecutor, wait, FIRST_COMPLETED
import hashlib
import io
import json
import math
from pathlib import Path
import re
import time
import urllib.request
import urllib.error

from PIL import Image

DEFAULT_CONFIG = Path(r"C:\Users\25295\.config\agent-mail\vlm-judges.json")

ALLOWED_TAGS = {
    "graceful_idle",
    "pondering",
    "seated_relax",
    "curious_turn",
    "expressive_gesture",
    "gentle_sway",
    "locomotion_clean",
    "reject",
}

JUDGE_PROMPT = """You are a strict blind 3D animation judge curating motion capture clips for Fu Xuan (符玄), a composed, dignified, slightly proud anime Xianzhou Diviner.

You are looking at a 2x3 (6-frame) time-ordered contact sheet of a 3D articulated skeleton in 3/4 view (cyan=left, amber=right, lavender=spine/head). Read the actual duration from the image timestamps.
Some clips include a second image with six camera views of the middle pose. Use those views to inspect support and limb occlusion. A skeleton preview cannot prove absence of clothing penetration or fine finger defects; do not invent that evidence.

Evaluate strictly from the visual motion and output ONLY valid JSON (no markdown fences) with these exact keys:
{
  "action_tag": "<one of: graceful_idle, pondering, seated_relax, curious_turn, expressive_gesture, gentle_sway, locomotion_clean, reject>",
  "naturalness": <float 1.0 to 5.0>,
  "fuxuan_fit": <float 1.0 to 5.0>,
  "artifacts": [<optional short issue tags like "stiff_legs", "over_exaggerated", "awkward_arms", "imbalance">],
  "blind_desc": "<1 concise Chinese sentence describing what the character appears to be doing>"
}

Scoring rules:
- Use "reject" if the motion is hyperactive, exaggerated/goofy, broken, stiff/robotic, or off-character.
- High fuxuan_fit (>= 4.0) requires poised, graceful, unhurried, anime-like elegance or calm expressiveness.
"""


def _extract_json(text: str) -> dict:
    text = text.strip()
    m = re.search(r"\{[\s\S]*\}", text)
    if not m:
        raise ValueError(f"No JSON object found in response: {text[:160]}")
    obj = json.loads(m.group(0))
    if not isinstance(obj, dict):
        raise ValueError("Judge must return a JSON object")
    tag = str(obj.get("action_tag", "reject")).strip()
    if tag not in ALLOWED_TAGS:
        tag = "reject"
    naturalness = float(obj.get("naturalness", 1.0))
    fit = float(obj.get("fuxuan_fit", 1.0))
    if not math.isfinite(naturalness) or not math.isfinite(fit):
        raise ValueError("Judge returned a nonfinite score")
    if not 1.0 <= naturalness <= 5.0 or not 1.0 <= fit <= 5.0:
        raise ValueError("Judge scores must use the requested 1-to-5 scale")
    issues = obj.get("artifacts") or []
    if not isinstance(issues, list):
        raise ValueError("Judge artifacts must be an array")
    return {
        "action_tag": tag,
        "naturalness": round(max(1.0, min(5.0, naturalness)), 2),
        "fuxuan_fit": round(max(1.0, min(5.0, fit)), 2),
        "artifacts": [str(a) for a in issues][:5],
        "blind_desc": str(obj.get("blind_desc", "")).strip()[:160],
    }


class JudgeUnavailable(RuntimeError):
    """Stop this channel for the current run after a quota/access failure."""


def _call_vlm(base_url: str, api_key: str, model: str, image_path: Path, retries: int = 2,
              views_path: Path | None = None) -> dict:
    # Re-encode as compact JPEG (768x512) to keep proxy uploads fast and reliable
    with Image.open(image_path) as im:
        im_rgb = im.convert("RGB").resize((768, 512), Image.Resampling.BILINEAR)
        buf = io.BytesIO()
        im_rgb.save(buf, format="JPEG", quality=82)
    b64 = base64.b64encode(buf.getvalue()).decode("ascii")
    content = [{"type": "text", "text": JUDGE_PROMPT},
               {"type": "image_url", "image_url": {"url": f"data:image/jpeg;base64,{b64}"}}]
    if views_path is not None:
        with Image.open(views_path) as views:
            compact = io.BytesIO()
            views.convert("RGB").resize((768, 512)).save(compact, format="JPEG", quality=82)
        content.append({"type": "image_url", "image_url": {"url":
            "data:image/jpeg;base64," + base64.b64encode(compact.getvalue()).decode("ascii")}})
    payload = {
        "model": model,
        "temperature": 0.2,
        "max_tokens": 4096 if model.startswith("hy4") else 1400,
        "messages": [
            {
                "role": "user",
                "content": content,
            }
        ],
    }
    if model.startswith("hy4"):
        payload.update(reasoning_effort="none", enable_thinking=False)
    data = json.dumps(payload).encode("utf-8")
    url = base_url.rstrip("/") + "/chat/completions"

    last_err = None
    for attempt in range(retries + 1):
        try:
            req = urllib.request.Request(
                url,
                data=data,
                headers={
                    "Content-Type": "application/json",
                    "Authorization": f"Bearer {api_key}",
                },
                method="POST",
            )
            with urllib.request.urlopen(req, timeout=75) as resp:
                body = json.loads(resp.read().decode("utf-8"))
            msg = body["choices"][0]["message"]
            content = msg.get("content")
            if not isinstance(content, str) or not content.strip():
                raise ValueError("Judge returned no final answer content")
            return _extract_json(content)
        except urllib.error.HTTPError as exc:
            if exc.code in (400, 401, 402, 403, 404, 429):
                raise JudgeUnavailable(f"HTTP {exc.code}; channel paused for this run") from None
            last_err = RuntimeError(f"HTTP {exc.code}")
            if attempt < retries:
                time.sleep(1.5 * (attempt + 1))
        except Exception as exc:
            last_err = exc
            if attempt < retries:
                time.sleep(1.5 * (attempt + 1))
    raise RuntimeError(f"VLM call failed for {model} on {image_path.name}: {last_err}")


def run_judge_for_model(batch_dir: Path, manifest: dict, base_url: str, api_key: str, model: str, workers: int) -> Path:
    safe_name = re.sub(r"[^a-zA-Z0-9]+", "_", model).strip("_").lower()
    out_path = batch_dir / f"votes_{safe_name}.json"

    existing: dict[str, dict] = {}
    if out_path.exists():
        try:
            prev = json.loads(out_path.read_text(encoding="utf-8"))
            for v in prev.get("votes", []):
                existing[v["clip_id"]] = v
        except (ValueError, KeyError):
            print(f"[{model}] unreadable cache; starting fresh", flush=True)

    clips = manifest["clips"]
    clip_ids = {clip["clip_id"] for clip in clips}
    if len(clip_ids) != len(clips):
        raise ValueError("Duplicate clip identity in blind manifest")
    existing = {cid: vote for cid, vote in existing.items() if cid in clip_ids}
    def image_hash(clip: dict) -> str:
        digest = hashlib.sha256(Path(clip["image_path"]).read_bytes())
        if clip.get("views_path"):
            digest.update(Path(clip["views_path"]).read_bytes())
        return digest.hexdigest()

    fingerprints = {c["clip_id"]: image_hash(c) for c in clips}
    # Legacy batches retain their historical cache. New versioned batches bind every vote to image bytes.
    versioned = bool(manifest.get("bind_votes_to_images"))
    pending = [c for c in clips if c["clip_id"] not in existing or
               (versioned and existing[c["clip_id"]].get("image_sha256") != fingerprints[c["clip_id"]])]
    for clip in pending:
        existing.pop(clip["clip_id"], None)
    print(f"[{model}] total={len(clips)}, cached={len(existing)}, pending={len(pending)}", flush=True)

    channel_status = "running"
    errors = []

    def save_checkpoint() -> None:
        ordered = [existing[c["clip_id"]] for c in clips if c["clip_id"] in existing]
        out_obj = {"judge": model, "batch_id": manifest["batch_id"], "votes": ordered,
                   "channel_status": channel_status, "errors": errors}
        out_path.write_text(json.dumps(out_obj, ensure_ascii=False, indent=2), encoding="utf-8")

    def work(clip: dict) -> tuple[str, dict]:
        res = _call_vlm(base_url, api_key, model, Path(clip["image_path"]), retries=1,
                        views_path=Path(clip["views_path"]) if clip.get("views_path") else None)
        return clip["clip_id"], {"clip_id": clip["clip_id"], "image_sha256": fingerprints[clip["clip_id"]], **res}

    with ThreadPoolExecutor(max_workers=max(1, workers)) as pool:
        queue = iter(pending)
        futs = {}

        def submit_next() -> None:
            clip = next(queue, None)
            if clip is not None:
                futs[pool.submit(work, clip)] = clip["clip_id"]

        for _ in range(max(1, workers)):
            submit_next()
        while futs:
            done, _ = wait(futs, return_when=FIRST_COMPLETED)
            for future in done:
                cid = futs.pop(future)
                try:
                    _, vote = future.result()
                    existing[cid] = vote
                    print(f"  [{model}] {cid}: {vote['action_tag']} nat={vote['naturalness']} fit={vote['fuxuan_fit']} ({len(existing)}/{len(clips)})", flush=True)
                except JudgeUnavailable as exc:
                    channel_status = "unavailable"
                    errors.append({"clip_id": cid, "reason": str(exc)})
                    print(f"  [{model}] channel stopped: {exc}", flush=True)
                except Exception as exc:
                    errors.append({"clip_id": cid, "reason": str(exc)[:240]})
                    print(f"  [{model}] {cid} ERROR: {exc}", flush=True)
                    if len(errors) >= 3 and not existing:
                        channel_status = "unavailable"
                save_checkpoint()
            if channel_status != "unavailable":
                for _ in done:
                    submit_next()

    if channel_status != "unavailable":
        channel_status = "complete" if len(existing) == len(clips) else "incomplete"

    save_checkpoint()
    print(f"[{model}] saved {len(existing)} votes -> {out_path}", flush=True)
    return out_path


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("batch_dir", type=Path)
    parser.add_argument("--config", type=Path, default=DEFAULT_CONFIG)
    parser.add_argument("--workers", type=int, default=4)
    parser.add_argument("--models", nargs="*", default=None)
    args = parser.parse_args()

    cfg = json.loads(args.config.read_text(encoding="utf-8-sig"))
    manifest = json.loads((args.batch_dir / "batch_manifest.json").read_text(encoding="utf-8-sig"))
    models = args.models or cfg["models"]

    for model in models:
        run_judge_for_model(args.batch_dir, manifest, cfg["baseURL"], cfg["apiKey"], model, args.workers)


if __name__ == "__main__":
    main()
