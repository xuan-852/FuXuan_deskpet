"""Compile a local PNG/JPEG into R47 light sites. Requires Pillow and NumPy.

    python -B scripts/daily/r47_star.py fixtures
    python -B scripts/daily/r47_star.py compile input.png Ink47.bytes

The opt-in asset belongs beside Profiles/ in the player's StreamingAssets.
Only geometry, tint, intensity and an edge flag are exported, never metadata,
screen samples, a trajectory, timing or a particular hand.
"""
from __future__ import annotations

import argparse
import struct
import uuid
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageOps


RESOURCE = Path(__file__).resolve().parents[2] / "code/desktop_unity/Assets/Resources"
HEADER = struct.Struct("<6sH")
RECORD = struct.Struct("<hhhBBBBB")
MAGIC = b"FXI47\x01"
SITE_LIMIT = 800


def raster(source: Path) -> np.ndarray:
    """Constrain decoded size, apply orientation and discard all source metadata."""
    with Image.open(source, formats=["PNG", "JPEG"]) as image:
        if image.width * image.height > 16_777_216:
            raise ValueError("Please use an image of at most 16 megapixels")
        return pixels(ImageOps.exif_transpose(image))


def pixels(image: Image.Image) -> np.ndarray:
    rgba = image.convert("RGBA")
    rgba.thumbnail((224, 224), Image.Resampling.LANCZOS)
    return np.asarray(rgba)


def regions(rgba: np.ndarray):
    """Alpha masks, flat backgrounds and busy photographs share one sampler."""
    rgb = rgba[:, :, :3].astype(np.float32)
    alpha = rgba[:, :, 3].astype(np.float32) / 255
    neighbours = np.pad(rgb, ((1, 1), (1, 1), (0, 0)), mode="edge")
    dx = np.max(abs(neighbours[1:-1, 2:] - neighbours[1:-1, :-2]), axis=2)
    dy = np.max(abs(neighbours[2:, 1:-1] - neighbours[:-2, 1:-1]), axis=2)
    contrast = np.maximum(dx, dy)
    if alpha.min() < .5:
        mask = alpha > .5
    else:
        border = np.concatenate((rgb[0], rgb[-1], rgb[:, 0], rgb[:, -1]))
        sky = np.median(border, axis=0)
        noise = np.max(abs(border - sky), axis=1)
        cutoff = np.clip(np.percentile(noise, 90) * 1.4, 14, 70)
        # Suppress resampling and JPEG halos around strongly contrasting ink.
        difference = np.max(abs(rgb - sky), axis=2)
        cutoff = max(cutoff, .30 * np.percentile(difference, 98))
        mask = difference > cutoff
        # No clear background. Select local edges instead of tracing the frame.
        if (noise > cutoff).mean() > .24 or mask.mean() > .89:
            mask = contrast >= max(12, np.percentile(contrast, 80))
    if mask.sum() < 24:
        raise ValueError("No distinct shape. Try a larger image or a transparent background.")

    # Inward distance to the silhouette defines a shallow volume. An image is
    # a projection, so back surfaces are a stylisation, not recovered geometry.
    depth = np.zeros(mask.shape, np.float32)
    active = mask
    while active.any():
        depth += active
        q = np.pad(active, 1)
        active = active & q[:-2, 1:-1] & q[2:, 1:-1] & q[1:-1, :-2] & q[1:-1, 2:]
    return mask, depth, contrast


def compile_sites(rgba: np.ndarray) -> bytes:
    mask, depth, contrast = regions(rgba)
    y, x = np.nonzero(mask)
    xy = np.column_stack((x, -y)).astype(np.float32)
    xy -= .5 * (xy.min(axis=0) + xy.max(axis=0))
    xy *= .91 / np.sqrt((xy * xy).sum(axis=1).max())
    colours = rgba[y, x, :3].astype(np.float32)
    alpha = rgba[y, x, 3] / 255
    rim = (depth[y, x] <= 1) | (contrast[y, x] >= 70)
    light = colours @ np.array([.213, .715, .072]) / 255
    weight = (1 + 4 * rim + .85 * light) * (.25 + .75 * alpha)
    # Farthest point sampling with higher resolution on silhouettes and
    # internal colour boundaries. Neither source order nor a pen path is saved.
    closest = np.full(len(x), np.inf, np.float32)
    indices = np.empty(min(SITE_LIMIT, len(x)), np.int32)
    i = int(weight.argmax())
    for k in range(len(indices)):
        indices[k] = i
        a = xy[:, 0] - xy[i, 0]
        b = xy[:, 1] - xy[i, 1]
        np.minimum(closest, a * a + b * b, out=closest)
        i = int((closest * weight).argmax())
    indices.sort()
    u, v = xy[indices].T
    thick = np.sqrt(depth[y[indices], x[indices]] / depth.max())
    # Independent, repeatable front/back layers plus a gentle central curve.
    rng = np.random.default_rng(47)
    z = (.042 + .184 * thick) * rng.uniform(-1, 1, len(u)) + .074 * (u * u - .25)
    position = np.column_stack((u, v, z))
    if np.max(np.linalg.norm(position, axis=1)) > .955:
        position *= .955 / np.max(np.linalg.norm(position, axis=1))
    points = np.rint(position * 32767).astype(np.int16)
    strength = (.37 + .32 * light + .29 * rim) * np.sqrt(alpha)
    power = np.clip(np.rint(strength * 255), 1, 255).astype(np.uint8)
    # Keep hue while giving very dark ink a luminous core.
    tint = np.rint(255 - (255 - colours) * .88).astype(np.uint8)
    packet = bytearray(HEADER.pack(MAGIC, len(indices)))
    for p, j in zip(points, indices):
        packet.extend(RECORD.pack(*p, *tint[j], power[j], int(rim[j])))
    return bytes(packet)


# Original vector studies for the shipped examples. All pass through the
# same RGBA compiler, whose input and output contain no catalogue key.
def studies():
    def paper():
        image = Image.new("RGBA", (256, 256))
        return image, ImageDraw.Draw(image)

    def arc(path):
        points = [path[0]]
        for k in range(1, len(path), 3):
            p, q, r, s = map(np.asarray, path[k - 1:k + 3])
            for t in np.linspace(0, 1, 36):
                a = 1 - t
                points.append(tuple(p * a**3 + 3*q*t*a*a + 3*r*t*t*a + s*t**3))
        return points

    def wing(draw, outline, hue, border):
        poly = arc(outline)
        draw.polygon(poly, fill=hue)
        draw.line(poly, fill=border, width=4)

    image, d = paper()
    wing(d, [(127,127),(89,73),(60,46),(14,39),(17,92),(24,121),(54,131),
             (77,140),(91,134),(127,127)], "#596fc5", "#75eef2")
    wing(d, [(124,130),(91,124),(58,134),(38,158),(38,189),(65,200),(81,189),
             (82,199),(75,223),(68,231),(94,223),(116,187),(124,130)], "#9a61c1", "#ffc2d9")
    for p in [[(122,123),(90,106),(62,113),(33,58)],
              [(120,127),(80,112),(75,137),(40,113)],
              [(123,134),(104,145),(80,155),(77,188)],
              [(118,139),(79,151),(80,179),(50,164)]]:
        d.line(arc(p), fill="#94ddff", width=3)
    d.ellipse((37,66,64,88), fill="#223680", outline="#f7f1b2", width=4)
    d.ellipse((61,150,85,173), fill="#3b2c74", outline="#ffb58c", width=5)
    d.line(arc([(128,99),(123,76),(113,65),(97,60)]), fill="#ffcb8f", width=3)
    image.alpha_composite(ImageOps.mirror(image))
    d.ellipse((122,98,134,163), fill="#ffd596")
    d.ellipse((121,90,135,104), fill="#fff9d5")
    yield "Butterfly", image

    image, d = paper()
    wing(d, [(79,155),(52,148),(24,185),(34,237),(48,208),(75,189),(97,181),
             (125,212),(161,209),(182,184),(129,189),(109,155),(79,155)], "#ef986d", "#ffe4aa")
    wing(d, [(138,73),(116,48),(70,61),(46,34),(56,75),(96,102),(138,73)], "#dc6654", "#ffbf8a")
    wing(d, [(167,104),(191,130),(142,149),(129,162),(127,137),(141,111),(167,104)], "#ec885f", "#ffd29d")
    wing(d, [(222,33),(177,6),(48,60),(69,139),(76,160),(82,165),(86,176),
             (92,117),(128,124),(169,114),(200,106),(233,63),(222,33)], "#ffe8b0", "#ffce8e")
    d.polygon(arc([(172,27),(168,53),(216,58),(177,91),(141,84),(162,51),(127,44),
                   (144,36),(151,32),(172,27)]), fill="#f3634f")
    d.ellipse((90,72,126,102), fill="#ff914c")
    d.ellipse((197,44,210,57), fill="#362c55", outline="#fffde2", width=3)
    d.line(arc([(202,83),(214,86),(227,85),(239,74)]), fill="#ffd396", width=3)
    d.line(arc([(86,160),(78,99),(144,109),(167,88)]), fill="#ef8565", width=4)
    yield "Koi", image

    image, d = paper()
    wing(d, [(49,208),(20,114),(103,31),(225,20),(186,143),(159,184),(49,208)],
         "#39a3b8", "#91f7ec")
    d.polygon(arc([(52,203),(139,80),(192,60),(224,21),(196,136),(145,184),(52,203)]),
              fill="#758ccd")
    for k in range(7):
        t = .1 + k * .103
        x, y = 49 + 173*t, 208 - 189*t
        gap = (0,0,0,0)
        length = int(105 * np.sin(np.pi*t))
        d.polygon([(x-5,y-6),(x-length*.63,y-length),(x-length*.36,y-length)], fill=gap)
        d.polygon([(x+6,y+6),(x+length,y+length*.38),(x+length,y+length*.19)], fill=gap)
    d.ellipse((122,51,181,111), fill="#28639c", outline="#f9e3a0", width=6)
    d.ellipse((137,63,172,95), fill="#94e9d1")
    d.line(arc([(22,242),(60,196),(73,154),(150,83)]), fill="#ffe1a1", width=6)
    yield "Feather", image


def fixtures():
    for key, image in studies():
        name = "Ink47" + key + ".bytes"
        target = RESOURCE / name
        target.write_bytes(compile_sites(pixels(image)))
        guid = uuid.uuid5(uuid.NAMESPACE_URL, "FuXuan/Ink47/" + key).hex
        meta = f"fileFormatVersion: 2\nguid: {guid}\nTextScriptImporter:\n  externalObjects: {{}}\n"
        Path(str(target) + ".meta").write_bytes(meta.encode("utf-8"))
        print(name, target.stat().st_size)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="command", required=True)
    sub.add_parser("fixtures", help="regenerate the three original built-in targets")
    convert = sub.add_parser("compile", help="convert one explicit PNG or JPEG")
    convert.add_argument("source", type=Path)
    convert.add_argument("destination", type=Path)
    args = parser.parse_args()
    if args.command == "fixtures":
        fixtures()
    else:
        packet = compile_sites(raster(args.source))
        with args.destination.open("xb") as out:
            out.write(packet)
        print(f"{(len(packet) - HEADER.size) // RECORD.size} sites, {len(packet)} bytes")


if __name__ == "__main__":
    main()
