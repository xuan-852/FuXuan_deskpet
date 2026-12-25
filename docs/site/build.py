"""Build the FuXuan Project Site (Project FuXuan v3).

Usage:
  python docs/site/build.py --mode dev      # -> docs/site/dist/index.html
  python docs/site/build.py --mode release  # -> docs/site/dist/manual.html
  python docs/site/build.py --mode all      # -> build both editions
  python docs/site/build.py --external-assets  # keep ../assets/ relative URLs
"""
import argparse
import base64
import io
import json
import re
from datetime import datetime
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parent.parent
DATA = HERE / "data"
SRC = HERE / "src"
ASSETS = HERE / "assets"
DIST = HERE / "dist"
VISIONS = HERE / "visions"
JOURNAL_DIR = Path(r"E:\FuXuanLab\scratch\20261220-journal")


def extract_html_title(path: Path) -> str:
    try:
        head = path.read_text(encoding="utf-8-sig", errors="replace")[:8192]
        m = re.search(r"<title[^>]*>(.*?)</title>", head, re.S | re.I)
        if m:
            t = re.sub(r"\s+", " ", m.group(1)).strip()
            if t:
                return t
    except OSError:
        pass
    return path.stem


def format_mtime(path: Path) -> str:
    try:
        return datetime.fromtimestamp(path.stat().st_mtime).strftime("%Y-%m-%d %H:%M")
    except OSError:
        return ""


def parse_vision_md(path: Path, idx: int) -> dict:
    raw = path.read_text(encoding="utf-8-sig", errors="replace")
    meta: dict[str, str] = {}
    body = raw
    # A pasted answer may omit its closing header delimiter. Never consume
    # a chapter as metadata just because it ends at the next horizontal rule.
    lines = raw.strip().splitlines()
    if lines and lines[0].strip() == "---":
        pos = 1
        while pos < len(lines):
            m = re.fullmatch(r"(title|model|summary):\s*(.*)", lines[pos], re.I)
            if not m:
                break
            meta[m[1].lower()] = m[2].strip()
            pos += 1
        if meta:
            if pos < len(lines) and lines[pos].strip() == "---":
                pos += 1
            body = "\n".join(lines[pos:])

    cleaned = re.sub(r"<!--.*?-->", "", body, flags=re.S).strip()
    # Strip leading tool-call trace lines (e.g. "Analyzed ...", "Ran ...", "Used MCP tool: ...")
    # for clean web presentation while keeping original .md files untouched on disk.
    trace_pat = re.compile(r"^(?:Analyzed|Ran|Used MCP tool:|Created|Edited|Searched|Read)\s+.+$")
    display_lines = cleaned.splitlines()
    while display_lines and (not display_lines[0].strip() or trace_pat.match(display_lines[0].strip())):
        display_lines.pop(0)
    display_body = "\n".join(display_lines).strip() or cleaned

    is_empty = len(cleaned) == 0
    if not is_empty and not meta.get("title"):
        first_h = re.search(r"^#{1,3}\s+(.+)$", display_body, re.M)
        if first_h:
            meta["title"] = first_h.group(1).strip()[:48]

    summary = meta.get("summary", "").strip()
    if not summary or trace_pat.match(summary):
        first_para = ""
        for blk in re.split(r"\r?\n\s*\r?\n", display_body):
            b = blk.strip()
            if not b or b.startswith(("#", "---", "|", "```")):
                continue
            plain = re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", b)
            plain = re.sub(r"[#>*`_]+", "", plain)
            plain = re.sub(r"\s+", " ", plain).strip()
            if len(plain) >= 12:
                first_para = plain
                break
        summary = (first_para[:128] + ("…" if len(first_para) > 128 else "")) if first_para else ""

    return {
        "id": path.stem,
        "slot": f"设想 {idx:02d}",
        "title": meta.get("title") or f"AI 设想 {idx}",
        "model": meta.get("model") or "待填写",
        "summary": summary or "尚未粘贴内容",
        "body": display_body,
        "charCount": len(display_body),
        "isEmpty": is_empty,
        "fileName": path.name,
        "relPath": f"docs/site/visions/{path.name}",
        "absPath": str(path),
        "updatedAt": format_mtime(path),
    }


def load_visions_synthesis() -> dict:
    fp = DATA / "visions_synthesis.json"
    if not fp.exists():
        return {}
    try:
        return json.loads(fp.read_text(encoding="utf-8-sig"))
    except (OSError, json.JSONDecodeError):
        return {}


def collect_visions() -> list[dict]:
    if not VISIONS.exists():
        return []
    files = sorted(p for p in VISIONS.glob("*.md") if p.is_file())
    return [parse_vision_md(p, i + 1) for i, p in enumerate(files)]


def _entry(
    page_id: str,
    group: str,
    group_label: str,
    title: str,
    url: str,
    source_label: str,
    path: Path,
    note: str = "",
) -> dict:
    try:
        size_kb = round(path.stat().st_size / 1024, 1)
    except OSError:
        size_kb = 0.0
    return {
        "id": page_id,
        "group": group,
        "groupLabel": group_label,
        "title": title,
        "url": url,
        "sourceLabel": source_label,
        "fileName": path.name,
        "updatedAt": format_mtime(path),
        "sizeKb": size_kb,
        "note": note,
    }


def collect_journal_pages() -> list[dict]:
    """Converge FX Journey & branch HTML pages into docs/site/dist without copying big media."""
    pages: list[dict] = []

    # 1. FX Journey (E:\FuXuanLab\scratch\20261220-journal)
    if JOURNAL_DIR.exists():
        priority = [
            "index.html",
            "acceptance.html",
            "fx_journal.html",
            "2026-12-21-life-and-work.html",
            "2026-12-20-autonomy.html",
            "2026-12-20-m22.html",
            "reading-speed.html",
        ]
        all_html = {p.name: p for p in JOURNAL_DIR.glob("*.html") if p.is_file()}
        ordered_names = [n for n in priority if n in all_html]
        reading_names = sorted((n for n in all_html if n.startswith("reading-") and n not in ordered_names), reverse=True)
        rest_names = sorted(n for n in all_html if n not in ordered_names and n not in reading_names)
        custom_titles = {
            "index.html": "FX Journey · 研发纪要总览",
            "acceptance.html": "项目验收 · 符玄与我共读",
            "fx_journal.html": "FX Journal · 完整纪要页",
        }
        for name in ordered_names + reading_names + rest_names:
            p = all_html[name]
            title = custom_titles.get(name) or extract_html_title(p)
            note = "原位置内嵌（保留同目录视频/截图引用，不复制大文件进主仓）"
            pages.append(
                _entry(
                    page_id=f"fx-{p.stem}",
                    group="fx-journey",
                    group_label="FX Journey",
                    title=title,
                    url=p.as_uri(),
                    source_label=str(p),
                    path=p,
                    note=note,
                )
            )

    # 2. Reading board (scripts/docs/reading_board.html)
    rb = REPO / "scripts" / "docs" / "reading_board.html"
    if rb.exists():
        pages.append(
            _entry(
                page_id="reading-board",
                group="board",
                group_label="验收板",
                title=f"共读验收板 · {extract_html_title(rb)}",
                url="../../../scripts/docs/reading_board.html",
                source_label="scripts/docs/reading_board.html",
                path=rb,
                note="仓内验收看板源码页",
            )
        )

    # 3. Decision standalone HTML pages (docs/decisions/*.html)
    dec_dir = REPO / "docs" / "decisions"
    if dec_dir.exists():
        for p in sorted(dec_dir.glob("*.html"), reverse=True):
            if not p.is_file():
                continue
            pages.append(
                _entry(
                    page_id=f"dec-{p.stem}",
                    group="decisions",
                    group_label="决策专题",
                    title=extract_html_title(p),
                    url=f"../../decisions/{p.name}",
                    source_label=f"docs/decisions/{p.name}",
                    path=p,
                    note="决策专题归档 HTML",
                )
            )

    # 4. Daily review HTML pages (scripts/daily/*.html)
    daily_dir = REPO / "scripts" / "daily"
    if daily_dir.exists():
        for p in sorted(daily_dir.glob("*.html"), key=lambda x: x.stat().st_mtime, reverse=True):
            if not p.is_file():
                continue
            pages.append(
                _entry(
                    page_id=f"daily-{p.stem}",
                    group="daily",
                    group_label="日常对照",
                    title=extract_html_title(p),
                    url=f"../../../scripts/daily/{p.name}",
                    source_label=f"scripts/daily/{p.name}",
                    path=p,
                    note="分支实机对照 / 评审 HTML",
                )
            )

    return pages


def encode_inline_assets(site: dict) -> dict:
    """Embed compressed idea artwork and lossless pixel emblem as data URIs."""
    names = ["pixel_fuxuan.png"]
    for idea in site.get("ideas", []):
        img = idea.get("image")
        if img and img not in names:
            names.append(img)

    try:
        from PIL import Image
        has_pil = True
    except ImportError:
        has_pil = False

    out = {}
    for name in names:
        fp = ASSETS / name
        if not fp.exists():
            continue
        if name.endswith(".png"):
            raw = fp.read_bytes()
            out[name] = "data:image/png;base64," + base64.b64encode(raw).decode("ascii")
        elif has_pil:
            with Image.open(fp) as im:
                im = im.convert("RGB")
                if im.width > 1152:
                    nh = round(im.height * 1152 / im.width)
                    im = im.resize((1152, nh), Image.Resampling.LANCZOS)
                buf = io.BytesIO()
                im.save(buf, format="JPEG", quality=80, optimize=True, progressive=True)
                out[name] = "data:image/jpeg;base64," + base64.b64encode(buf.getvalue()).decode("ascii")
        else:
            raw = fp.read_bytes()
            out[name] = "data:image/jpeg;base64," + base64.b64encode(raw).decode("ascii")
    return out


def filter_library(library: dict, mode: str) -> dict:
    if mode != "release":
        return library
    shelves = [s for s in library.get("shelves", []) if s.get("audience", "all") != "dev"]
    allowed = {s["id"] for s in shelves}
    books = []
    for b in library.get("books", []):
        if b.get("audience", "all") == "dev" or b.get("shelf") not in allowed:
            continue
        clean = dict(b)
        clean.pop("devNotes", None)
        pages = []
        for p in b.get("pages", []):
            cp = dict(p)
            if "links" in cp:
                cp["links"] = [lk for lk in cp["links"] if lk.get("audience", "all") != "dev"]
            pages.append(cp)
        clean["pages"] = pages
        books.append(clean)
    return dict(library, shelves=shelves, books=books)


def filter_site(site: dict, mode: str) -> dict:
    if mode != "release":
        return site
    clean = dict(site)
    clean["benchmarks"] = []
    clean["milestones"] = []
    clean["decisions"] = []

    # Strip internal dev-only commentary from ideas in release build
    rel_ideas = []
    for x in site.get("ideas", []):
        cx = {
            "id": x["id"],
            "title": x["title"],
            "stage": x.get("releaseStage") or x.get("stage", ""),
            "image": x["image"],
            "focusPos": x.get("focusPos", "center center"),
            "why": x.get("releaseWhy") or x.get("why", ""),
            "effect": x.get("releaseEffect") or x.get("effect", ""),
        }
        rel_ideas.append(cx)
    clean["ideas"] = rel_ideas

    # Apply release-friendly overrides cleanly inside tree payload (no leaked git hashes!)
    tree = dict(site.get("tree", {}))
    tree["stages"] = [
        dict(s, date=s.get("releaseDate") or s.get("date", ""))
        for s in tree.get("stages", [])
    ]
    tree["nodes"] = [
        {
            "id": n["id"],
            "x": n["x"],
            "y": n["y"],
            "glyph": n.get("glyph", ""),
            "label": n.get("releaseLabel") or n["label"],
            "sub": n.get("releaseSub") or n.get("sub", ""),
            "kind": n.get("kind", "live"),
            "status": n.get("releaseStatus") or n.get("status", ""),
            "bookId": n.get("bookId"),
            "desc": n.get("releaseDesc") or n.get("desc", ""),
            "metrics": n.get("releaseMetrics") or n.get("metrics", []),
        }
        for n in tree.get("nodes", [])
    ]
    tree["children"] = [
        {
            "id": c["id"],
            "parent": c["parent"],
            "dx": c["dx"],
            "dy": c["dy"],
            "glyph": c.get("glyph", ""),
            "label": c.get("releaseLabel") or c["label"],
            "desc": c.get("releaseDesc") or c.get("desc", ""),
        }
        for c in tree.get("children", [])
    ]
    clean["tree"] = tree
    return clean


def build(mode: str, inline: bool = True, *, quiet=False, board=None) -> Path:
    if mode == "dev" and board is None:
        if __package__:
            from . import workshop
        else:
            import workshop
        with workshop.writer(workshop.LEDGER):
            return build(mode, inline, quiet=quiet, board=workshop.current())
    site = json.loads((DATA / "site_data.json").read_text(encoding="utf-8-sig"))
    library = json.loads((DATA / "library.json").read_text(encoding="utf-8-sig"))
    template = (SRC / "template.html").read_text(encoding="utf-8")
    css = (SRC / "styles.css").read_text(encoding="utf-8")
    js = "\n\n".join(
        (SRC / name).read_text(encoding="utf-8")
        for name in ("particles.js", "sandbox.js", "tree.js", "library.js", "app.js")
    )

    payload = {
        "mode": mode,
        "assetBase": "../assets/",
        "inlineAssets": encode_inline_assets(site) if inline else {},
        "site": filter_site(site, mode),
        "library": filter_library(library, mode),
        "visions": collect_visions() if mode == "dev" else [],
        "visionsSynthesis": load_visions_synthesis() if mode == "dev" else {},
        "journalPages": collect_journal_pages() if mode == "dev" else [],
    }
    if mode == "dev":
        template = template.replace("frame-src 'self' file:;", "frame-src 'self' file:; media-src 'self' file:;")
        payload["workshop"] = board
        payload["h04Brief"] = (HERE.parent / "evidence" / "H04-GOAL.md").read_text(encoding="utf-8")
        payload["h041Brief"] = (HERE.parent / "evidence" / "H04.1-GOAL.md").read_text(encoding="utf-8")
        soul_fp = DATA / "soul_report.json"
        if soul_fp.exists():
            payload["observeReport"] = json.loads(soul_fp.read_text(encoding="utf-8-sig"))
        experiment = DATA / "soul_open.json"
        if experiment.exists():
            payload["openTrial"] = json.loads(experiment.read_text(encoding="utf-8-sig"))
        h06_fp = DATA / "h06_exec_replay.json"
        if h06_fp.exists():
            payload["h06Replay"] = json.loads(h06_fp.read_text(encoding="utf-8-sig"))
        h08_fp = DATA / "h08_stage.json"
        if h08_fp.exists():
            payload["h08Stage"] = json.loads(h08_fp.read_text(encoding="utf-8-sig"))
        css += "\n" + (SRC / "workshop.css").read_text(encoding="utf-8")
        css += "\n" + (SRC / "h08stage.css").read_text(encoding="utf-8")
        js += "\n" + (SRC / "workshop.js").read_text(encoding="utf-8")
        js += "\n" + (SRC / "h08core.js").read_text(encoding="utf-8")
        js += "\n" + (SRC / "h08k3.js").read_text(encoding="utf-8")
        js += "\n" + (SRC / "h08stage.js").read_text(encoding="utf-8")
        payload["h09Worlds"] = json.loads((DATA / "h09_worlds.json").read_text(encoding="utf-8"))
        for name in ("h09.js", "h09view.js"):
            js += "\n" + (SRC / name).read_text(encoding="utf-8")
        css += "\n" + (SRC / "h09.css").read_text(encoding="utf-8")
    else:
        template = re.sub(r"^.*data-workshop-only.*\n", "", template, flags=re.M)
    blob = json.dumps(payload, ensure_ascii=False).replace("<", r"\u003c")

    out = (
        template
        .replace("/* SITE-STYLE */", css)
        .replace("<!--SITE-DATA-->", blob)
        .replace("/* SITE-SCRIPT */", js)
    )
    DIST.mkdir(parents=True, exist_ok=True)
    target = DIST / ("index.html" if mode == "dev" else "manual.html")
    tmp = target.with_suffix(".html.tmp")
    tmp.write_text(out, encoding="utf-8")
    tmp.replace(target)
    size_kb = target.stat().st_size / 1024
    if not quiet:
        print(f"Built {target} [{mode}] ({size_kb:.1f} KiB, inline={inline})")
    return target


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--mode", choices=["dev", "release", "all"], default="all")
    parser.add_argument("--external-assets", action="store_true")
    args = parser.parse_args()
    modes = ["dev", "release"] if args.mode == "all" else [args.mode]
    for m in modes:
        build(m, inline=not args.external_assets)


if __name__ == "__main__":
    main()
