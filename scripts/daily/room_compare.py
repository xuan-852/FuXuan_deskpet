"""Pair full Player takes at the common capture origin, with no retiming."""
import argparse
from pathlib import Path
import subprocess

import imageio_ffmpeg as ff


def pair(a, b, output, legacy=False):
    if output.exists():
        raise FileExistsError(output)
    frames, duration = ff.count_frames_and_secs(str(a))
    if (frames, duration) != ff.count_frames_and_secs(str(b)) or abs(frames - 30*duration) > .01:
        raise ValueError("Compare complete 30 fps recordings of equal duration")
    # For R32 isolate B from the lower left of its real-time four-panel window.
    crop = "crop=iw/2:ih/2:0:ih/2," if legacy else ""
    filters = (f"[0:v]{crop}scale=1280:720:flags=lanczos,setsar=1[l];"
               "[1:v]scale=1280:720:flags=lanczos,setsar=1[r];"
               "[l][r]hstack=inputs=2[v]")
    subprocess.run([ff.get_ffmpeg_exe(), "-loglevel", "error", "-n",
                    "-i", str(a), "-i", str(b), "-filter_complex", filters,
                    "-map", "[v]", "-an", "-c:v", "libx264", "-crf", "15",
                    "-preset", "fast", "-threads", "6", "-pix_fmt", "yuv420p",
                    "-movflags", "+faststart", str(output)], check=True)
    if (frames, duration) != ff.count_frames_and_secs(str(output)):
        raise RuntimeError("Timing mismatch in result")
    print(output.name, frames, duration)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("left", type=Path)
    parser.add_argument("right", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--left-quad", action="store_true")
    args = parser.parse_args()
    pair(args.left, args.right, args.output, args.left_quad)
