#!/usr/bin/env python3
"""Self-test for the RD01 reading fixture.

Runs generate.py into an isolated directory under E:\\FuXuanLab\\scratch, then
checks the produced PDF and truth.json independently with PyMuPDF text/span
extraction and asserts the four reproducible cases.

Usage:
    python -B scripts/test/reading/fixture/selftest.py
"""

from __future__ import annotations

import argparse
import datetime as _dt
import hashlib
import json
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
GENERATE = HERE / "generate.py"
EXPECTED_CASE_IDS = ["page-turn", "two-column", "cross-line", "cancel-selection"]


def _rect_close(a: dict, b: tuple[float, float, float, float], tol: float = 0.15) -> bool:
    x0, y0, x1, y1 = b
    return (
        abs(a["x"] - x0) <= tol
        and abs(a["y"] - y0) <= tol
        and abs((a["x"] + a["width"]) - x1) <= tol
        and abs((a["y"] + a["height"]) - y1) <= tol
    )


def _load_pymupdf():
    try:
        import pymupdf  # type: ignore
        return pymupdf
    except ImportError:
        import fitz  # type: ignore
        return fitz


def check(out_dir: Path) -> list[str]:
    results: list[str] = []

    def ok(label: str, detail: str = "") -> None:
        results.append(f"PASS {label}" + (f" — {detail}" if detail else ""))

    truth = json.loads((out_dir / "truth.json").read_text(encoding="utf-8"))
    pdf_path = out_dir / truth["pdf"]
    assert pdf_path.is_file() and pdf_path.stat().st_size > 1000

    # 1. Text model and anchor contract ------------------------------------
    assert truth["schema"] == "rd01-reading-fixture-truth/v1"
    assert truth["pageCount"] == 2 and len(truth["pages"]) == 2
    doc_id = truth["docId"]
    revision = truth["revision"]
    assert doc_id and "/" not in doc_id and "\\" not in doc_id and ":" not in doc_id
    assert revision.isdigit() and int(revision) > 0
    for page in truth["pages"]:
        text = page["text"]
        assert len(text) == page["utf16Length"], "fixture must remain BMP-only"
        assert not text.endswith("\n") and "\r" not in text
        for para in page["paragraphs"]:
            assert text[para["start"]:para["end"]] == para["quote"], para["id"]
            assert para["quote"].replace("\n", "") == para["sourceText"]
            assert para["start"] < para["end"]
            assert len(para["rects"]) == len(para["lines"])
            assert len(para["charRects"]) == sum(len(line["quote"]) for line in para["lines"])
            for line in para["lines"]:
                assert text[line["start"]:line["end"]] == line["quote"], para["id"]
            for cr in para["charRects"]:
                assert text[cr["offset"]] == cr["char"], (para["id"], cr["offset"])
                r = cr["rect"]
                assert 0 <= r["x"] < page["width"] and 0 <= r["y"] < page["height"]
                assert r["width"] > 0 and r["height"] > 0
            for r in para["rects"]:
                assert 0 <= r["x"] and r["x"] + r["width"] <= page["width"] + 0.01
                assert 0 <= r["y"] and r["y"] + r["height"] <= page["height"] + 0.01
    ok("anchor/text contract", "BMP UTF-16 half-open offsets, page text slices match every paragraph/line")

    # 2. Repeated sentence: verbatim twice, target unique on page 2 -------
    quote = truth["repeated"]["quote"]
    occurrences = truth["occurrences"]
    assert len(occurrences) == 2
    assert truth["pages"][0]["text"].count(quote) == 1
    assert truth["pages"][1]["text"].count(quote) == 1
    assert sum(p["text"].count(quote) for p in truth["pages"]) == 2
    assert occurrences[0]["quote"] == occurrences[1]["quote"] == quote
    assert occurrences[0]["page"] == 1 and occurrences[1]["page"] == 2
    assert occurrences[0]["start"] != occurrences[1]["start"] or occurrences[0]["page"] != occurrences[1]["page"]
    target = truth["target"]
    assert target["anchor"] == occurrences[1]
    assert target["paragraphId"] == "p2-target"
    assert target["anchor"]["page"] == 2 and target["anchor"]["quote"] == quote
    assert target["anchor"]["start"] == truth["pages"][1]["text"].index(quote)
    assert target["anchor"]["end"] == target["anchor"]["start"] + len(quote)
    assert len(target["rects"]) >= 1 and len(target["charRects"]) == len(quote)
    p1_context = truth["pages"][0]["text"]
    p2_context = truth["pages"][1]["text"]
    assert p1_context[:target["anchor"]["start"]].find(quote) == -1
    # Page 2 context before/after the sentence differs from page 1.
    p1_para = next(p for p in truth["pages"][0]["paragraphs"] if p["id"] == "p1-s")
    p2_para = next(p for p in truth["pages"][1]["paragraphs"] if p["id"] == "p2-target")
    p1_prev = truth["pages"][0]["text"][:p1_para["start"]]
    p2_prev = p2_context[:p2_para["start"]]
    p1_next = truth["pages"][0]["text"][p1_para["end"] + 1:]
    p2_next = p2_context[p2_para["end"] + 1:]
    assert p1_prev != p2_prev and p1_next != p2_next
    assert quote not in p2_next
    ok("两处逐字相同", f"quote={quote!r}; page1=[{occurrences[0]['start']},{occurrences[0]['end']}), page2=[{occurrences[1]['start']},{occurrences[1]['end']})")
    ok("选第二处时真值唯一", f"target page=2 start={target['anchor']['start']} end={target['anchor']['end']} rects={target['rects']}")

    # 3. Real PDF: 2 pages, selectable text, no images, spans match rects --
    fitz = _load_pymupdf()
    pdf = fitz.open(pdf_path)
    assert pdf.page_count == 2
    for page_truth in truth["pages"]:
        pno = page_truth["page"] - 1
        pdf_page = pdf[pno]
        assert len(pdf_page.get_images(full=True)) == 0, "text must not be an image"
        assert abs(pdf_page.rect.width - page_truth["width"]) < 0.01
        assert abs(pdf_page.rect.height - page_truth["height"]) < 0.01
        extracted = pdf_page.get_text("text").rstrip("\n")
        assert extracted == page_truth["text"], f"page {pno + 1} extracted text mismatch"
        spans = []
        for block in pdf_page.get_text("dict")["blocks"]:
            for line in block.get("lines", []):
                for span in line["spans"]:
                    spans.append(span)
        truth_lines = [line for para in page_truth["paragraphs"] for line in para["lines"]]
        assert len(spans) == len(truth_lines), f"page {pno + 1} span count mismatch"
        for span, line in zip(spans, truth_lines):
            assert span["text"] == line["quote"], (span["text"], line["quote"])
            assert _rect_close(line["rect"], tuple(span["bbox"])), (line["quote"], line["rect"], span["bbox"])
    pdf.close()
    ok("PDF 可复制文字层", "2 pages, 0 images, extracted text equals truth pages[i].text line-for-line")
    ok("PDF span 矩形对齐", "every PyMuPDF span bbox matches truth line rect within 0.15pt")

    # 4. Four reproducible cases ------------------------------------------
    cases = truth["cases"]
    assert [c["id"] for c in cases] == EXPECTED_CASE_IDS
    by_id = {c["id"]: c for c in cases}

    c = by_id["page-turn"]
    assert c["expected"]["activeAnchor"] == target["anchor"]
    assert c["expected"]["activePage"] == 2
    assert c["steps"][0]["page"] == 1 and c["steps"][1] == {"op": "turn_page", "from": 1, "to": 2}
    assert occurrences[0]["page"] == 1 and occurrences[1]["page"] == 2
    ok("案例·翻页", "page 1 repeated sentence -> turn to page 2 -> active anchor is page 2 target")

    c = by_id["two-column"]
    right_x = next(col["x"] for col in truth["pages"][0]["columns"] if col["id"] == "right")
    col_para = next(p for p in truth["pages"][0]["paragraphs"] if p["id"] == "p1-r-rule")
    assert col_para["column"] == "right"
    assert all(r["x"] >= right_x for r in col_para["rects"])
    assert all(r["x"] + r["width"] <= truth["pageSize"]["width"] - 50 + 0.01 for r in col_para["rects"])
    left_max_end = max(p["end"] for p in truth["pages"][0]["paragraphs"] if p["column"] == "left")
    assert col_para["start"] > left_max_end
    assert c["expected"]["activeAnchor"]["start"] == col_para["start"]
    ok("案例·双栏", f"right-column paragraph x={col_para['rects'][0]['x']} >= {right_x}, text offset after all left-column text")

    c = by_id["cross-line"]
    cross = next(p for p in truth["pages"][0]["paragraphs"] if p["id"] == "p1-cross")
    assert len(cross["rects"]) >= 2 and len(cross["rects"]) == c["expected"]["lineCount"]
    assert "\n" in cross["quote"]
    ys = [r["y"] for r in cross["rects"]]
    assert all(b > a for a, b in zip(ys, ys[1:]))
    assert c["expected"]["activeAnchor"]["quote"] == cross["quote"]
    ok("案例·跨行", f"{len(cross['rects'])} line rects, y={ys}, quote keeps \\n")

    c = by_id["cancel-selection"]
    assert c["steps"][-1] == {"op": "cancel_selection"}
    assert c["expected"]["activeAnchor"] is None and c["expected"]["target"] is None
    assert c["expected"]["before"]["activeAnchor"] == target["anchor"]
    ok("案例·取消选择", "select page 2 target then cancel -> activeAnchor=null, target=null")

    return results


def main() -> int:
    parser = argparse.ArgumentParser(description="Verify the RD01 reading fixture in an isolated scratch directory")
    parser.add_argument("--scratch", type=Path,
                        default=Path(r"E:\FuXuanLab\scratch") / f"{_dt.date.today().strftime('%Y%m%d')}-rd01-fixture",
                        help="scratch root for isolated output")
    args = parser.parse_args()
    scratch = args.scratch.resolve()
    scratch.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="selftest-", dir=scratch))
    try:
        subprocess.run([sys.executable, "-B", str(GENERATE), "--out", str(work)], check=True,
                       stdout=subprocess.DEVNULL)
        results = check(work)
        pdf_path = work / "rd01_fixture.pdf"
        truth_path = work / "truth.json"
        print(f"generated: {pdf_path.name} sha256={hashlib.sha256(pdf_path.read_bytes()).hexdigest()[:16]}")
        print(f"generated: {truth_path.name} sha256={hashlib.sha256(truth_path.read_bytes()).hexdigest()[:16]}")
        for line in results:
            print(line)
        print(f"ALL PASS ({len(results)} checks)")
        return 0
    finally:
        shutil.rmtree(work, ignore_errors=True)


if __name__ == "__main__":
    raise SystemExit(main())
