"""Record single-room study inputs on the private Windows desktop only.

--event seconds,recall   isolated recall through the existing terminal path
--event seconds,x,y      WM_LBUTTONUP on the verified private Player layer
Coordinates are normalized. No cursor or system input, no desktop pixel access.
"""
import argparse
import ctypes as C
import os
from ctypes import wintypes as W
from pathlib import Path
import time

import check_startup
import courtyard_review


class Events:
    def __init__(self, events):
        self.events = []
        self.start = None
        for event in events:
            t, *args = event.split(",")
            if args != ["recall"] and (len(args) != 2 or not all(0 <= float(a) < 1 for a in args)):
                raise ValueError(event)
            self.events.append((float(t), args))
        self.events.sort()

    def __call__(self, user, hwnd, account):
        if not self.events:
            return
        rect = W.RECT()
        if not user.GetClientRect(hwnd, C.byref(rect)) or rect.right*9 != rect.bottom*16 or rect.right < 320:
            return
        if self.start is None:
            raw = account / "life.bin"
            if not raw.exists() or raw.stat().st_size < 4096:
                return
            self.start = time.monotonic()
        elapsed = time.monotonic() - self.start
        if elapsed < self.events[0][0]:
            return
        _, args = self.events.pop(0)
        if args == ["recall"]:
            with (account / "inbox.txt").open("x", encoding="utf-8") as f:
                f.write("@@sim:perch:recall")
        else:
            x, y = int(rect.right*float(args[0])), int(rect.bottom*float(args[1]))
            if not user.PostMessageW(hwnd, 0x202, 0, x | (y << 16)):
                raise C.WinError(C.get_last_error())
        print(f"on layer {elapsed:.3f} {args}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("account", type=Path)
    parser.add_argument("--seconds", type=int, default=20)
    parser.add_argument("--seed", type=int, default=2831)
    parser.add_argument("--experiment", choices=("legacy", "balance", "forget"))
    parser.add_argument("--layout", choices=("closed","open","exchange","exchange-open"), default="closed")
    parser.add_argument("--event", action="append", default=[])
    args = parser.parse_args()
    os.environ["FX_STUDY_LAYOUT"] = args.layout
    poll = Events(args.event)
    if check_startup.check(args.build, args.account, courtyard=True, study=True,
                           poll=poll, seconds=args.seconds, seed=args.seed,
                           experiment=args.experiment) or poll.events:
        raise RuntimeError("Incomplete study")
    courtyard_review.encode(args.account, args.seconds)


if __name__ == "__main__":
    main()
