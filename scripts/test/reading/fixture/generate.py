#!/usr/bin/env python3
"""Generate the RD01 reading-fixture PDF and its truth.json.

The fixture is self-written Chinese prose laid out by this script.  The PDF is
drawn with ReportLab from one in-memory layout, and truth.json is emitted from
that same layout, so text offsets and rectangles always describe the PDF that
was just written.

Usage (from the repository root, outputs must go to the task scratch dir):
    python -B scripts/test/reading/fixture/generate.py --out E:\\FuXuanLab\\scratch\\20261222-rd01-fixture\\out
"""

from __future__ import annotations

import argparse
import datetime as _dt
import json
from pathlib import Path

from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.pdfgen import canvas

SCHEMA = "rd01-reading-fixture-truth/v1"
DOC_ID = "fuxuan-reading-rd01-fixture"
REVISION = "1"
PDF_NAME = "rd01_fixture.pdf"
TRUTH_NAME = "truth.json"

PAGE_W = 595.0
PAGE_H = 842.0

# The sentence that appears verbatim once on page 1 and once on page 2.
REPEATED_SENTENCE = "先核对潮位尺读数，再记录风向与浪高。"

FONT_CANDIDATES = [
    (r"C:\Windows\Fonts\msyh.ttc", 0),
    (r"C:\Windows\Fonts\simsun.ttc", 0),
    (r"C:\Windows\Fonts\simhei.ttf", 0),
    (r"C:\Windows\Fonts\Deng.ttf", 0),
]

NO_LINE_START = set("，。、；：？！）》】」』”’")
NO_LINE_END = set("（《【「『“‘")


def utf16_len(text: str) -> int:
    """Length of text in UTF-16 code units."""
    return len(text.encode("utf-16-le")) // 2


def _wrap_text(text: str, width: float, font: str, size: float) -> list[str]:
    """Greedy wrap that keeps closing punctuation off the next line start."""
    lines: list[str] = []
    cur = ""
    for ch in text:
        candidate = cur + ch
        if cur and pdfmetrics.stringWidth(candidate, font, size) > width:
            if ch in NO_LINE_START:
                # Allow a tiny overflow into the gutter instead of orphaning
                # closing punctuation at the start of the next line.
                lines.append(candidate)
                cur = ""
                continue
            if cur[-1] in NO_LINE_END:
                carried = cur[-1]
                lines.append(cur[:-1])
                cur = carried + ch
            else:
                lines.append(cur)
                cur = ch
        else:
            cur = candidate
    if cur:
        lines.append(cur)
    for line in lines:
        if pdfmetrics.stringWidth(line, font, size) > width + size:
            raise ValueError(f"line overflows column by more than one glyph: {line!r}")
    return lines


def _layout_paragraph(
    *,
    pid: str,
    role: str,
    column: str,
    text: str,
    x: float,
    width: float,
    y_top: float,
    font: str,
    size: float,
    line_height: float,
    gap_after: float,
) -> tuple[dict, float]:
    lines = _wrap_text(text, width, font, size)
    ascent, descent = pdfmetrics.getAscentDescent(font, size)
    height = ascent - descent
    line_items = []
    y = y_top
    for line in lines:
        line_width = pdfmetrics.stringWidth(line, font, size)
        rect = {"x": round(x, 3), "y": round(y, 3), "width": round(line_width, 3), "height": round(height, 3)}
        char_rects = []
        prefix_width = 0.0
        for char in line:
            char_width = pdfmetrics.stringWidth(char, font, size)
            char_rects.append(
                {
                    "char": char,
                    "rect": {
                        "x": round(x + prefix_width, 3),
                        "y": round(y, 3),
                        "width": round(char_width, 3),
                        "height": round(height, 3),
                    },
                }
            )
            prefix_width += char_width
        line_items.append(
            {
                "text": line,
                "rect": rect,
                "baseline_pdf": round(PAGE_H - (y + ascent), 3),
                "char_rects": char_rects,
            }
        )
        y += line_height
    paragraph = {
        "id": pid,
        "role": role,
        "column": column,
        "text": text,
        "font": font,
        "fontSize": size,
        "lineHeight": line_height,
        "x": x,
        "width": width,
        "lines": line_items,
    }
    return paragraph, y + gap_after


def _find_font(explicit: str | None) -> tuple[str, str]:
    candidates: list[tuple[str, int]] = []
    if explicit:
        candidates.append((explicit, 0))
    candidates.extend((path, idx) for path, idx in FONT_CANDIDATES)
    for path, index in candidates:
        if Path(path).is_file():
            name = "RD01CJK"
            if name not in pdfmetrics.getRegisteredFontNames():
                pdfmetrics.registerFont(TTFont(name, path, subfontIndex=index))
            return name, path
    raise FileNotFoundError("No CJK font found; pass --font pointing to a .ttf/.ttc file")


def _build_layout(font: str) -> tuple[list[dict], dict]:
    pages: list[dict] = []

    # ---- Page 1: two columns, repeated sentence in the left column --------
    p1_paras: list[dict] = []
    y = 56.0
    title, y = _layout_paragraph(
        pid="p1-title", role="title", column="full",
        text="海岸观测站值守手册（节选）",
        x=50.0, width=495.0, y_top=y, font=font, size=16.0, line_height=24.0, gap_after=24.0,
    )
    p1_paras.append(title)
    columns_top = y

    left_x, left_w = 50.0, 230.0
    right_x, right_w = 315.0, 230.0

    ly = columns_top
    for pid, role, text, size, lh, gap in [
        ("p1-pre", "body", "清晨低潮且能见度良好时，可按常规流程由一人独立值守。", 12.0, 20.0, 8.0),
        ("p1-s", "body", REPEATED_SENTENCE, 12.0, 20.0, 8.0),
        ("p1-note", "body", "读数保留一位小数，风向按八个方位记录。", 12.0, 20.0, 8.0),
        ("p1-cross", "body", "交接班时，上一班观测员应在记录本上写清仪器状态、潮位变化与未完成的巡测路线，由下一班逐项签收。", 12.0, 20.0, 8.0),
    ]:
        para, ly = _layout_paragraph(
            pid=pid, role=role, column="left", text=text,
            x=left_x, width=left_w, y_top=ly, font=font, size=size, line_height=lh, gap_after=gap,
        )
        p1_paras.append(para)

    ry = columns_top
    for pid, role, text, size, lh, gap in [
        ("p1-r-head", "heading", "夜间常规", 14.0, 22.0, 6.0),
        ("p1-r-rule", "body", "夜间巡测间隔不得超过两小时。", 12.0, 20.0, 8.0),
        ("p1-r-note", "body", "遇大雾强风应缩短间隔并保持应急灯常亮。", 12.0, 20.0, 8.0),
    ]:
        para, ry = _layout_paragraph(
            pid=pid, role=role, column="right", text=text,
            x=right_x, width=right_w, y_top=ry, font=font, size=size, line_height=lh, gap_after=gap,
        )
        p1_paras.append(para)

    pages.append(
        {
            "page": 1,
            "width": PAGE_W,
            "height": PAGE_H,
            "layout": "two-column",
            "columns": [
                {"id": "left", "x": left_x, "y": columns_top, "width": left_w},
                {"id": "right", "x": right_x, "y": columns_top, "width": right_w},
            ],
            "paragraphs": p1_paras,
        }
    )

    # ---- Page 2: single full-width column, repeated sentence as target ----
    p2_paras: list[dict] = []
    y = 56.0
    for pid, role, text, size, lh, gap, col in [
        ("p2-title", "title", "夜间高潮值守补充规定", 16.0, 24.0, 24.0, "full"),
        ("p2-pre", "body", "夜间高潮且能见度不足时，值班员不得独自靠近栈桥外沿，应先确认护栏与照明完好。", 12.0, 20.0, 8.0, "full"),
        ("p2-target", "body", REPEATED_SENTENCE, 12.0, 20.0, 8.0, "full"),
        ("p2-post", "body", "若读数与上一班相差超过零点三米，须由两人复核，并在交班前上报站长。", 12.0, 20.0, 8.0, "full"),
        ("p2-tail", "body", "本页规定只在夜间高潮时段生效，日间仍按第一页流程执行。", 12.0, 20.0, 8.0, "full"),
    ]:
        para, y = _layout_paragraph(
            pid=pid, role=role, column=col, text=text,
            x=50.0, width=495.0, y_top=y, font=font, size=size, line_height=lh, gap_after=gap,
        )
        p2_paras.append(para)

    pages.append(
        {
            "page": 2,
            "width": PAGE_W,
            "height": PAGE_H,
            "layout": "single-column",
            "columns": [{"id": "full", "x": 50.0, "y": 56.0, "width": 495.0}],
            "paragraphs": p2_paras,
        }
    )
    return pages, {"fontPath": font}


def _assign_offsets(pages: list[dict]) -> None:
    """Attach UTF-16 page-text offsets to paragraphs, lines and characters."""
    for page in pages:
        offset = 0
        all_lines: list[str] = []
        for para in page["paragraphs"]:
            para_offset = offset
            quote_parts: list[str] = []
            line_truth: list[dict] = []
            char_truth: list[dict] = []
            for li, line in enumerate(para["lines"]):
                line_text = line["text"]
                if li:
                    quote_parts.append("\n")
                    offset += 1
                line_offset = offset
                quote_parts.append(line_text)
                for ci, char in enumerate(line_text):
                    if ord(char) > 0xFFFF:
                        raise ValueError("fixture text must stay within the BMP for 1:1 UTF-16 offsets")
                    char_truth.append(
                        {
                            "offset": line_offset + ci,
                            "char": char,
                            "rect": line["char_rects"][ci]["rect"],
                        }
                    )
                line_truth.append(
                    {
                        "start": line_offset,
                        "end": line_offset + utf16_len(line_text),
                        "quote": line_text,
                        "rect": line["rect"],
                        "baseline_pdf": line["baseline_pdf"],
                    }
                )
                offset += utf16_len(line_text)
            quote = "".join(quote_parts)
            para["start"] = para_offset
            para["end"] = offset
            para["quote"] = quote
            para["lines_truth"] = line_truth
            para["rects"] = [item["rect"] for item in line_truth]
            para["char_rects"] = char_truth
            offset += 1  # newline between paragraphs
            all_lines.extend(line["text"] for line in para["lines"])
        # Last paragraph does not consume its trailing separator.
        page["text"] = "\n".join(all_lines)
        page["utf16Length"] = utf16_len(page["text"])
        if offset - 1 != page["utf16Length"]:
            raise AssertionError("page text offset accounting mismatch")


def _draw_pdf(pages: list[dict], pdf_path: Path, font: str) -> None:
    pdf_path.parent.mkdir(parents=True, exist_ok=True)
    c = canvas.Canvas(str(pdf_path), pagesize=(PAGE_W, PAGE_H), pageCompression=1)
    c.setTitle("RD01 reading fixture")
    c.setAuthor("FuXuan RD01 self-written fixture")
    c.setSubject("Two-page selectable-text fixture with a repeated sentence")
    for page in pages:
        c.setFillColorRGB(0.05, 0.05, 0.05)
        for para in page["paragraphs"]:
            c.setFont(font, para["fontSize"])
            for line in para["lines"]:
                c.drawString(para["x"], line["baseline_pdf"], line["text"])
        c.showPage()
    c.save()


def _public_paragraph(para: dict) -> dict:
    return {
        "id": para["id"],
        "role": para["role"],
        "column": para["column"],
        "start": para["start"],
        "end": para["end"],
        "quote": para["quote"],
        "rects": para["rects"],
        "lines": para["lines_truth"],
        "charRects": para["char_rects"],
        "sourceText": para["text"],
    }


def _anchor(page_no: int, para: dict) -> dict:
    return {
        "docId": DOC_ID,
        "revision": REVISION,
        "page": page_no,
        "start": para["start"],
        "end": para["end"],
        "quote": para["quote"],
    }


def _build_truth(pages: list[dict], font_path: str) -> dict:
    public_pages = []
    para_index: dict[str, tuple[int, dict]] = {}
    for page in pages:
        paragraphs = []
        for para in page["paragraphs"]:
            public = _public_paragraph(para)
            paragraphs.append(public)
            para_index[para["id"]] = (page["page"], public)
        public_pages.append(
            {
                "page": page["page"],
                "width": page["width"],
                "height": page["height"],
                "layout": page["layout"],
                "columns": page["columns"],
                "text": page["text"],
                "utf16Length": page["utf16Length"],
                "paragraphs": paragraphs,
            }
        )

    occurrences = []
    for page_no in (1, 2):
        page = pages[page_no - 1]
        count = page["text"].count(REPEATED_SENTENCE)
        if count != 1:
            raise AssertionError(f"repeated sentence must occur once on page {page_no}, found {count}")
        start = page["text"].index(REPEATED_SENTENCE)
        end = start + utf16_len(REPEATED_SENTENCE)
        pid = "p1-s" if page_no == 1 else "p2-target"
        para = page["paragraphs"][[p["id"] for p in page["paragraphs"]].index(pid)]
        if para["start"] != start or para["end"] != end or para["quote"] != REPEATED_SENTENCE:
            raise AssertionError(f"repeated sentence paragraph mismatch on page {page_no}")
        occurrences.append(
            {
                "ordinal": page_no,
                "paragraphId": pid,
                "anchor": _anchor(page_no, para),
                "rects": para["rects"],
                "charRects": para["char_rects"],
            }
        )
    total = sum(p["text"].count(REPEATED_SENTENCE) for p in pages)
    if total != 2:
        raise AssertionError(f"expected exactly two occurrences in document, found {total}")

    target_para = para_index["p2-target"][1]
    target = {
        "ordinal": 2,
        "paragraphId": "p2-target",
        "anchor": _anchor(2, target_para),
        "rects": target_para["rects"],
        "charRects": target_para["charRects"],
        "uniqueness": {
            "documentOccurrences": 2,
            "page2Occurrences": 1,
            "sameQuoteOnPage1": True,
            "resolvedBy": "page + UTF-16 [start,end) from the page text layer; no global string search",
        },
    }

    p1_col = para_index["p1-r-rule"][1]
    p1_cross = para_index["p1-cross"][1]
    p2_target = para_index["p2-target"][1]
    p1_s = para_index["p1-s"][1]

    cases = [
        {
            "id": "page-turn",
            "name": "翻页",
            "description": "同一句在第 1 页与第 2 页各出现一次；翻到第 2 页后选择第二处，锚点必须落在第 2 页。",
            "steps": [
                {"op": "select", "page": 1, "paragraphId": "p1-s", "range": [p1_s["start"], p1_s["end"]]},
                {"op": "turn_page", "from": 1, "to": 2},
                {"op": "select", "page": 2, "paragraphId": "p2-target", "range": [p2_target["start"], p2_target["end"]]},
            ],
            "expected": {
                "activeAnchor": _anchor(2, p2_target),
                "activePage": 2,
                "rects": p2_target["rects"],
                "assertions": [
                    "page1 anchor is not reused on page 2",
                    "page2 anchor quote equals page1 anchor quote",
                    "activeAnchor equals the second occurrence anchor",
                ],
            },
        },
        {
            "id": "two-column",
            "name": "双栏",
            "description": "第 1 页为左右双栏；选择右栏单行段落，锚点 quote 与矩形都应落在右栏 x 区间。",
            "steps": [
                {"op": "select", "page": 1, "paragraphId": "p1-r-rule", "range": [p1_col["start"], p1_col["end"]]},
            ],
            "expected": {
                "activeAnchor": _anchor(1, p1_col),
                "column": "right",
                "rects": p1_col["rects"],
                "assertions": [
                    "every rect x >= right column x (315)",
                    "every rect right edge <= page width - 50",
                    "selection is after all left-column text in page text order",
                ],
            },
        },
        {
            "id": "cross-line",
            "name": "跨行",
            "description": "选择第 1 页左栏跨三行的完整段落；quote 保留页文本层换行，rects 每行一个。",
            "steps": [
                {"op": "select", "page": 1, "paragraphId": "p1-cross", "range": [p1_cross["start"], p1_cross["end"]]},
            ],
            "expected": {
                "activeAnchor": _anchor(1, p1_cross),
                "rects": p1_cross["rects"],
                "lineCount": len(p1_cross["rects"]),
                "assertions": [
                    "quote contains page-text line separator \\n",
                    "rects length equals number of laid-out lines (>= 2)",
                    "rects have strictly increasing y",
                ],
            },
        },
        {
            "id": "cancel-selection",
            "name": "取消选择",
            "description": "选中第 2 页目标句后取消选择；活动锚点与指向目标都必须清空，不得保留旧选区。",
            "steps": [
                {"op": "select", "page": 2, "paragraphId": "p2-target", "range": [p2_target["start"], p2_target["end"]]},
                {"op": "cancel_selection"},
            ],
            "expected": {
                "before": {"activeAnchor": _anchor(2, p2_target)},
                "activeAnchor": None,
                "target": None,
                "assertions": [
                    "cancel clears the active anchor synchronously",
                    "no ask/target request is emitted after cancel",
                ],
            },
        },
    ]

    return {
        "schema": SCHEMA,
        "docId": DOC_ID,
        "revision": REVISION,
        "pdf": PDF_NAME,
        "pageCount": 2,
        "pageSize": {"width": PAGE_W, "height": PAGE_H, "unit": "pt"},
        "coordinateSpace": {
            "units": "pt at scale 1 (CSS client coordinates once rendered 1:1)",
            "origin": "top-left of each page",
            "xAxis": "right",
            "yAxis": "down",
            "rect": "{x,y,width,height}; x/y is the top-left corner",
            "note": "Rects are font-metric advance boxes (baseline ascent to descent). Use Viewport projection for physical screen points: origin + css * scale, scale applied once.",
        },
        "textModel": {
            "encoding": "UTF-16 code units",
            "range": "half-open [start,end) into pages[i].text",
            "lineSeparator": "\n",
            "note": "pages[i].text is laid-out lines in PDF content-stream order joined by \\n; no trailing newline. All fixture characters are BMP, so one Python char == one UTF-16 code unit.",
        },
        "font": {"embeddedSubset": True, "sourcePathForBuild": font_path},
        "repeated": {
            "quote": REPEATED_SENTENCE,
            "occurrences": occurrences,
            "target": target,
        },
        "occurrences": [item["anchor"] for item in occurrences],
        "target": target,
        "pages": public_pages,
        "cases": cases,
    }


def generate(out_dir: Path, font_path: str | None = None) -> tuple[Path, Path, dict]:
    font, resolved_font_path = _find_font(font_path)
    pages, _ = _build_layout(font)
    _assign_offsets(pages)
    pdf_path = out_dir / PDF_NAME
    truth_path = out_dir / TRUTH_NAME
    _draw_pdf(pages, pdf_path, font)
    truth = _build_truth(pages, resolved_font_path)
    truth_path.write_text(json.dumps(truth, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return pdf_path, truth_path, truth


def _default_out() -> Path:
    stamp = _dt.date.today().strftime("%Y%m%d")
    return Path(r"E:\FuXuanLab\scratch") / f"{stamp}-rd01-fixture" / "out"


def main() -> int:
    parser = argparse.ArgumentParser(description="Generate the RD01 two-page reading fixture PDF and truth.json")
    parser.add_argument("--out", type=Path, default=_default_out(),
                        help="output directory (default: E:\\FuXuanLab\\scratch\\<YYYYMMDD>-rd01-fixture\\out)")
    parser.add_argument("--font", default=None, help="optional path to a CJK .ttf/.ttc font")
    args = parser.parse_args()
    out_dir = args.out.resolve()
    pdf_path, truth_path, truth = generate(out_dir, args.font)
    print(f"PDF:   {pdf_path}")
    print(f"TRUTH: {truth_path}")
    print(f"PAGES: {truth['pageCount']}")
    print(f"TARGET: page={truth['target']['anchor']['page']} "
          f"start={truth['target']['anchor']['start']} end={truth['target']['anchor']['end']} "
          f"quote={truth['target']['anchor']['quote']}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
