"""Stage and verify the pinned Bandai Namco BVH subset."""

from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path
from urllib.request import urlopen

from bvh import parse_bvh

ROOT = Path(__file__).resolve().parents[1]
MAX_BVH_BYTES = 16 * 1024 * 1024


def source_path(sample: dict) -> str:
    name = sample["file"]
    if Path(name).name != name or not name.endswith(".bvh"):
        raise ValueError(f"Invalid sample name: {name}")
    return f"dataset/Bandai-Namco-Research-Motiondataset-{sample['dataset']}/data/{name}"


def sha256(path: Path) -> str:
    return hashlib.sha256(path.read_bytes().replace(b"\r\n", b"\n")).hexdigest()


def checked_source(config: dict, sample: dict, dataset_root: Path | None = None,
                   download: bool = False, raw_dir: Path = ROOT / "raw_bvh") -> Path:
    relative = source_path(sample)
    target = raw_dir / sample["file"]
    local = dataset_root / relative if dataset_root is not None else None
    if target.is_file() and sha256(target) == sample["sha256"]:
        return target
    if local is not None and local.is_file():
        data = local.read_bytes()
    elif download:
        repo = "BandaiNamcoResearchInc/Bandai-Namco-Research-Motiondataset"
        url = f"https://raw.githubusercontent.com/{repo}/{config['revision']}/{relative}"
        with urlopen(url, timeout=45) as response:
            data = response.read(MAX_BVH_BYTES + 1)
    else:
        raise FileNotFoundError(f"Verified input unavailable: {target}. Supply --dataset-root or --download.")
    data = data.replace(b"\r\n", b"\n")
    if len(data) > MAX_BVH_BYTES or hashlib.sha256(data).hexdigest() != sample["sha256"]:
        raise ValueError(f"Unexpected source SHA-256: {relative}")
    raw_dir.mkdir(parents=True, exist_ok=True)
    temp = target.with_suffix(".bvh.part")
    temp.write_bytes(data)
    try:
        parse_bvh(temp)
        temp.replace(target)
    finally:
        temp.unlink(missing_ok=True)
    return target


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--samples", type=Path, default=ROOT / "config/samples.json")
    parser.add_argument("--dataset-root", type=Path)
    parser.add_argument("--download", action="store_true")
    args = parser.parse_args()
    config = json.loads(args.samples.read_text(encoding="utf-8"))
    for sample in config["clips"]:
        source = checked_source(config, sample, args.dataset_root, args.download)
        motion = parse_bvh(source)
        print(f"{source.name}  {motion.frame_count} frames at {motion.fps:.4f} fps  {sample['sha256']}")


if __name__ == "__main__":
    main()
