"""Offline CPU measurements for the three sofa shots. Needs OpenCV, NumPy and imageio-ffmpeg."""
import argparse
import hashlib
import json
import re
import subprocess
import time
from pathlib import Path

import cv2 as cv
import imageio_ffmpeg
import numpy as np

# First-frame seeds in the visible 960 x 540 picture. No per-frame labels.
# Left wrist patch, visible hand skin, silver hand skin, adjacent screen rim,
# two iris centres, ornament beside the right eye.
SEEDS = [
    ((138, 480), (207, 485), (551, 430), ((286, 430), (434, 411)),
     ((760, 373), (805, 377)), (848, 351)),
    ((130, 516), (193, 529), (562, 485), ((295, 465), (465, 446)),
     ((791, 455), (826, 456)), (851, 446)),
    ((185, 504), (262, 531), (520, 465), None,
     ((760, 416), (804, 421)), (845, 407)),
]
FF = imageio_ffmpeg.get_ffmpeg_exe()
cv.setNumThreads(1)
cv.ocl.setUseOpenCL(False)


def read_frames(source, times):
    cmd = [FF, "-nostdin", "-hide_banner", "-loglevel", "info", "-threads", "4",
           "-ss", str(times[0]-.005), "-copyts", "-i", source, "-an",
           "-vf", "crop=1920:1080:240:0,scale=960:540,showinfo", "-frames:v", str(len(times)),
           "-fps_mode", "passthrough", "-enc_time_base:v", "demux", "-pix_fmt", "bgr24",
           "-f", "rawvideo", "-"]
    r = subprocess.run(cmd, capture_output=True, check=True, timeout=60)
    pts = re.findall(rb"pts_time:\s*(\d+(?:\.\d+)?)", r.stderr)
    if [float(t) for t in pts[:len(times)]] != times:
        raise ValueError("Video timestamps differ from snapshot")
    return np.frombuffer(r.stdout, np.uint8).reshape(len(times), 540, 960, 3)


def crop(im, point, w, h):
    x, y = map(round, point)
    return im[y-h:y+h+1, x-w:x+w+1]


def match(gray, template, point, rx, ry):
    """Return the best patch centre and normalized correlation."""
    x, y = map(round, point)
    h, w = np.array(template.shape) // 2
    x0, y0 = max(0, x-rx-w), max(0, y-ry-h)
    window = gray[y0:y+ry+h+1, x0:x+rx+w+1]
    scores = cv.matchTemplate(window, template, cv.TM_CCOEFF_NORMED)
    _, corr, _, loc = cv.minMaxLoc(scores)
    return np.array([x0+loc[0]+w, y0+loc[1]+h]), float(corr)


def skin(im, seed):
    y, cr, cb = cv.split(cv.cvtColor(im, cv.COLOR_BGR2YCrCb))
    mask = (y > seed[0]-45) & (y < seed[0]+49) & (cr >= max(135, seed[1]-5)) & (
        cr <= seed[1]+12) & (cb >= seed[2]-10) & (cb <= seed[2]+9)
    return cv.morphologyEx(mask.astype('uint8'), cv.MORPH_CLOSE, np.ones((5,5), np.uint8))


def tone(im, pos):
    samples = crop(cv.cvtColor(im, cv.COLOR_BGR2YCrCb), pos, 4, 4)
    return np.median(samples, axis=(0, 1)).astype(float)


def distance(a, b):
    return float(np.linalg.norm(np.subtract(a, b)))


def xy(p):
    return [round(float(v)) for v in p]


def quality(score):
    return round(float(np.clip(score, 0, 1)), 2)


def orange(frames, wrist, hand):
    """Require agreement between the cuff and the skin patch. Never infer from the face."""
    seeds = [wrist, hand]
    templates = [crop(frames[0], pt, 22, min(12, 539-pt[1])) for pt in seeds]
    track = []
    for frame in frames:
        (a, u), (b, v) = [match(frame, tpl, pt, 142, 109) for tpl, pt in zip(templates, seeds)]
        q = min(u, v)
        dw, dh = distance(a, wrist), distance(b, hand)
        valid = q >= .68 and distance(a-wrist, b-hand) <= 33
        state = "unknown"
        if valid and max(dw, dh) <= 13:
            state = "still"
        elif valid and dh > 40 and dw > 20 and np.dot(a-wrist, b-hand) > 0:
            state = "reach"
        track.append(dict(p=xy(b) if valid else None, q=quality(q), state=state))
    return track


def rim_distance(mask, rim):
    a, b = np.array(rim, float)
    vec = b-a
    points = cv.findNonZero(mask).reshape(-1, 2)
    fraction = np.clip((points-a) @ vec / (vec @ vec), 0, 1)
    dist = np.linalg.norm(points-a-fraction[:, None]*vec, axis=1)
    return float(dist.min()), xy(points[dist.argmin()])


def silver(frames, seed, rim):
    """Follow components with the initial hand colour and a limited displacement per frame."""
    color = tone(frames[0], seed)
    last = np.array(seed)
    track = []
    for i, frame in enumerate(frames):
        mask = skin(frame, color)
        count, labels, stats, centers = cv.connectedComponentsWithStats(mask)
        candidates = []
        for n in range(1, count):
            x, y, w, h, area = stats[n]
            if not (420 < area < 6600 and w < 165 and h < 130):
                continue
            dist = distance(centers[n], last)
            if i == 0:
                if labels[seed[1], seed[0]] != n:
                    continue
                size, width, origin = int(area), int(w), centers[n]
            if dist > width*1.65:
                continue
            score = .65*min(area/size, size/area)**.5 + .35*max(0, 1-dist/(1.65*width))
            candidates.append((score, n))
        if not candidates:
            if not i:
                raise ValueError("Hand seed cannot be separated on frame 1")
            track.append(dict(p=None, state="unknown", q=0))
            continue
        candidates.sort(reverse=True)
        score, n = candidates[0]
        if score < .54 or (len(candidates) > 1 and score-candidates[1][0] < .10):
            track.append(dict(p=None, state="unknown", q=quality(score)))
            continue
        last = centers[n]
        moved = distance(last, origin)
        rec = dict(p=xy(last), q=quality(score), shift=round(moved, 1),
                   state="away" if moved >= width*.22 else "origin")
        if rim:
            dist, near = rim_distance((labels == n).astype(np.uint8), rim)
            rec.update(gap=round(dist, 1), edge=near)
            if dist <= width*.16 and origin[0]-last[0] > width*1.1:
                rec["state"] = "near"
        track.append(rec)
    return track, width


def iris(im, point, radius):
    eye = crop(im, point, radius, radius).astype('int16')
    b, g, r = eye.transpose(2, 0, 1)
    return int(((r < 143) & (b-g >= 4) & (r-b < 8)).sum())


def lid(gray, point, span):
    """Seek an elongated dark lid; an occluding computer fills too much of the patch."""
    w = round(span*.38)
    patch = crop(gray, point, w, w)
    mask = (patch < 92).astype('uint8')
    _, _, stats, _ = cv.connectedComponentsWithStats(mask)
    for x, y, width, height, area in stats[1:]:
        if width > span*.40 and height < span*.31 and area > span*span*.024 and width > height*1.7:
            return np.array(point) + [x+width//2-w, y+height//2-w]
    return None


def eyes(frames, gray, pair, pin):
    """Track the head ornament, then verify both eyes independently near their last locations."""
    d = distance(*pair)
    radius = round(.34*d)
    ref = crop(gray[0], pin, round(.44*d), round(.44*d))
    tpl = [crop(gray[0], pt, round(.31*d), round(.36*d)) for pt in pair]
    counts = [iris(frames[0], pt, radius) for pt in pair]
    last = np.array(pair)
    anchor = np.array(pin)
    result = []
    for im, mono in zip(frames, gray):
        pos, corr = match(mono, ref, anchor, round(d*.48), round(d*.48))
        record = dict(p=None, state="unknown", q=quality(corr))
        result.append(record)
        if corr < .49:
            continue
        expected = last+pos-anchor
        anchor = pos
        states = []
        for j, pt in enumerate(expected):
            loc, score = match(mono, tpl[j], pt, round(d*.24), round(d*.29))
            coverage = iris(im, loc, radius) / max(1, counts[j])
            closed = lid(mono, pt, d)
            if score >= .55 and coverage >= .30:
                states.append("open")
                last[j] = loc
            elif coverage < .20 and closed is not None and score < .58:
                states.append("shut")
                last[j] = closed
            else:
                states.append("unknown")
                last[j] = pt
        record.update(left=states[0], right=states[1])
        if states[1] != "unknown" and states[0] in (states[1], "unknown"):
            record.update(p=xy(last[1]), state=states[1], both=states[0] == states[1])
    return result


def runs(track, state):
    begin = None
    for i in range(len(track)+1):
        if i < len(track) and track[i]["state"] == state:
            if begin is None:
                begin = i
        elif begin is not None:
            yield begin, i
            begin = None


def summarize(track, time_edges, width):
    """All intervals are half-open. Keep raw unknown states, without gap filling."""
    for a, b in list(runs(track["silver"], "near")):
        points = np.array([item["p"] for item in track["silver"][a:b]])
        # A moving hand can be near the edge before settling. Mark the union
        # of half-second windows whose centre stays inside a small square.
        for start in range(a, b):
            end = int(np.searchsorted(time_edges, time_edges[start]+.5))
            if end > b:
                break
            if np.ptp(points[start-a:end-a], axis=0).max() <= width*.17:
                for item in track["silver"][start:end]:
                    item["state"] = "hold"
    events = []
    for key, states in (("silver", ["away", "hold"]), ("orange", ["reach"]), ("eyes", ["shut"])):
        row = track[key]
        for a, b in sorted(run for state in states for run in runs(row, state)):
            state = row[a]["state"]
            duration = time_edges[b]-time_edges[a]
            if state == "shut":
                if not (.055 <= duration <= .40 and a > 0 and b < len(row)):
                    continue
                if row[a-1]["state"] != "open" or row[b]["state"] != "open":
                    continue
            elif duration < .10:
                continue
            events.append(dict(key=key, state=state, start=time_edges[a], end=time_edges[b],
                               frames=b-a, both=all(item.get("both") for item in row[a:b]) if key=="eyes" else None))
    return sorted(events, key=lambda event: event["start"])


def measure(frames, edges, seeds):
    wrist, hand, center, rim, pair, pin = seeds
    gray = [cv.cvtColor(f, cv.COLOR_BGR2GRAY) for f in frames]
    main, width = silver(frames, center, rim)
    tracks = dict(silver=main, orange=orange(gray, wrist, hand), eyes=eyes(frames, gray, pair, pin))
    events = summarize(tracks, edges, width)
    return dict(tracks=tracks, events=events, width=width, seeds=seeds)


def process(source, snapshot, indices):
    results = []
    for i in indices:
        scene = snapshot["shots"][i]
        begin = time.perf_counter()
        frames = read_frames(source, scene["pts"])
        decoded = time.perf_counter()
        run = measure(frames, scene["pts"]+[scene["end"]], SEEDS[i])
        finished = time.perf_counter()
        del frames
        run["decodeMs"] = round((decoded-begin)*1000)
        run["computeMs"] = round((finished-decoded)*1000)
        results.append(run)
        print(i, len(scene["pts"]), run["decodeMs"], run["computeMs"], run["events"])
    return dict(version=1, algorithm=hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
                opencv=cv.__version__, results=results)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--main-only", action="store_true")
    args = parser.parse_args()
    if not (args.folder / "MANIFEST.json").is_file():
        parser.error("Use an existing managed evidence folder")
    path = Path(__file__).parent / "data" / "observation.json"
    snapshot = json.loads(path.read_text(encoding="utf-8"))
    result = process(args.source, snapshot, [0] if args.main_only else range(3))
    filename = "sofa_main.json" if args.main_only else "sofa_cpu.json"
    with (args.folder / filename).open("x", encoding="utf-8") as f:
        json.dump(result, f, ensure_ascii=False, separators=(",", ":"))
