"""Record a private, timed courtyard Player session and encode its exact window.

python -B scripts/daily/courtyard_review.py BUILD_DIR ACCOUNT [--seconds N] [--seed N]
Both paths are absolute. ACCOUNT must be a new child of the courtyard scratch root.
No desktop pixels, audio, external overlays or simulated input are captured.
"""
import argparse
import json
from pathlib import Path
import sys

import imageio_ffmpeg as ffmpeg

if __package__:
    from . import check_startup, film
else:
    import check_startup
    import film


FPS = 30


def encode(account, seconds, quad=False):
    target = account / "room.mp4"
    if target.exists():
        raise FileExistsError(target)
    with (account / "life.bin").open("rb") as source:
        frames, end, seen, complete = film.scan(source)
        first = frames[0]
        start = first.timestamp
        if not complete or abs(end - start - seconds) > 0.001:
            raise ValueError("Incomplete courtyard recording")
        size = first.w, first.h
        if quad:
            expected = max(1, min(36, int(min(first.sw*.94/64, first.sh*.94/36))))
            if size != (64*expected, 36*expected):
                raise ValueError("Missing synchronized four-view target")
        if first.w * 9 != first.h * 16 or first.h % 2:
            raise ValueError(f"Expected an even 16:9 courtyard window, got {size}")
        if any((f.x, f.y, f.w, f.h, f.left, f.right) !=
               (first.x, first.y, first.w, first.h, 0, first.w) for f in frames):
            raise ValueError("Courtyard window moved, resized or clipped")

        stamps = [f.timestamp for f in frames] + [end]
        gaps = [(b - a, a - start) for a, b in zip(stamps, stamps[1:])]
        longest = sorted((gap for gap in gaps if gap[0] > 2 / FPS), reverse=True)
        print(json.dumps(dict(
            size=size, seconds=seconds, samples=len(frames), sample_opportunities=seen,
            dropped=seen - len(frames), max_gap_ms=round(max(gaps)[0] * 1000, 2),
            gaps_over_two_frames=len(longest), longest_gaps=[
                dict(at_s=round(t, 3), gap_ms=round(dt * 1000, 2)) for dt, t in longest[:8]
            ])), flush=True)

        # Native overlay bytes are top-down BGRA. The room is already opaque.
        # Hold the last actual submission until the next timestamp, including stalls.
        writer = ffmpeg.write_frames(
            str(target), size, pix_fmt_in="bgra", pix_fmt_out="yuv420p",
            fps=FPS, macro_block_size=1, codec="libx264", quality=None,
            output_params=["-preset", "veryfast", "-crf", "15", "-threads", "4",
                           "-movflags", "+faststart"])
        writer.send(None)
        try:
            index = 0
            previous = -1
            for tick in range(seconds * FPS):
                stamp = start + tick / FPS
                while index + 1 < len(frames) and frames[index + 1].timestamp <= stamp:
                    index += 1
                if index != previous:
                    source.seek(frames[index].offset)
                    payload = source.read(first.w * first.h * 4)
                    if len(payload) != first.w * first.h * 4:
                        raise ValueError("Truncated courtyard frame")
                    previous = index
                writer.send(payload)
        finally:
            writer.close()
    count, duration = ffmpeg.count_frames_and_secs(str(target))
    if count != seconds * FPS or abs(duration - seconds) > 1 / FPS:
        raise RuntimeError(f"Unexpected encoded duration: {count} frames, {duration} s")
    print(json.dumps(dict(movie=str(target), fps=FPS, frames=count, duration=duration)))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build_dir", type=Path)
    parser.add_argument("account", type=Path, help=f"New directory under {check_startup.COURTYARD_ROOT}")
    parser.add_argument("--seconds", type=int, default=15, help="10 through 60, default 15")
    parser.add_argument("--seed", type=int, default=6149)
    parser.add_argument("--quad", action="store_true", help=f"R32 synchronized review under {check_startup.LOOKS_ROOT}")
    args = parser.parse_args()
    if sys.platform != "win32":
        parser.error("The private Player desktop requires Windows")
    if check_startup.check(args.build_dir, args.account, courtyard=True,
                           seconds=args.seconds, seed=args.seed, quad=args.quad):
        raise RuntimeError("Private Player startup or recording did not pass")
    encode(args.account, args.seconds, quad=args.quad)


if __name__ == "__main__":
    main()
