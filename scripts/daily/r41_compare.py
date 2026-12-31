"""Synchronize untrimmed private R41 takes. Preserve size, start, end and 30 fps."""
import json
from pathlib import Path
import subprocess
import sys

import imageio_ffmpeg
from PIL import ImageChops, ImageStat
from ceiling_film import decode


def assemble(root, suffix="", pairing="centre"):
    if suffix and not suffix.isdecimal():
        raise ValueError("Optional numeric take suffix expected")
    modes = {"centre": (("Quiet", "Explore"), ("r41still", "r41study"), "explore"),
             "focus": (("Base", "Focus"), ("r41study", "r42focus"), "explore"),
             "near": (("Focus", "Near"), ("r42focus", "r42near"), "explore"),
             "change": (("Old", "Change"), ("r41study", "r42focus"), "change")}
    labels, profiles, fixture = modes[pairing]
    names = [name+suffix for name in labels]
    folders = [root / name for name in names]
    def load(name):
        return [json.loads((f / name).read_text(encoding="utf-8-sig")) for f in folders]

    cases, media, apps = (load(n) for n in ("case.json", "decode.json", "runtime-assembly.json"))
    if not all((f/".test_mode").is_file() and (f/"MANIFEST.json").is_file() for f in folders):
        raise ValueError("Expected isolated captures")
    if [a["profile"] for a in apps] != list(profiles):
        raise ValueError("Unexpected R41 providers")
    if [(f/"study41-control.txt").read_text().strip() for f in folders] != [fixture, fixture]:
        raise ValueError("Unexpected scene input")
    if len({a["build"] for a in apps}) != 1 or len({c["seed"] for c in cases}) != 1:
        raise ValueError("Version or seed mismatch")
    info = media[0]
    if not all(m["canvas"] == info["canvas"] and m["frames"] == info["frames"] and
               m["fully_decoded"] and m["silent"] and m["fps"] == 30 for m in media):
        raise ValueError("Take mismatch")
    n = info["frames"]
    w, h = info["canvas"][2:]
    outputs = root / (dict(change="ChangeCompare", near="NearCompare").get(pairing,"Compare")+suffix+".mp4")
    command = [imageio_ffmpeg.get_ffmpeg_exe(), "-v", "error", "-nostdin", "-n"]
    for f in folders:
        command.extend(["-threads", "2", "-i", str(f/"film.mp4")])
    command.extend(["-filter_complex", "[0:v]pad=iw+2:ih:0:0:color=0x505971[l];"
                    "[l][1:v]hstack=inputs=2[out]",
                    "-map", "[out]", "-an", "-fps_mode", "passthrough", "-c:v", "libx264",
                    "-threads", "3", "-preset", "veryfast", "-crf", "14", "-movflags",
                    "+faststart", str(outputs)])
    subprocess.run(command, check=True)
    checks = sorted(set(i for i in [0, 360, 750, 1050, 1350, 3090, 3720, 4210, n//2, n-1] if i < n))
    count, duration, frames = decode(outputs, checks, n, (2*w+2,h))
    errors = {}
    for j, f in enumerate(folders):
        _, _, ref = decode(f/"film.mp4", checks, n, (w,h))
        x = j*(w+2)
        errors[f.name] = [round(max(ImageStat.Stat(ImageChops.difference(
            ref[i], frames[i].crop((x,0,x+w,h)))).mean),3) for i in checks]
        if max(errors[f.name]) > 3:
            raise ValueError("Image mismatch in " + f.name)
    report = dict(order=names, frames=count, seconds=duration, fully_decoded=True,
                  silent=True, checks=checks, max_channel_mae=errors, build=apps[0]["build"])
    with outputs.with_suffix(".json").open("x", encoding="utf-8") as stream:
        json.dump(report, stream, indent=2)
    print(report)


if __name__ == "__main__":
    assemble(Path(sys.argv[1]).resolve(strict=True), *sys.argv[2:])
