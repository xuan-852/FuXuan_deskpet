"""Independent offline checks of site packets, not a Unity or hand-motion test."""
from __future__ import annotations

import argparse
import json
import math
import struct
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

import r47_star as ink


def unseen():
    # No part of either drawing is a catalogue resource or a compiler input rule.
    moon = Image.new("RGBA", (255, 156))
    d = ImageDraw.Draw(moon)
    d.ellipse((26, 9, 160, 143), fill="#ffd681")
    d.ellipse((63, 1, 178, 115), fill=(0, 0, 0, 0))
    d.polygon([(163, 21), (170, 51), (199, 60), (170, 66),
               (163, 97), (156, 66), (127, 60), (156, 51)], fill="#52e0fa")
    d.ellipse((201, 92, 218, 109), fill="#ff9dca")
    yield "crescent.png", moon

    ship = Image.new("RGB", (210, 175), "#fffdf6")
    d = ImageDraw.Draw(ship)
    d.polygon([(14, 111), (194, 106), (160, 143), (44, 147)], fill="#1758ab")
    d.polygon([(98, 11), (33, 94), (98, 94)], fill="#ca405b")
    d.polygon([(110, 30), (175, 92), (110, 94)], fill="#ee9742")
    d.line([(104, 12), (104, 115)], fill="#255674", width=4)
    d.line([(33, 158), (102, 159), (181, 153)], fill="#3299a6", width=4)
    yield "boat.jpg", ship

    # Kept out until after the JPEG fringe threshold was finalised.
    ring = Image.new("RGBA", (208, 244))
    d = ImageDraw.Draw(ring)
    d.ellipse((36, 29, 172, 165), outline="#f5aa62", width=9)
    d.ellipse((48, 41, 160, 153), outline="#d784d8", width=3)
    for i in range(11):
        a = math.tau * i / 11
        p = (104 + 53 * math.cos(a), 97 + 53 * math.sin(a))
        q = (104 + 53 * math.cos(a + 2.28), 97 + 53 * math.sin(a + 2.28))
        d.line([p, q], fill="#88c9f1", width=2)
    for x, y in [(72, 197), (104, 222), (136, 197)]:
        d.line([(x, 156), (x, y)], fill="#ffd696", width=3)
        d.polygon([(x, y-12), (x-7, y), (x, y+10), (x+7, y)], fill="#a4f0df")
    yield "pendant.png", ring

    kite = Image.new("RGB", (167, 235), "white")
    d = ImageDraw.Draw(kite)
    d.polygon([(20, 75), (118, 17), (148, 73), (76, 150)], fill="#279a85")
    d.polygon([(20, 75), (118, 17), (99, 75)], fill="#d05395")
    d.polygon([(99, 75), (148, 73), (76, 150)], fill="#424c9e")
    d.line([(76, 147), (31, 175), (66, 191), (54, 218)], fill="#b98835", width=5)
    d.polygon([(18, 154), (54, 177), (42, 192)], fill="#a24e96")
    yield "kite.jpg", kite


def unpack(packet):
    magic, count = struct.unpack_from("<6sH", packet)
    assert magic == b"FXI47\x01" and 24 <= count <= 900
    assert len(packet) == 8 + 11 * count
    values = np.asarray(list(struct.iter_unpack("<hhhBBBBB", packet[8:])))
    xyz = values[:, :3] / 32767
    assert np.max(np.linalg.norm(xyz, axis=1)) <= .96
    assert len(np.unique(xyz, axis=0)) == count
    assert np.all(values[:, 6] > 0) and set(values[:, 7]) <= {0, 1}
    assert min(xyz[:, 2]) < -.05 and max(xyz[:, 2]) > .05
    return xyz, values[:, 3:6], values[:, 6] / 255, values[:, 7]


def compare(rgba, xyz, colour):
    # Reference segmentation is independent of the converter's border model.
    visible = (rgba[:, :, 3] > 127) if rgba[:, :, 3].min() < 128 else (rgba[:, :, :3].min(axis=2) < 164)
    p = np.pad(visible, 1)
    edge = visible & ~(p[:-2, 1:-1] & p[2:, 1:-1] & p[1:-1, :-2] & p[1:-1, 2:])
    y, x = np.nonzero(edge)
    points = np.column_stack((x, -y)).astype(float)
    centre = .5 * (points.min(axis=0) + points.max(axis=0))
    points -= centre
    scale = .91 / np.linalg.norm(points, axis=1).max()
    points *= scale
    hit = []
    for i in range(0, len(points), 128):
        q = points[i:i+128, None, :] - xyz[None, :, :2]
        hit.extend((q * q).sum(axis=2).min(axis=1) < .05**2)
    u, v = np.rint(xyz[:, :2] / scale + centre).astype(int).T
    u = np.clip(u, 0, rgba.shape[1]-1)
    v = np.clip(-v, 0, rgba.shape[0]-1)
    tint_error = np.mean(abs(colour - rgba[v, u, :3].astype(float)), axis=1)
    return {
        "edge_recall_0.05": round(float(np.mean(hit)), 4),
        "fraction_on_foreground": round(float(visible[v, u].mean()), 4),
        "median_absolute_rgb_error": round(float(np.median(tint_error)), 2),
    }


def project(xyz, colour, power, angle):
    # Orthographic scatter plot of packet coordinates only. No runtime renderer.
    th = math.radians(angle)
    x = xyz[:, 0] * math.cos(th) - xyz[:, 2] * math.sin(th)
    z = xyz[:, 0] * math.sin(th) + xyz[:, 2] * math.cos(th)
    image = Image.new("RGB", (256, 236), "#101328")
    d = ImageDraw.Draw(image)
    for j in z.argsort()[::-1]:
        cx, cy = round(128 + x[j] * 120), round(118 - xyz[j, 1] * 120)
        tone = tuple((colour[j] * (.49 + .51 * power[j])).astype(int))
        d.ellipse((cx-1, cy-1, cx+1, cy+1), fill=tone)
    return image


def check(out: Path):
    if not out.is_dir():
        raise ValueError("Provide an existing managed scratch directory")
    jobs = [(k, ink.pixels(image), False) for k, image in ink.studies()]
    for name, image in unseen():
        path = out / name
        image.save(path)
        jobs.append((path.stem, ink.raster(path), True))
    evidence = {}
    chart = Image.new("RGB", (768, 256 * len(jobs)), "#101328")
    for i, (label, rgba, holdout) in enumerate(jobs):
        packet = ink.compile_sites(rgba)
        assert packet == ink.compile_sites(rgba)
        if holdout:
            (out / (label + ".bytes")).write_bytes(packet)
        else:
            assert packet == (ink.RESOURCE / ("Ink47" + label + ".bytes")).read_bytes()
        xyz, colour, power, edge = unpack(packet)
        metrics = compare(rgba, xyz, colour)
        metrics.update(holdout=holdout, post_freeze=label in {"kite", "pendant"},
                       sites=len(xyz), edge_sites=int(edge.sum()),
                       depth_span=round(float(np.ptp(xyz[:, 2])), 4),
                       max_radius=round(float(np.linalg.norm(xyz, axis=1).max()), 4),
                       bytes=len(packet))
        evidence[label] = metrics
        print(label, metrics)
        top = i * 256
        source = Image.fromarray(rgba)
        chart.paste(source, ((256-source.width)//2, top+(236-source.height)//2), source)
        for col, angle in enumerate((0, 65), start=1):
            chart.paste(project(xyz, colour, power, angle), (col * 256, top))
        for col, caption in enumerate((label + "  /  source", "front", "65 degrees")):
            ImageDraw.Draw(chart).text((col * 256 + 18, top + 236), caption, fill="#fff1dd")
    for alpha in (0, 255):
        try:
            ink.compile_sites(ink.pixels(Image.new("RGBA", (64, 64), (0, 0, 0, alpha))))
        except ValueError:
            continue
        raise AssertionError("Blank input must not produce a pose target")
    chart.save(out / "projection47.png")
    (out / "metrics47.json").write_text(json.dumps(evidence, indent=2) + "\n", encoding="utf-8")
    for label, metrics in evidence.items():
        assert metrics["edge_recall_0.05"] > .85, label
        assert metrics["fraction_on_foreground"] > .75, label
        assert metrics["median_absolute_rgb_error"] < 32, label


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("out", type=Path)
    check(cli.parse_args().out)
