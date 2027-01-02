"""Author the two silent atlas films from local cels in Edge. No network."""
import argparse
import base64
from pathlib import Path
import subprocess

import imageio_ffmpeg
from playwright.sync_api import sync_playwright

SITE = Path(__file__).resolve().parent
LAB = Path("E:/FuXuanLab/scratch")
FPS = 48
CELS = dict(pond="pond-hd.png", sky="sky.webp", water="water.png",
            hand="hand.png", look="look.png")


def assets():
    result = {}
    for key, suffix in CELS.items():
        f = SITE / "assets" / ("atlas-" + suffix)
        prefix = "data:image/" + suffix.split(".")[-1] + ";base64,"
        result[key] = prefix + base64.b64encode(f.read_bytes()).decode("ascii")
    return result


def render(target, back):
    folder = target.resolve().parent
    if (folder.parent != LAB or not (folder / "MANIFEST.json").is_file()
            or target.suffix.lower() != ".mp4" or target.exists()):
        raise ValueError("请指定受管目录中的新 MP4 文件名")
    duration = 4 if back else 7
    with sync_playwright() as p:
        browser = p.chromium.launch(channel="msedge", headless=True,
                                    args=["--disable-gpu", "--disable-background-networking"])
        try:
            page = browser.new_page(offline=True)
            page.add_script_tag(path=SITE / "src" / "atlas_film.js")
            page.evaluate("async a => {window.paint = await atlasFilm(a)}", assets())
            args = [imageio_ffmpeg.get_ffmpeg_exe(), "-v", "error", "-n", "-f", "image2pipe",
                    "-framerate", str(FPS), "-vcodec", "png", "-i", "-", "-an",
                    "-c:v", "libx264", "-preset", "fast", "-threads", "5", "-crf", "13",
                    "-pix_fmt", "yuv420p", "-colorspace", "bt709", "-color_trc", "bt709",
                    "-color_primaries", "bt709", "-vf", "scale=out_color_matrix=bt709",
                    "-movflags", "+faststart", str(target)]
            with subprocess.Popen(args, stdin=subprocess.PIPE) as encoder:
                for index in range(duration * FPS):
                    png = page.evaluate("([t,back])=>paint(t,back)", [index / FPS, back])
                    encoder.stdin.write(base64.b64decode(png))
                    if index % FPS == 0:
                        print(f"{index // FPS}/{duration}", flush=True)
                encoder.stdin.close()
                if encoder.wait():
                    raise RuntimeError("编码失败")
        finally:
            browser.close()
    if imageio_ffmpeg.count_frames_and_secs(str(target)) != (duration * FPS, duration):
        raise RuntimeError("转场帧数或时长错误")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--back", action="store_true", help="渲染落星归水")
    parser.add_argument("--output", type=Path, required=True)
    opt = parser.parse_args()
    render(opt.output, opt.back)
