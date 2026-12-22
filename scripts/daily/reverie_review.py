"""Record a no-input wing session on a private, never-displayed desktop.

Use a new account path for every run. --baseline changes only FX_R37_REVERIE.
The film is the submitted Player layer over a neutral background, without
external windows, a pointer driver, screen capture, or a probe trajectory.
"""
import argparse
import json
import os
from pathlib import Path

if __package__:
    from . import check_startup, film
else:
    import check_startup
    import film


def layout(east, exchange):
    if exchange:
        return "exchange-open" if east else "exchange"
    return "open" if east else "closed"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path, help="Absolute folder containing FuXuan.exe")
    parser.add_argument("account", type=Path, help=f"New direct child of {check_startup.REVERIE_ROOT}")
    parser.add_argument("--seconds", type=int, default=45)
    parser.add_argument("--seed", type=int, default=7951)
    parser.add_argument("--east", action="store_true", help="Begin at the right wing with the case open")
    parser.add_argument("--exchange", action="store_true", help="Exchange the two movable props")
    parser.add_argument("--plain", action="store_true", help="Hide the projection without affecting the actor")
    parser.add_argument("--baseline", action="store_true", help="Disable R37 reverie")
    args = parser.parse_args()
    if os.name != "nt":
        parser.error("A private Win32 desktop is required")
    os.environ.update(FX_R37_PLAIN="1" if args.plain else "0", FX_R36_EAST="1" if args.east else "0",
                      FX_STUDY_LAYOUT=layout(args.east, args.exchange),
                      FX_R37_REVERIE="0" if args.baseline else "1")
    if check_startup.check(args.build, args.account, courtyard=True, study=True, quiet_wings=True,
                           seed=args.seed, seconds=args.seconds):
        raise RuntimeError("Quiet wing startup or recording failed")
    movie = args.account / "room.mp4"
    film.encode(args.account / "life.bin", movie, probe=False)
    frames, duration = film.ffmpeg.count_frames_and_secs(str(movie))
    if frames != args.seconds * 30 or abs(duration - args.seconds) > 1/30:
        raise RuntimeError("Unexpected encoded duration")
    print(json.dumps(dict(movie=str(movie), seconds=duration, seed=args.seed,
                          layout=os.environ["FX_STUDY_LAYOUT"], baseline=args.baseline)))


if __name__ == "__main__":
    main()
