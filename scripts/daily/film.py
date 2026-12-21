"""Convert an isolated Player's M17B character submissions to a real-time, uncut film.
Use a fixed rectangle in screen coordinates, never track the character or read the desktop.
"""
import argparse
import math
from pathlib import Path
import struct
from typing import NamedTuple

import imageio_ffmpeg as ffmpeg
from PIL import Image


HEADER = struct.Struct("<d10i")
END = struct.Struct("<dii?")



class Frame(NamedTuple):
    timestamp: float
    index: int
    unity: int
    x: int
    y: int
    w: int
    h: int
    left: int
    right: int
    sw: int
    sh: int
    offset: int


def scan(stream):
    if stream.read(4) != b"M17B":
        raise ValueError("Expected M17 native character recording")
    frames = []
    while True:
        data = stream.read(8)
        if len(data) != 8:
            raise ValueError("Missing recording footer")
        if math.isnan(struct.unpack("<d", data)[0]):
            break
        f = Frame(*HEADER.unpack(data + stream.read(HEADER.size - 8)), stream.tell())
        if (not math.isfinite(f.timestamp) or f.index < 0 or
                not (0 <= f.left <= f.right <= f.w <= 8192 and f.w and 0 < f.h <= 8192) or
                min(f.sw, f.sh) < 1 or max(f.sw, f.sh) > 32768):
            raise ValueError("Invalid frame")
        if frames and (f.timestamp <= frames[-1].timestamp or f.index <= frames[-1].index
                       or f.unity <= frames[-1].unity):
            raise ValueError("Non-monotonic presentation")
        frames.append(f)
        stream.seek(f.w * f.h * 4, 1)
    stop, total, requested, complete = END.unpack(stream.read(END.size))
    if (not frames or frames[0].index != 0 or total <= frames[-1].index or
            not math.isfinite(stop) or not 5 <= requested <= 1800 or
            stop <= frames[-1].timestamp or stream.read(1)):
        raise ValueError("Invalid recording footer")
    seconds = stop - frames[0].timestamp
    if seconds > requested + .01 or (complete and abs(seconds - requested) > .001):
        raise ValueError("Recording clock mismatch")
    return frames, stop, total, complete

def encode(source, target):
    if target.exists():
        raise FileExistsError(target)
    with source.open("rb") as stream:
        frames, stop, count, complete = scan(stream)
        if not complete:
            raise ValueError("Incomplete recording")
        left = min(f.x for f in frames) - 16
        top = min(f.y for f in frames)
        width = max(f.x + f.w for f in frames) - left + 16
        height = max(f.y + f.h for f in frames) - top + 12
        size = (width + width % 2, height + height % 2)
        if max(size) > 8192:
            raise ValueError("Unstable stage")
        gap = max(b.timestamp - a.timestamp for a, b in zip(frames, frames[1:]))
        print("native", size, "seconds", round(stop-frames[0].timestamp, 2),
              "samples", len(frames), "recorded", count, "max gap", round(gap, 3), flush=True)
        fps = 30
        writer = ffmpeg.write_frames(str(target), size, fps=fps, macro_block_size=1,
                                     codec="libx264", quality=None, output_params=[
                                         "-preset", "veryfast", "-crf", "15", "-threads", "4",
                                         "-movflags", "+faststart"])
        writer.send(None)
        try:
            previous = -1
            index = 0
            for frame in range(round(fps * (stop - frames[0].timestamp))):
                stamp = frames[0].timestamp + frame / fps
                while index + 1 < len(frames) and frames[index + 1].timestamp <= stamp:
                    index += 1
                if index != previous:
                    f = frames[index]
                    stream.seek(f.offset)
                    layer = Image.frombytes("RGBA", (f.w, f.h), stream.read(f.w * f.h * 4),
                                            "raw", "BGRa")
                    image = Image.new("RGB", size, (36, 44, 62))
                    x0, x1 = max(f.left, -f.x), min(f.right, f.sw - f.x)
                    y0, y1 = max(0, -f.y), min(f.h, f.sh - f.y)
                    if x1 > x0 and y1 > y0:
                        layer = layer.crop((x0, y0, x1, y1))
                        image.paste(layer, (f.x + x0 - left, f.y + y0 - top), layer)
                    payload, previous = image.tobytes(), index
                writer.send(payload)
        finally:
            writer.close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("target", type=Path)
    args = parser.parse_args()
    encode(args.source, args.target)
