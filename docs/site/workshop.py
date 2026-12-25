"""Local task ledger for the unified site. No polling, remote calls or process launch."""
import argparse
from contextlib import contextmanager
from datetime import datetime
import json
from pathlib import Path
import re
import sys

DATA = Path(__file__).resolve().parent / "data"
LEDGER = DATA / "workshop_events.json"
# Names are advisory identities in one trusted checkout, not authentication.
PEERS = ("RedHarbor", "GreenCastle", "BlueLake", "BlueDog", "PeachRiver")
REVIEWERS = ("BlueLake", "GreenCastle", "BlueDog")
ACTIONS = {
    "claim": (("ready",), "active"),
    "release": (("active", "returned"), "ready"),
    "submit": (("active", "returned"), "submitted"),
    "return": (("submitted",), "returned"),
    "takeover": (("submitted", "returned"), "active"),
    "approve": (("submitted",), "accepted"),
}


def require(ok, why):
    if not ok:
        raise ValueError(why)


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def plan_index(plan):
    items = {}
    for t in plan["tasks"]:
        key = t["id"]
        require(re.fullmatch(r"[A-Z]{1,3}\d{2}", key) and key not in items, f"重复或非法编号 {key}")
        require(all(t[k].strip() for k in ("title", "job", "proof", "check", "role")), f"{key} 缺少任务信息")
        require(t["scope"] and t["read"], f"{key} 缺少路径")
        for path in t["scope"] + t["read"]:
            require(re.fullmatch(r"[\w.-]+(?:/[\w.-]+)+", path) and ".." not in path, f"{key} 越界路径")
        items[key] = dict(t, status="ready", owner="", history=[], routes=[])
    found = set()
    for r in plan["routes"]:
        name = r["source"]
        require(name not in found and r["steps"], "路线为空或来源重复")
        found.add(name)
        for step in r["steps"]:
            require(step["needs"] and step["check"].strip(), "草案缺少前提或判据")
            for k in step["needs"]:
                require(k in items, f"{name} 路线引用未知任务 {k}")
                if name not in items[k]["routes"]:
                    items[k]["routes"].append(name)
    visited = set()

    def visit(k, trail):
        require(k in items and k not in trail, f"缺失或循环依赖 {k}")
        if k in visited:
            return
        require(items[k]["routes"], f"孤立任务 {k}")
        for dep in items[k]["needs"]:
            visit(dep, trail | {k})
        visited.add(k)

    for k in items:
        visit(k, set())
    return items


def blockers(t, items):
    need = [k for k in t["needs"] if items[k]["status"] != "accepted"]
    scope = {s.casefold() for s in t["scope"]}
    busy = [k for k, other in items.items() if other is not t
            and other["status"] in ("active", "returned", "submitted")
            and any(s.casefold() in scope for s in other["scope"])]
    return need, busy


def apply_event(items, e):
    key, action, actor = e["id"], e["action"], e["actor"]
    require(key in items and action in ACTIONS and actor in PEERS, "无效任务、身份或操作")
    t = items[key]
    before, after = ACTIONS[action]
    require(t["status"] in before, f"{key} 当前为 {t['status']}，请刷新工坊")
    require(bool(datetime.fromisoformat(e["at"])), "无效时间")
    if action != "claim":
        require(e.get("note", "").strip(), "请提供 --note 结果或理由")
    if action == "claim":
        need, busy = blockers(t, items)
        require(not need and not busy, f"{key} 前置未过 {need}，范围冲突 {busy}")
    elif action in ("submit", "release"):
        require(actor == t["owner"], "仅当前领取者可提交或退领")
        if action == "submit":
            require(e.get("proof", "").strip(), "提交须附 --proof 版本和证据位置")
    else:
        require(actor in REVIEWERS, "该身份不在审核名单")
        require(not any(x["actor"] == actor and x["action"] in ("claim", "takeover", "submit")
                        for x in t["history"]), "参与实现者不能审核自己的任务")
        if action == "approve":
            require(e.get("proof", "").strip(), "通过须附 --proof 复核证据")
    if action in ("claim", "takeover"):
        t["owner"] = actor
    if action == "release":
        t["owner"] = ""
    t.update(status=after)
    t["history"].append(e)


def snapshot(plan, events):
    items = plan_index(plan)
    # Historical claims use the scope and prerequisites in force at the time.
    replacements = {}
    for event in events:
        if event["action"] != "supersede":
            continue
        key = event["id"]
        previous = event["previousTask"]
        require(key in items and key not in replacements and previous["id"] == key,
                "换版任务编号无效或已重复")
        replacements[key] = items[key]
        items[key] = dict(items[key], scope=previous["scope"], needs=previous["needs"],
                          title=previous["title"], history=[])
    for e in events:
        # A revision boundary belongs to the ledger, never to the claim CLI.
        if e["action"] == "supersede":
            t = items[e["id"]]
            replacement = replacements[e["id"]]
            require(t["status"] == "returned" and e["actor"] in REVIEWERS
                    and e["revision"] == replacement.get("revision")
                    and e["note"].strip(), "任务换版记录无效")
            replacement["archive"] = dict(title=t["title"], note=e["note"],
                                          at=e["at"], history=t["history"])
            items[e["id"]] = replacement
            continue
        apply_event(items, e)
    for t in items.values():
        t["missing"], t["busy"] = blockers(t, items)
        if t["status"] == "ready" and (t["missing"] or t["busy"]):
            t["status"] = "blocked"
        t["unlocks"] = [k for k, other in items.items() if t["id"] in other["needs"]]
    focus = plan["focus"]["steps"]
    require(len(set(focus)) == len(focus) and all(k in items for k in focus), "主线任务引用无效")
    tasks = sorted(items.values(), key=lambda t: (t["id"] not in focus, -len(t["routes"])))
    return dict(plan, tasks=tasks, peers=PEERS, reviewers=REVIEWERS, events=len(events))


def current():
    return snapshot(load(DATA / "workshop.json"), load(LEDGER))


@contextmanager
def writer(path):
    lock = path.with_suffix(".lock")
    try:
        handle = lock.open("x", encoding="ascii")
    except FileExistsError:
        raise ValueError("写入中，请稍后再查。意外中断时先确认没有其他写入者，再检查 .lock 文件。") from None
    try:
        with handle:
            yield
    finally:
        lock.unlink()


def record(plan, path, event):
    """Caller holds writer through publication. Failed validation leaves the ledger untouched."""
    events = load(path)
    events.append(event)
    board = snapshot(plan, events)
    temp = path.with_suffix(".tmp")
    try:
        temp.write_text(json.dumps(events, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        temp.replace(path)
    finally:
        temp.unlink(missing_ok=True)
    return board


def brief(board, key):
    t = next((t for t in board["tasks"] if t["id"] == key), None)
    require(t, "找不到任务，运行 list --all 查看")
    previous = {x["id"]: x["history"][-1] for x in board["tasks"]
                if x["id"] in t["needs"] and x["status"] == "accepted"}
    return dict(goal=board["goal"], focus=board["focus"], base=board["base"], task=t, upstream=previous,
                rules=board["rules"], contracts=board["contracts"])


def main():
    p = argparse.ArgumentParser(description=__doc__)
    commands = p.add_subparsers(dest="action", required=True)
    ls = commands.add_parser("list", help="默认只列可领取任务")
    ls.add_argument("--all", action="store_true")
    commands.add_parser("show").add_argument("id")
    for action in ACTIONS:
        cmd = commands.add_parser(action)
        cmd.add_argument("id")
        cmd.add_argument("--as", choices=PEERS, required=True, dest="actor")
        cmd.add_argument("--note", default="", required=action != "claim")
        cmd.add_argument("--proof", default="", required=action in ("submit", "approve"))
    args = p.parse_args()
    if args.action == "list":
        board = current()
        data = [{k: t[k] for k in ("id", "title", "role", "status", "owner", "routes", "missing", "busy")}
                for t in board["tasks"] if args.all or t["status"] == "ready"]
    elif args.action == "show":
        data = brief(current(), args.id)
    else:
        event = dict(vars(args), at=datetime.now().astimezone().isoformat(timespec="seconds"))
        with writer(LEDGER):
            board = record(load(DATA / "workshop.json"), LEDGER, event)
            data = brief(board, args.id)
            try:
                import build
                build.build("dev", quiet=True, board=board)
            except Exception as exc:
                print(f"已登记，请勿重复操作。网站刷新失败 {exc}，请重跑 python -B docs/site/build.py --mode dev",
                      file=sys.stderr)
    print(json.dumps(data, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, KeyError) as err:
        print(str(err), file=sys.stderr)
        sys.exit(1)
