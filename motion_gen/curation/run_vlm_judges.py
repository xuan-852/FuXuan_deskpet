"""Run automated VLM blind judges (a6api.vip flash models) over a batch_manifest.json."""
from __future__ import annotations

import argparse
import base64
from concurrent.futures import ThreadPoolExecutor, as_completed
import io
import json
from pathlib import Path
import re
import time
import urllib.request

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

You are looking at a 2x3 (6-frame) time-ordered contact sheet (t=0.00s to ~2.50s) of a 3D articulated skeleton in 3/4 view (cyan=left, amber=right, lavender=spine/head).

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
    tag = str(obj.get("action_tag", "reject")).strip()
    if tag not in ALLOWED_TAGS:
        tag = "reject"
    return {
        "action_tag": tag,
        "naturalness": round(max(1.0, min(5.0, float(obj.get("naturalness", 1.0)))), 2),
        "fuxuan_fit": round(max(1.0, min(5.0, float(obj.get("fuxuan_fit", 1.0)))), 2),
        "artifacts": [str(a) for a in (obj.get("artifacts") or [])][:5],
        "blind_desc": str(obj.get("blind_desc", "")).strip()[:160],
    }


def _call_vlm(base_url: str, api_key: str, model: str, image_path: Path, retries: int = 2) -> dict:
    # Re-encode as compact JPEG (768x512) to keep proxy uploads fast and reliable
    with Image.open(image_path) as im:
        im_rgb = im.convert("RGB").resize((768, 512), Image.Resampling.BILINEAR)
        buf = io.BytesIO()
        im_rgb.save(buf, format="JPEG", quality=82)
    b64 = base64.b64encode(buf.getvalue()).decode("ascii")
    payload = {
        "model": model,
        "temperature": 0.2,
        "max_tokens": 1400,
        "messages": [
            {
                "role": "user",
                "content": [
                    {"type": "text", "text": JUDGE_PROMPT},
                    {"type": "image_url", "image_url": {"url": f"data:image/jpeg;base64,{b64}"}},
                ],
            }
        ],
    }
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
            content = msg.get("content") or msg.get("reasoning_content") or ""
            return _extract_json(content)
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
        except Exception:
            pass

    clips = manifest["clips"]
    pending = [c for c in clips if c["clip_id"] not in existing]
    print(f"[{model}] total={len(clips)}, cached={len(existing)}, pending={len(pending)}", flush=True)

    def save_checkpoint() -> None:
        ordered = [existing[c["clip_id"]] for c in clips if c["clip_id"] in existing]
        out_obj = {"judge": model, "batch_id": manifest["batch_id"], "votes": ordered}
        out_path.write_text(json.dumps(out_obj, ensure_ascii=False, indent=2), encoding="utf-8")

    def work(clip: dict) -> tuple[str, dict]:
        res = _call_vlm(base_url, api_key, model, Path(clip["image_path"]), retries=1)
        return clip["clip_id"], {"clip_id": clip["clip_id"], **res}

    with ThreadPoolExecutor(max_workers=workers) as pool:
        futs = {pool.submit(work, c): c["clip_id"] for c in pending}
        for fut in as_completed(futs):
            cid = futs[fut]
            try:
                _, vote = fut.result()
                existing[cid] = vote
                save_checkpoint()
                print(f"  [{model}] {cid}: {vote['action_tag']} nat={vote['naturalness']} fit={vote['fuxuan_fit']} ({len(existing)}/{len(clips)})", flush=True)
            except Exception as exc:
                print(f"  [{model}] {cid} ERROR: {exc}", flush=True)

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

    cfg = json.loads(args.config.read_text(encoding="utf-8"))
    manifest = json.loads((args.batch_dir / "batch_manifest.json").read_text(encoding="utf-8"))
    models = args.models or cfg["models"]

    for model in models:
        run_judge_for_model(args.batch_dir, manifest, cfg["baseURL"], cfg["apiKey"], model, args.workers)


if __name__ == "__main__":
    main()
