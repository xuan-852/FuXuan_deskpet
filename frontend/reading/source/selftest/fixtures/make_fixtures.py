"""Regenerate the self-authored PDF fixtures used by the RD02 browser test.

Development-only generator (not a runtime dependency). Requires:
  reportlab, pypdf, Pillow  (tested with the versions printed by --versions)
Run from this directory:
  python make_fixtures.py
All documents contain only self-written placeholder text or simple shapes.
"""
from __future__ import annotations

import sys
from pathlib import Path

from PIL import Image, ImageDraw
from pypdf import PdfReader, PdfWriter
from reportlab.lib.pagesizes import A4
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.cidfonts import UnicodeCIDFont
from reportlab.pdfgen import canvas

HERE = Path(__file__).resolve().parent
REPEATED = "The quick brown fox jumps over the lazy dog."
CJK_FONT = "STSong-Light"


def _register_cjk() -> None:
    try:
        pdfmetrics.getFont(CJK_FONT)
    except KeyError:
        pdfmetrics.registerFont(UnicodeCIDFont(CJK_FONT))


def make_text_pdf(path: Path, pages: list[list[str]]) -> None:
    _register_cjk()
    c = canvas.Canvas(str(path), pagesize=A4, invariant=1)
    c.setTitle("RD02 self-authored sample")
    c.setAuthor("RD02 selftest")
    width, height = A4
    for lines in pages:
        y = height - 90
        for line in lines:
            c.setFont(CJK_FONT, 14)
            c.drawString(72, y, line)
            y -= 30
        c.showPage()
    c.save()


def make_image_only_pdf(path: Path) -> None:
    img = Image.new("RGB", (320, 220), "white")
    draw = ImageDraw.Draw(img)
    draw.rectangle((20, 20, 300, 200), outline="black", width=3)
    draw.line((40, 180, 280, 40), fill="gray", width=4)
    tmp = HERE / "_scan_tmp.png"
    img.save(tmp)
    try:
        c = canvas.Canvas(str(path), pagesize=A4, invariant=1)
        c.setTitle("RD02 image-only sample")
        c.drawImage(str(tmp), 80, 420, width=420, height=290)
        c.showPage()
        c.save()
    finally:
        tmp.unlink(missing_ok=True)


def make_encrypted_pdf(source: Path, target: Path, password: str) -> None:
    writer = PdfWriter(clone_from=str(source))
    writer.encrypt(user_password=password, owner_password=password + "-owner")
    with target.open("wb") as fh:
        writer.write(fh)


def main() -> int:
    if "--versions" in sys.argv:
        import pypdf
        import reportlab

        print("reportlab", reportlab.Version)
        print("pypdf", pypdf.__version__)
        print("Pillow", Image.__version__)
        return 0

    make_text_pdf(
        HERE / "sample-text.pdf",
        [
            [
                "阅读测试 · 第一页",
                "符玄桌面共读：这是一段可被选中的真实文字。",
                REPEATED,
                "First page unique sentence for selection checks.",
            ],
            [
                "阅读测试 · 第二页",
                "第二页的上下文与第一页不同。",
                REPEATED,
                "Second page unique sentence for selection checks.",
            ],
        ],
    )
    make_text_pdf(
        HERE / "other-book.pdf",
        [
            [
                "另一份资料 · 仅一页",
                "换书测试：这是一本不同的书。",
                "A different document for the book-switch check.",
            ]
        ],
    )
    make_encrypted_pdf(HERE / "sample-text.pdf", HERE / "encrypted.pdf", "rd02-secret")
    make_image_only_pdf(HERE / "scanned-no-text.pdf")
    (HERE / "corrupt.pdf").write_bytes(
        b"%PDF-1.7\n% self-authored corrupt fixture\n"
        + bytes(range(64)) * 4
        + b"\n%%EOF\n"
    )
    print("fixtures written to", HERE.name)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
