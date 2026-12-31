"""Juxtapose two complete R38 takes in original pixels, keeping both sources."""
import json
from pathlib import Path
import subprocess
import sys

import imageio_ffmpeg
from PIL import ImageChops, ImageStat
from ceiling_film import decode
from r38_metrics import read


def pair(left, right, output):
    if left.parent != right.parent or output.parent != left.parent or output.exists():
        raise ValueError("Output must be new and next to the two take directories")
    if not (output.parent / "MANIFEST.json").is_file() or output.suffix != ".mp4":
        raise ValueError("Missing experiment manifest or wrong output format")
    if not all((p / ".test_mode").is_file() for p in (left,right)):
        raise ValueError("Isolated takes required")
    takes = [read(d)[1] for d in (left, right)]
    ids = [t["profile"] for t in takes]
    graphs = [json.loads((d / "runtime-assembly.json").read_text("utf-8-sig")) for d in (left, right)]
    if (ids not in (["r38a","r38fork"], ["r38rest","r38b"]) or
            takes[0]["seed"] != takes[1]["seed"] or graphs[0]["build"] != graphs[1]["build"]):
        raise ValueError("Mismatched profiles, builds or seeds")
    a,b = (t["video"] for t in takes)
    if a["canvas"] != b["canvas"] or a["frames"] != b["frames"]:
        raise ValueError("Unmatched desktop or timeline")
    w,h = a["canvas"][2:]
    n = a["frames"]
    cmd = [imageio_ffmpeg.get_ffmpeg_exe(), "-v", "error", "-nostdin", "-n",
           "-threads", "2", "-i", str(left / "film.mp4"),
           "-threads", "2", "-i", str(right / "film.mp4"),
           "-filter_complex", "[0:v]pad=iw+2:ih:0:0:color=0x505971[a];[a][1:v]hstack=inputs=2[v]",
           "-map", "[v]", "-fps_mode", "passthrough", "-an", "-c:v", "libx264",
           "-threads", "2", "-preset", "veryfast", "-crf", "14", "-movflags", "+faststart", str(output)]
    subprocess.run(cmd, check=True)
    checks = [0, 30 * 7, 30 * 20, n//2, n-1]
    count, duration, merged = decode(output, checks, n, (2*w+2,h))
    results = {}
    for directory, x in ((left,0), (right,w+2)):
        _, _, ref = decode(directory / "film.mp4", checks, n, (w,h))
        error = []
        for i in checks:
            diff = ImageChops.difference(ref[i], merged[i].crop((x,0,x+w,h)))
            error.append(round(max(ImageStat.Stat(diff).mean), 3))
        if max(error) > 3:
            raise ValueError(f"Unmatched side {directory.name}")
        results[directory.name] = error
    record = dict(left=left.name, right=right.name, frames=count, seconds=duration, silent=True,
                  checks=checks, max_channel_mae=results, fully_decoded=True, build=graphs[0]["build"])
    with output.with_suffix(".json").open("x", encoding="utf-8") as f:
        json.dump(record, f, indent=2)
    print(record)


if __name__ == "__main__":
    pair(*(Path(p).resolve() for p in sys.argv[1:]))
