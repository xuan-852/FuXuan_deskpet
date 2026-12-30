"""Encode and independently check a timed M17B review. Never removes the source."""

import argparse
import bisect
import csv
import json
import math
import os
import re
import subprocess
import sys
from pathlib import Path

sys.dont_write_bytecode = True
import imageio_ffmpeg as ffmpeg
from PIL import Image, ImageChops, ImageStat

if __package__:
    from . import film
else:
    import film


FPS = 30


def check_folder(folder):
    folder = folder.absolute()
    root = Path(r"E:\FuXuanLab\scratch")
    if root not in folder.parents or not (folder / ".test_mode").is_file():
        raise ValueError("Expected isolated scratch account with .test_mode")
    raw = folder / "life.bin"
    if not raw.is_file() or not (folder / "MANIFEST.json").is_file():
        raise ValueError("Missing raw take or manifest")
    for path in (raw, *raw.parents):
        if getattr(path.lstat(), "st_file_attributes", 0) & 0x400 or ".." in path.parts:
            raise ValueError("Unexpected redirection in source path")
    return folder


def canvas(frames):
    # Reconstruct film.encode's unscaled, fixed physical-pixel canvas.
    left = min(f.x for f in frames) - 16
    top = min(f.y for f in frames)
    w = max(f.x + f.w for f in frames) - left + 16
    h = max(f.y + f.h for f in frames) - top + 12
    return left, top, w + w % 2, h + h % 2


def decode(movie, indices, count, size):
    # Output zero decodes every picture. The other stream returns only the
    # check frames from that same decode, without a seek or any fps conversion.
    select = "+".join(f"eq(n\\,{i})" for i in indices)
    args = [ffmpeg.get_ffmpeg_exe(), "-nostdin", "-hide_banner", "-xerror",
            "-nostats", "-progress", "pipe:2", "-i", str(movie),
            "-map", "0:v:0", "-an", "-fps_mode", "passthrough", "-f", "null", "-",
            "-map", "0:v:0", "-an", "-vf", "select=" + select,
            "-fps_mode", "passthrough", "-threads", "1", "-pix_fmt", "rgb24",
            "-f", "rawvideo", "pipe:1"]
    result = subprocess.run(args, cwd=movie.parent, capture_output=True, check=False)
    report = result.stderr.decode("utf-8", errors="replace").replace("\r", "")
    if result.returncode or "progress=end" not in report:
        raise ValueError("decode failed: " + report[-1200:])
    source_info = report.split("Stream mapping:", 1)[0]
    if "Audio:" in source_info or not re.search(r"\b30(?:\.0+)? fps\b", source_info):
        raise ValueError("Expected silent 30 fps video: " + source_info[-800:])
    duration = re.search(r"Duration: (\d+):(\d+):([\d.]+)", source_info)
    if not duration:
        raise ValueError("Missing duration")
    h, m, s = map(float, duration.groups())
    seconds = h * 3600 + m * 60 + s
    n = int(re.findall(r"(?m)^frame=\s*(\d+)$", report)[-1])
    stride = size[0] * size[1] * 3
    if n != count or abs(seconds - count / FPS) > .011 or len(result.stdout) != stride * len(indices):
        raise ValueError(f"Wrong decode length or size: {n}, {seconds}, {len(result.stdout)}")
    return n, seconds, {idx: Image.frombytes("RGB", size, result.stdout[k*stride:(k+1)*stride])
                        for k, idx in enumerate(indices)}


def check_image(raw, f, decoded, left, top):
    raw.seek(f.offset)
    layer = Image.frombytes("RGBA", (f.w, f.h), raw.read(f.w*f.h*4), "raw", "BGRa")
    bounds = (max(f.left, -f.x), max(0, -f.y), min(f.right, f.sw-f.x), min(f.h, f.sh-f.y))
    if bounds[2] <= bounds[0] or bounds[3] <= bounds[1]:
        raise ValueError(f"No on-screen actor surface at Unity frame {f.unity}")
    layer = layer.crop(bounds)
    origin = (f.x + bounds[0] - left, f.y + bounds[1] - top)
    ref = Image.new("RGB", layer.size, (36, 44, 62))
    ref.paste(layer, (0, 0), layer)
    got = decoded.crop((*origin, origin[0] + ref.width, origin[1] + ref.height))
    mask = layer.getchannel("A").point(lambda a: 255 if a > 32 else 0)
    visible = mask.histogram()[255]
    if not visible:
        raise ValueError(f"Transparent actor at Unity frame {f.unity}")
    error = sum(ImageStat.Stat(ImageChops.difference(got, ref), mask).mean) / 3
    # H.264 chroma subsampling introduces small errors at costume edges.
    if not math.isfinite(error) or error > 24:
        raise ValueError(f"Large actor mismatch at Unity frame {f.unity}: {error:.2f}")
    return visible, round(error, 3)


def run(folder):
    folder = check_folder(folder)
    raw, movie = folder / "life.bin", folder / "film.mp4"
    with raw.open("rb") as stream:
        frames, stop, seen, complete = film.scan(stream)
    if not complete or len(frames) < 2:
        raise ValueError("Partial take. Retain original and investigate")
    start = frames[0].timestamp
    count = round(FPS * (stop - start))
    marks = [0.5, 3.5, 5.8, 7.5, 10.0] if count < FPS * 110 else [0.5, 7.0, 32.0, 54.0, 108.0]
    positions = [min(count-2, round(t*FPS)) for t in marks] + [count-1]
    checks = sorted(set(positions + [0, count//2, count-1]))
    pictures = {i: folder / f"sample-{i:05d}.png" for i in positions}
    timeline, summary = folder / "timeline.csv", folder / "decode.json"
    for path in (timeline, summary, movie, *pictures.values()):
        if os.path.lexists(path):
            raise FileExistsError(path)
    stamps = [f.timestamp for f in frames]
    left, top, w, h = canvas(frames)
    with timeline.open("x", encoding="utf-8", newline="") as out:
        writer = csv.writer(out)
        writer.writerow(film.Frame._fields)
        writer.writerows(frames)
    film.encode(raw, movie, probe=False)
    n, duration, decoded = decode(movie, checks, count, (w, h))
    records = []
    with raw.open("rb") as stream:
        for index in checks:
            # Use exactly the most recent real presentation available at t.
            f = frames[bisect.bisect_right(stamps, start + index / FPS) - 1]
            area, mae = check_image(stream, f, decoded[index], left, top)
            row = dict(frame=index, t=index/FPS, unity=f.unity, wall=f.timestamp,
                       sample=f.index, alpha_pixels=area, rgb_mae=mae)
            if index in pictures:
                with pictures[index].open("xb") as out:
                    decoded[index].save(out, "PNG")
                row["picture"] = pictures[index].name
            records.append(row)
    report = dict(frames=n, samples=len(frames), dropped=seen-len(frames), seconds=duration,
                  source_seconds=stop-start, start=start, stop=stop, complete=complete,
                  fps=FPS, silent=True, fully_decoded=True, source_bytes=raw.stat().st_size,
                  file_bytes=movie.stat().st_size, canvas=[left, top, w, h],
                  max_gap_ms=round(1000*max(b-a for a,b in zip(stamps, stamps[1:])), 3),
                  missing_slots=count-seen, checks=records)
    with summary.open("x", encoding="utf-8") as out:
        json.dump(report, out, ensure_ascii=False, indent=2)
        out.write("\n")
    print(f"Verified {n} decoded frames, {duration}s, {len(frames)} raw samples, "
          f"{seen-len(frames)} dropped, {count-seen} unsampled slots. Source retained.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("dataDir", type=Path)
    run(parser.parse_args().dataDir)
