"""Build the local, developer-only co-reading acceptance desk from its Git ledger."""
from __future__ import annotations

import argparse
from datetime import date, datetime
import json
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parents[2]
LEDGER = ROOT / "docs/decisions/2026-12-22-reading-workspace.md"
TEMPLATE = Path(__file__).with_suffix(".html")
JOURNAL = Path(r"E:\FuXuanLab\scratch\20261220-journal")
SITE = ROOT / "docs/site"
MARK = "<!-- fx-reading-board -->"
SLOT = "@@LEDGER@@"
TRANSITIONS = {
    "ready": {"assigned"},
    "assigned": {"submitted"},
    "submitted": {"returned", "accepted"},
    "returned": {"assigned", "submitted"},
    "accepted": set(),
}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def fields(obj, names, where):
    for name in names.split():
        require(isinstance(obj.get(name), str) and obj[name].strip(), f"{where} missing {name}")


def read_ledger(path=LEDGER):
    blocks = re.findall(r"^~~~json\n(.*?)\n~~~$", path.read_text(encoding="utf-8"), re.S | re.M)
    require(len(blocks) == 1, "Expected one ledger")
    return json.loads(blocks[0])


def snapshot(data):
    """Replay append-only events. Nothing in browser storage can open a gate."""
    fields(data, "base updated version mission", "ledger")
    require(re.fullmatch("[0-9a-f]{40}", data["base"]), "Invalid base commit")
    updated = date.fromisoformat(data["updated"])
    require(all(data[k] for k in ("tasks", "contract", "rules", "stages")), "Empty ledger")
    tasks = {}
    paths = []
    for raw in data["tasks"]:
        fields(raw, "id title role scope job api criteria proof", "task")
        key = raw["id"]
        require(key not in tasks and re.fullmatch(r"(RD|IN)\d{2}", key), "Invalid ID " + key)
        require(1 <= raw["stage"] <= len(data["stages"]), key + " bad stage")
        deps = raw["depends"]
        require(isinstance(deps, list) and len(set(deps)) == len(deps), key + " bad dependencies")
        gate = key.startswith("IN")
        if gate:
            require(raw["role"] == "Codex" and deps, key + " missing gate owner or dependencies")
        else:
            path = raw["scope"].casefold()
            require(re.fullmatch(r"(?:[\w.-]+/)+", path) and not {"..", "."}.intersection(path.split("/")),
                    key + " unsafe path")
            require(not any(path.startswith(p) or p.startswith(path) for p in paths), key + " scope overlap")
            paths.append(path)
        tasks[key] = dict(raw, gate=gate, status="ready", owner="Codex" if gate else "", history=[])

    for section in data["contract"]:
        fields(section, "text", "contract")
        require(isinstance(section["forTasks"], list) and set(section["forTasks"]) <= tasks.keys(),
                "Unknown contract recipient")
    done = set()

    def resolve(key, pending):
        require(key in tasks, "Unknown dependency " + key)
        require(key not in pending, "Cycle involving " + key)
        if key not in done:
            for dep in tasks[key]["depends"]:
                resolve(dep, pending | {key})
            done.add(key)

    for key in tasks:
        resolve(key, set())

    def missing(task):
        return [d for d in task["depends"] if tasks[d]["status"] != "accepted"]

    previous = datetime.min
    for e in data["events"]:
        fields(e, "id at status owner note", "event")
        at = datetime.strptime(e["at"], "%Y-%m-%d %H:%M")
        require(previous <= at and at.date() <= updated, "Check event chronology")
        previous = at
        key = e["id"]
        require(key in tasks, "Unknown event " + key)
        task = tasks[key]
        state = e["status"]
        require(not missing(task), key + " dependencies pending")
        require(state in TRANSITIONS[task["status"]], key + " invalid transition " + state)
        if task["gate"]:
            require(e["owner"] == "Codex", key + " reserved for integration")
        if state != "assigned":
            require(task["owner"] == e["owner"], key + " owner mismatch")
        if state in {"submitted", "accepted"}:
            fields(e, "ref evidence", key)
        if state in {"accepted", "returned"}:
            require(e.get("reviewer") == "Codex", key + " needs independent review")
        if state == "accepted":
            require(task["history"][-1]["ref"] == e["ref"], key + " revision changed")
            if task["gate"]:
                fields(e, "recording", key)
            if key == "IN03":
                fields(e, "trial fallback", key)
        task["history"].append(e)
        task.update(owner=e["owner"], status=state)
    for task in tasks.values():
        task["missing"] = missing(task)
        if task["missing"]:
            task["status"] = "blocked"
    return {**data, "tasks": list(tasks.values()), "events": None}


def render(data):
    template = TEMPLATE.read_text(encoding="utf-8")
    require(template.count(SLOT) == 1 and MARK in template, "Invalid board template")
    blob = json.dumps(snapshot(data), ensure_ascii=False, separators=(",", ":")).replace("<", r"\u003c")
    reports = [("reading-07-review.html", "掌中光尘"), ("reading-06-review.html", "星图实机"),
               ("reading-05-review.html", "指向盲评"), ("reading-04-review.html", "原生复验"), ("reading-speed.html", "本机测速"),
               ("reading-03-review.html", "三轮联调"),
               ("reading-02-review.html", "二轮复测"), ("reading-01-review.html", "首轮实测")]
    link = "".join(f'<a href="{name}">{label} ↗</a>' for name, label in reports
                   if name == "reading-07-review.html" or (JOURNAL / name).is_file())
    return template.replace("<!--LOCAL-REVIEW-->", link).replace(SLOT, blob)


def link_changes(builder, template_file, dest, tag, label, extra):
    """Keep host sites independently buildable even after a branch switch."""
    source = builder.read_text(encoding="utf-8")
    template = template_file.read_text(encoding="utf-8")
    target = builder.parent / ("index.html" if builder.name == "build_journal.py" else "dist/index.html")
    html = target.read_text(encoding="utf-8")
    anchor = f'<a href="{dest}" {extra}>{label} ↗</a>'
    require(html.count(tag) == template.count(tag) == 1, f"Check navigation in {template_file}")
    base = "HERE" if builder.name == "build_journal.py" else "SRC"
    line = f'    template = ({base} / "{template_file.name}").read_text(encoding="utf-8")\n'
    require(source.count(line) == 1, f"Check renderer in {builder}")
    insert = anchor + "\n      " + tag
    hook = ('    # FX reading desk (dev only)\n'
            '    if mode == "dev":\n'
            f'        template = template.replace({tag!r}, {insert!r}, 1)\n')
    if base == "HERE":
        old = "if(a.dataset.group==='review'||a.dataset.group==='notes')"
        new = old.replace("if(", "if(a.hasAttribute('data-reading-desk')||")
        require(template.count(old) == 1, "Check journal distribution preview")
        hook += f"        template = template.replace({old!r}, {new!r}, 1)\n"
        html = html.replace(old, new, 1)
    if "# FX reading desk" in source:
        require(hook in source, f"Existing link changed in {builder}")
    else:
        source = source.replace(line, line + hook)
    if " data-reading-desk>" in html:
        require(html.count(anchor) == 1, f"Existing link changed in {target}")
    else:
        html = html.replace(tag, insert, 1)
    return {builder: source, target: html}


def install(page, journal=JOURNAL, site=SITE):
    board = journal / "acceptance.html"
    require(not board.exists() or MARK in board.read_text(encoding="utf-8"), "Unrelated acceptance.html")
    plan = {board: page}
    craft = journal / "reading-07-review.html"
    require(not craft.exists() or "SC02　/　光尘构物" in craft.read_text(encoding="utf-8"),
            "Unrelated reading-07-review.html")
    plan[craft] = (LEDGER.parent / "2026-12-23-lightcraft.html").read_text(encoding="utf-8")
    plan.update(link_changes(journal / "build_journal.py", journal / "fx_journal.html",
                             board.name, '<a href="#watch" data-group="review">', "项目验收",
                             'data-group="acceptance" data-reading-desk'))
    if (site / "build.py").is_file():
        plan.update(link_changes(site / "build.py", site / "src/template.html",
                                 board.as_uri(), '<a href="#metrics" data-route="metrics"', "验收",
                                 'data-dev="1" data-reading-desk'))
    for path, content in plan.items():
        old = path.read_bytes() if path.exists() else b""
        if b"\r\n" in old:
            content = content.replace("\n", "\r\n")
        new = content.encode("utf-8")
        if old != new:
            path.write_bytes(new)
            print("Updated", path)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--install", action="store_true", help="Refresh the shared local page and dev links")
    args = cli.parse_args()
    data = read_ledger()
    page = render(data)
    print(f"Valid ledger: {len(data['tasks'])} tasks, {len(data['events'])} events")
    if args.install:
        install(page)
