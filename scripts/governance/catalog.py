"""Check or regenerate the NextFlow wiring map using only static declarations.

Only --update consumes a new report as a source for the checked-in topology.
--check --report compares an installed/isolated report to the reviewed snapshot.
"""
import argparse
from collections import defaultdict
import json
from pathlib import Path
import re
import sys

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.path.insert(0, str(ROOT / "scripts/test"))
from component_runtime_report import parse_yaml, validate

SCRIPTS = ROOT / "code/desktop_unity/Assets/Scripts"
PROFILE = SCRIPTS.parent / "StreamingAssets/Profiles/nextflow.yaml"
NEXT = ROOT / "FuXuanNext"
SNAPSHOT = HERE / "catalog.json"
ROLES = HERE / "catalog-roles.json"
DOC = ROOT / "docs/generated/next-components.md"
PHASES = ("Startup", "Window", "Services", "Observe", "Think", "Resolve", "Command", "Present", "ServiceResult")
FIELDS = ("component", "domain", "implementation", "boundary", "inputs", "optionalInputs", "outputs", "type")
PORT = re.compile(r"[A-Za-z][A-Za-z0-9_./-]{0,127}")
TYPE = re.compile(r"[A-Za-z_][A-Za-z0-9_.\x60\[\]]{0,127}")


def require(condition, why):
    if not condition:
        raise ValueError(why)


def unique(pairs):
    result = {}
    for key, value in pairs:
        require(key not in result, "duplicate JSON property")
        result[key] = value
    return result


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique)


def topology(rows, profile):
    """Retain just the static interface. A Unity slot may have optional inputs."""
    names = set(profile["components"])
    require(len(rows) == len(names), "wrong component count")
    writers = {}
    seen = set()
    phases = []
    result = []
    for row in rows:
        c = row["component"]
        require(c in names and c not in seen, "undeclared or duplicate component")
        seen.add(c)
        phase = row["domain"]
        require(phase in PHASES and (not phases or PHASES.index(phase) >= PHASES.index(phases[-1])),
                f"{c}: invalid phase order")
        if not phases or phases[-1] != phase:
            phases.append(phase)
        require(type(row["boundary"]) is bool and TYPE.fullmatch(row["type"]), f"{c}: invalid type/boundary")
        impl = row["implementation"]
        require(impl is None or TYPE.fullmatch(impl), f"{c}: invalid implementation")
        for key in ("inputs", "optionalInputs", "outputs"):
            ports = row[key]
            require(isinstance(ports, list) and len(set(ports)) == len(ports) and
                    all(PORT.fullmatch(p) for p in ports), f"{c}: invalid {key}")
        require(row["outputs"] and set(row["optionalInputs"]) <= set(row["inputs"]), f"{c}: incomplete ports")
        for p in row["inputs"]:
            if p not in writers:
                require(p in row["optionalInputs"], f"{c}: missing upstream {p}")
                continue
            require(writers[p] in PHASES[:3] or writers[p] == phase, f"{c}: direct cross-clock input {p}")
        for p in row["outputs"]:
            require(p not in writers, f"{c}: duplicate writer {p}")
            writers[p] = phase
        result.append({f: row[f] for f in FIELDS})
    require(tuple(phases) == PHASES, "incomplete phase list")
    # Optional references may be absent but must never point forward.
    provided = set()
    for row in result:
        for p in row["optionalInputs"]:
            require(p not in writers or p in provided, f"{row['component']}: late optional input {p}")
        provided.update(row["outputs"])
    return result


def from_report(report, profile):
    require(report["schema"] == 3 and report["profile"] in ("daily", PROFILE.stem) and
            report["executor"] == "executor.phased", "not an active NextFlow assembly")
    clocks = report["clocks"]
    require(tuple(c["domain"] for c in clocks) == PHASES and all(c["failed"] == 0 for c in clocks),
            "failed or missing clock")
    rows = topology(report["components"], profile)
    require(not validate(report, profile), "component_runtime_report rejected this assembly")
    return rows


def snapshot_text(rows):
    # One component per diff line and no user-specific fields.
    return "[\n" + ",\n".join("  " + json.dumps(row, ensure_ascii=False) for row in rows) + "\n]\n"


# Explicit registrations not marked [FxExport] in the schema 3 bootstrap.
BOOT = {
    "FxAvatar.cs": ("avatar.cerebellum",),
    "FxPose.cs": ("pose.source",),
    "FxRuntime.cs": ("services.results",),
    "FxRuntime.Machine.cs": ("world.local", "resident.decide"),
    "FxRuntime.PlanFlow.cs": ("plan.snapshot", "plan.workspace", "plan.locomotion", "plan.goal"),
    "FxRuntime.Daily.cs": ("hands.r33", "observer.none", "sense.desktop", "control.goal", "body.submit"),
}


def sources(folder):
    for path in sorted(folder.rglob("*.cs")):
        if path.name == "ChatConfig.cs":
            continue
        text = path.read_text(encoding="utf-8-sig")
        # Do not index commented-out registrations. This is a source locator,
        # not a substitute for compiling with the actual platform defines.
        yield path, re.sub(r'/\*.*?\*/|//[^\n]*', '', text, flags=re.S)


def single(values, what):
    require(len(values) == 1, f"{what}: expected one declaration, found {len(values)}")
    return values[0]


def check_inner(bindings):
    """Read explicit inner port declarations separately from Unity's Startup factories."""
    producers, inputs = {}, []
    rows, queries = [], 0
    for role, (provider, decl) in bindings.items():
        reads, writes = [], []
        for kind, typ, port in re.findall(
                r'\b(Ingress|In|Out|Dispatched|Propose|Collect)<([\w, ]+)>\('
                r'\s*(?:"\w+",\s*)?"(/[\w./-]+)"', decl):
            if kind == "Collect":
                queries += 1
                require(port == "/activities/bids", f"{role}: wrong activity query")
                reads.append("按键查询 `" + port + "`")
            elif kind in ("In", "Dispatched"):
                inputs.append((role, port, typ, kind))
                reads.append(("上拍 " if kind == "Dispatched" else "") + f"`{port}`")
            else:
                require(port not in producers, f"{role}: duplicate inner writer {port}")
                producers[port] = (role, typ, kind)
                writes.append(f"`{port}` ({typ})")
        require(len(writes) == 1, f"{role}: expected one declared inner output")
        rows.append(f"| `{role}` | `{provider}` | {'<br>'.join(reads) or '宿主采样'} | {writes[0]} |")
    for role, port, typ, kind in inputs:
        require(port in producers, f"{role}: no writer of {port}")
        owner, produced_type, source = producers[port]
        require(owner != role and typ == produced_type and (kind == "Dispatched") == (source == "Propose"),
                f"{role}: incompatible inner input {port}")
    require(sum(k == "Dispatched" for _, _, _, k in inputs) == 1 and queries == 1,
            "missing or ambiguous inner evidence or activity query")
    return "\n".join(rows)


def discover(rows):
    """Resolve the Unity entries, pose registration sites and Next inner providers."""
    exports, implementations, layers = defaultdict(list), defaultdict(list), defaultdict(list)
    aliases = {}
    for path, text in sources(SCRIPTS):
        for name in re.findall(r'\[FxExport\("([^"]+)"\)\]', text):
            exports[name].append(path)
        for name in BOOT.get(path.name, ()):
            if f'"{name}"' in text:
                exports[name].append(path)
        if path == SCRIPTS / "ProductComposition.cs":
            for name in re.findall(r'^\s*Add<(\w+)>\(', text, re.M):
                exports[name].append(path)
        if path == SCRIPTS / "FxAvatar.cs":
            for name in re.findall(r'Part<\w+,\w+>\("(avatar\.[\w.]+)"', text):
                exports[name].append(path)
        if path == SCRIPTS / "FxPose.cs":
            roles = re.search(r'enum Role\s*\{([^}]+)\}', text)
            for role in re.findall(r'\w+', roles[1]):
                exports["pose." + role.lower()].append(path)
        if path == SCRIPTS / "FxNextResident.cs":
            aliases = dict(re.findall(r'\[FxExport\("(live\.[\w.]+)"\)\][^\n]*?=> Role\("([\w.]+)"', text))
        for role in re.findall(r'RegisterLayer\([^;]+?FxPose\.Role\.(\w+)\)', text):
            layers[role].append(path)
        if re.search(r'\bclass\s+' + re.escape(path.stem) + r'\b', text):
            implementations[path.stem].append(path)

    inner = defaultdict(list)
    for path, text in sources(NEXT / "Components"):
        for match in re.finditer(r'\[Export\("([\w.]+)"\)\]([^[]*)', text):
            inner[match[1]].append((path, match[2]))

    collected, bindings = {}, {}
    for row in rows:
        name = row["component"]
        output = row["outputs"][0]
        paths = [single(exports[name], name)]
        if row["implementation"]:
            impl = row["implementation"].split(".")[-1]
            paths.append(single(implementations[impl], name + " implementation"))
        if output.startswith("pose/layer/"):
            role = output.split("/")[-1]
            require(name == "pose." + role.lower(), name + ": unknown pose binding")
            paths.append(single(layers[role], name + " layer"))
        if name.startswith("live.") or output.startswith("activity/offer/"):
            provider = aliases[name] if name.startswith("live.") else name
            path, declaration = single(inner[provider], provider + " inner export")
            if output.startswith("activity/offer/"):
                check_bid(output, declaration)
            else:
                bindings[name] = (provider, declaration)
            paths.append(path)
        collected[name] = paths
    return collected, check_inner(bindings)


def check_bid(output, declaration):
    key = re.search(r'base\(\s*"/activities/bids"\s*,\s*"([\w.-]+)"', declaration)
    require(key and output == "activity/offer/" + key[1], f"{output}: inner bid and execution key differ")


def link(path):
    require(path.is_file(), f"missing source {path.name}")
    return f"[{path.stem}](../../{path.relative_to(ROOT).as_posix()})"


def ownership(row, paths):
    c = row["component"]
    if c.startswith("ability."):
        return f"估价 {link(paths[1])}<br>外层登记 {link(paths[0])}"
    if c.startswith("live."):
        return f"内图 {link(paths[1])}<br>映射 {link(paths[0])}"
    if row["implementation"]:
        return f"{link(paths[1])}<br>挂载 {link(paths[0])}"
    if row["outputs"][0].startswith("pose/layer/"):
        return f"接入 {link(paths[1])}<br>工厂 {link(paths[0])}"
    return link(paths[0])


def render(rows, roles, resolved):
    paths, inner = resolved
    require(set(roles) == {r["component"] for r in rows}, "catalog-roles.json does not cover the selected providers")
    writers = {p: r["component"] for r in rows for p in r["outputs"]}
    readers = defaultdict(list)
    for row in rows:
        for p in row["inputs"]:
            readers[p].append(row["component"])

    def script(name):
        return link(SCRIPTS / (name + ".cs"))

    intro = f"""# NextFlow 组件与写权地图

由 [catalog.py](../../scripts/governance/catalog.py) 生成。当前 [装配清单](../../code/desktop_unity/Assets/StreamingAssets/Profiles/nextflow.yaml) 包含 {len(rows)} 项、{len(writers)} 个具名输出、{len(PHASES)} 个阶段。按编译后的拓扑顺序列出。[静态接线](../../scripts/governance/catalog.json) 仅含报告中的结构字段。[职责说明](../../scripts/governance/catalog-roles.json) 由开发者维护。各端口在本图仅允许所在行的提供者写入。

## 先找决策者和执行者

- **活动选择**　{script('FxNextResident')} 按外层清单生成 {link(NEXT/'Host/Core/ResidentProfile.cs')}。`planner.next` 交由内图 `live.policy51` 做选择，活动历史由 {link(NEXT/'Components/Selection/ActivityLedger.cs')} 维护。`live.evidence` 核对上次派发的许可和后续观测。`live.submit` 只能提案。
- **估价与执行**　{sum(p.startswith('activity/offer/') for p in writers)} 项候选通过 `/activities/bids` 估价。改动造物意愿时查内图 `ability.stars48`。外层同名提供者保留执行目录、能力键及旧策略兼容，单改旧 `Craft.Offer` 无法改变 Next 估价。`plan.activity47` 与 {script('Model3DRenderer.Activity47')} 负责执行适配。
- **否决与移动**　{link(NEXT/'Components/WorkHost/Adapter.cs')} 连接 {link(NEXT/'Components/Workspace/Workspace.cs')}。{script('FxPlan')} 限制自主移动，{script('Model3DRenderer.PlanFlow')} 负责工作区准入和让位流程。用下一拍实际反馈判断结果。
- **身体写权**　`motion.flow51` 接入 M17。常规姿态层依次作用于草稿。三项 `pose/extra/*` 提案由 {script('FxBody51')} 按权限合并。{script('Model3D/BodyPoseCommit')} 唯一提交，`body.commit51` 登记呈现。装入角色工厂不能证明某一角色或动作已启用。
- **服务边界**　动作与观察组件无工具调用权。工具由会话入口、审批和服务权限共同约束。存储权威见[工程约束](../governance/AGENT_CONSTRAINTS.md)。

## 内图读写关系

下表从 Next 组件的显式端口声明提取。左列是宿主角色，第二列是角色选择的内图提供者。`planner.continuous51` 在此对应 Next 内图的 Selector。上拍输入仅接受曾成功派发的提案。内图端口不计入外层具名输出数。

| 清单角色 | 内图导出 | 读取 | 提供 |
| --- | --- | --- | --- |
{inner}

## 外层装配与复核

输入列列出上游组件，`?` 表示可选。下游由输入反查。`—` 表示无显式连线，宿主回调、跨阶段快照和内图调用另查源码。◆ 是引擎报告的 boundary 标记。Startup 也可登记运行时工厂，不代表仅执行一次业务。表中不包含用户活动、运行次数和效果判断。

- 离线核对使用 `python -B scripts/governance/catalog.py --check`。附加 `--report <报告>` 比对实机静态接线。新鲜度、构建身份和使用效果须[单独核验](../modules/component-runtime.md)。
- 调整装配后用同一构建的隔离报告执行 `python -B scripts/governance/catalog.py --update --report <报告>`，逐项评审端口和职责变化。仅更新源码导航时使用 `--write`。禁止手改生成表。"""
    lines = [intro]
    for phase in PHASES:
        group = [row for row in rows if row["domain"] == phase]
        lines += ["", f"### {phase} · {len(group)}", "",
                  "| 组件 | 职责 | 上游 | 输出写权 | 下游 | 源码入口 |",
                  "| --- | --- | --- | --- | --- | --- |"]
        for row in group:
            c = row["component"]
            up = [writers.get(p, "缺省") + ("?" if p in row["optionalInputs"] else "") for p in row["inputs"]]
            down = list(dict.fromkeys(dst for p in row["outputs"] for dst in readers[p]))
            lines.append("| " + " | ".join([
                f"`{c}`" + (" ◆" if row["boundary"] else ""), roles[c],
                "<br>".join(up) or "—", "<br>".join(f"`{p}`" for p in row["outputs"]),
                "<br>".join(down) or "—", ownership(row, paths[c])
            ]) + " |")
    return "\n".join(lines) + "\n"


def same_graph(before, after):
    require(len(before) == len(after), "component count changed")
    for left, right in zip(before, after):
        for field in FIELDS:
            require(left[field] == right[field], f"{left['component']}: report drift in {field}")


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    group = parser.add_mutually_exclusive_group(required=True)
    group.add_argument("--check", action="store_true")
    group.add_argument("--update", action="store_true", help="refresh reviewed topology and source map")
    group.add_argument("--write", action="store_true", help="refresh source map only")
    parser.add_argument("--report", type=Path)
    args = parser.parse_args(argv)
    if args.update and not args.report:
        parser.error("--update requires --report")
    try:
        profile = parse_yaml(PROFILE.read_text(encoding="utf-8-sig"))
        candidate = from_report(read(args.report), profile) if args.report else None
        if args.update:
            rows = candidate
        else:
            rows = topology(read(SNAPSHOT), profile)
            require(SNAPSHOT.read_text(encoding="utf-8") == snapshot_text(rows),
                    "catalog.json has extra data or invalid formatting")
            if args.report:
                same_graph(rows, candidate)
        page = render(rows, read(ROLES), discover(rows))
        if args.check:
            require(page == DOC.read_text(encoding="utf-8"), "source map stale (inspect drift, then use --write)")
        else:
            if args.update:
                SNAPSHOT.write_bytes(snapshot_text(rows).encode("utf-8"))
            DOC.write_bytes(page.encode("utf-8"))
    except (ValueError, TypeError, OSError, KeyError, IndexError) as exc:
        print(f"NextFlow catalog: {exc}", file=sys.stderr)
        return 1
    print(f"NextFlow catalog OK: {len(rows)} providers, {len(PHASES)} phases"
          + (", report topology matched" if args.report and not args.update else ""))
    return 0


if __name__ == "__main__":
    sys.exit(main())
