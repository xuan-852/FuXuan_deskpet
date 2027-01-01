"""Generate or check the static R51 migration inventory. Requires only Python 3."""

import argparse
from collections import Counter
from functools import lru_cache
from hashlib import sha256
from pathlib import Path
import re
import sys
from typing import NamedTuple, Tuple


ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT.parent / "code/desktop_unity/Assets"
PROFILE = ASSETS / "StreamingAssets/Profiles/r51.yaml"
REPORT = ROOT / "architecture/inventory.md"
BASELINE = "caf2e6fd72908485857d999297c811bcec5ff2931d70d6c52b99c9645ce0bfb1"


class Group(NamedTuple):
    name: str
    migration: str
    risk: str
    tests: Tuple[str, ...]
    # Exact ID, registration file under Assets/Scripts (without .cs), ownership.
    entries: Tuple[Tuple[str, str, str], ...]


# Explicit membership keeps an unreviewed ID from inheriting a prefix's verdict.
GROUPS = (
    Group(
        "宿主与本机服务",
        "把窗口、渲染和主线程调度留在 Unity 适配器。对话、任务、记忆、工具通过各自的端口接入，沿用既有存储和审批。",
        "ProductComposition 和 FxUnity 会复用场景组件及单例。重复挂载可能产生第二份服务，项目面板开关也不能证明委托已执行。",
        ("ProductComposition", "R36Assembly", "R36Surface", "R46Integration"),
        (
            ("PerformanceMonitor", "ProductComposition", "宿主性能采样"),
            ("MotionMemoryManager", "ProductComposition", "动作记忆的本机实例"),
            ("WindowOverlay", "ProductComposition", "桌面覆盖窗口与点击穿透"),
            ("MainThreadDispatcher", "ProductComposition", "回到 Unity 主线程执行"),
            ("SystemTrayManager", "ProductComposition", "系统托盘入口"),
            ("DragHandler", "ProductComposition", "角色拖动输入"),
            ("AttentionReactionAdapter", "ProductComposition", "注意力反应的宿主适配"),
            ("Live2DRenderer", "ProductComposition", "Live2D 表现面"),
            ("Model3DRenderer", "ProductComposition", "3D 表现、计划与运动的宿主边界"),
            ("HybridRenderer", "ProductComposition", "绑定渲染面和交互输入"),
            ("RightPanel", "ProductComposition", "侧栏界面与就绪状态展示"),
            ("ui.projects46", "Model3DRenderer.R46", "项目委托面板开关"),
            ("TimeWeatherController", "ProductComposition", "时间与天气"),
            ("ReminderManager", "ProductComposition", "提醒管理"),
            ("PreferencesManager", "ProductComposition", "用户偏好"),
            ("TaskTemplateManager", "ProductComposition", "任务模板"),
            ("ServerPollService", "ProductComposition", "服务端轮询"),
            ("ChatBubble", "ProductComposition", "对话气泡"),
            ("IdleChatGenerator", "ProductComposition", "空闲话语生成"),
            ("ActivityTracker", "ProductComposition", "活动记录"),
            ("PetConfig", "ProductComposition", "桌宠配置"),
            ("PetMemory", "ProductComposition", "本机记忆与候选召回"),
            ("PersonalityManager", "ProductComposition", "人格状态"),
            ("KnowledgeBaseManager", "ProductComposition", "知识库"),
            ("LocalLLMAgentService", "ProductComposition", "本机模型服务"),
            ("TaskTrajectoryManager", "ProductComposition", "历史任务轨迹"),
            ("ChatManager", "ProductComposition", "对话请求与上下文组装"),
            ("ToolCallInvoker", "ProductComposition", "工具调用入口"),
            ("MotionAgent", "ProductComposition", "旧动作代理与渲染器的连接"),
            ("GpuLoadMonitor", "ProductComposition", "GPU 负载监测"),
            ("DualModelValidator", "ProductComposition", "双模型校验"),
            ("AutoChat", "ProductComposition", "自动对话入口"),
            ("ProactiveMessageScheduler", "ProductComposition", "主动消息调度"),
            ("VisualHeartbeat", "ProductComposition", "视觉心跳入口"),
        ),
    ),
    Group(
        "服务策略",
        "把上下文过滤、记忆排序、工具筛选和轨迹排序抽成值输入的策略。桥接和就绪检查先保留现有服务适配器。",
        "FxServicePolicies 的后两项依赖具体 MonoBehaviour。候选筛选不能放宽工具审批、记忆授权或端点限制。",
        ("R36Service", "FxServiceAuthority51"),
        (
            ("chat.context", "FxServicePolicies", "对话上下文分段过滤"),
            ("memory.rank", "FxServicePolicies", "按相关性给记忆候选评分"),
            ("tools.selection", "FxServicePolicies", "筛选已注册的可用工具"),
            ("tasks.rank", "FxServicePolicies", "按相似度给轨迹候选评分"),
            ("bridge.transport", "FxServicePolicies", "选择 BridgeRuntime 实现"),
            ("runtime.readiness", "FxServicePolicies", "选择 RuntimeReadinessService 实现"),
        ),
    ),
    Group(
        "角色与骨架绑定",
        "保留角色资产和每个角色独立创建实例的方式。通过角色包声明骨架、尺度和能力，让通用层只持有数值与身份。",
        "FxAvatar 的十二个挂件依赖 GameObject 和具体组件类型。小脑工厂另依赖 BodyPoseCommit、朝向与注视控制器。换角时需重新绑定。",
        ("R36Assembly", "TrialAvatar47"),
        (
            ("avatar.expression", "FxAvatar", "表情控制器"),
            ("avatar.look", "FxAvatar", "视线控制器"),
            ("avatar.procedural", "FxAvatar", "程序化动作"),
            ("avatar.director", "FxAvatar", "运动导演"),
            ("avatar.cloth", "FxAvatar", "弹簧骨与衣发"),
            ("avatar.micro", "FxAvatar", "细微动作层"),
            ("avatar.synergy", "FxAvatar", "动作协同层"),
            ("avatar.dialogue", "FxAvatar", "对话面部表现"),
            ("avatar.support", "FxAvatar", "观察时的足部支撑"),
            ("avatar.boundary", "FxAvatar", "边界倚靠"),
            ("avatar.soul", "FxAvatar", "心智表现的身体层"),
            ("avatar.overlay", "FxAvatar", "原生 Live2D 覆盖层"),
            ("avatar.cerebellum", "FxAvatar", "每个角色的运动小脑工厂"),
        ),
    ),
    Group(
        "姿态提议与最终提交",
        "提取 R51ArmSolver 的连续控制逻辑，逐层把写入改为带关节范围的提议。保留 Model3D/BodyPoseCommit.cs 作为骨骼提交边界。",
        "FxBody51 只对 poise、brush39、fixation 三个额外层做掩码合并。FxPose 的十五个标准角色仍可转发旧写入器。body.commit51 接收呈现标识，真正写骨骼的是 Frame.Commit()。",
        ("R51BodyFlow", "R51ArmSolver", "R48Contemplate48", "R42Sight", "R37Integration"),
        (
            ("pose.source", "FxPose", "从 IPoseSource 写入基础姿态"),
            ("body.coordinator51", "FxBody51", "三路候选合并与手臂连续控制"),
            ("pose.gaze", "FxPose", "注视层写入器"),
            ("pose.microlife", "FxPose", "细微动作层写入器"),
            ("pose.synergy", "FxPose", "协同层写入器"),
            ("pose.garment", "FxPose", "衣装层写入器"),
            ("pose.stance", "FxPose", "站姿层写入器"),
            ("pose.contemplate48", "R48Contemplate", "仪态候选 poise"),
            ("pose.gather44", "R44Gather", "手部候选 brush39"),
            ("pose.near42", "R42Sight", "近距注视候选 fixation"),
            ("body.bearing37", "Model3DRenderer.R37Bearing", "休息朝向建议与手部支撑判定"),
            ("pose.proximity", "FxPose", "近距交互层写入器"),
            ("pose.footsupport", "FxPose", "足部支撑层写入器"),
            ("pose.boundarylean", "FxPose", "边界倚靠层写入器"),
            ("pose.soul", "FxPose", "心智表现层写入器"),
            ("pose.seat", "FxPose", "坐姿层写入器"),
            ("pose.reply", "FxPose", "回应层写入器"),
            ("pose.reading", "FxPose", "阅读层写入器"),
            ("pose.stararray", "FxPose", "星阵层写入器"),
            ("pose.glance", "FxPose", "短暂注视层写入器"),
            ("pose.firststar", "FxPose", "第一颗星表现层写入器"),
            ("body.commit51", "FxBody51", "呈现标识入口与协调器依赖校验"),
        ),
    ),
    Group(
        "服务权限与结果",
        "保留本机上下文授权、服务白名单和有界回执队列。只跨线程传递脱敏结果，消费端独立核对来源与顺序。",
        "services.feed 仅传递服务、状态和序号，services.results 只取状态。完整任务结果和审批仍由原服务持有，不能从状态字符串恢复。",
        ("FxServiceAuthority51", "R36Service"),
        (
            ("services.authority51", "FxServiceAuthority51", "统一约束后台上下文、工具及唤回"),
            ("services.feed", "FxRuntime.Services", "接收脱敏的异步服务回执"),
            ("services.results", "FxRuntime", "从回执取出状态"),
        ),
    ),
    Group(
        "桌面感知与决策入口",
        "隔离原生采集，复用目标身份、跨屏归属和工作区判定。向决策器传递同一时刻的观测，保留时间、权限和控制代次校验。",
        "world.local 使用 M18Input，body.feedback 从当次输入提取测量。Model3DRenderer.Activity47 与 PlanFlow 中仍按 FxActivity49 的具体类型决定部分跨屏行为。",
        ("StageSense49", "R51Attention", "R37Integration", "R36Brain", "Travel49"),
        (
            ("sensor.stage49", "Core/M4/StageSense49", "跨屏工作归属与桌面传感器工厂"),
            ("continuity.space49", "FxActivity49", "独立空间内的活动接续与行走限制"),
            ("hands.r33", "FxRuntime.Daily", "手部引导策略选择"),
            ("sense.desktop", "FxRuntime.Daily", "桌面单次采样入口"),
            ("attention.context51", "R51Attention", "桌面目标、指针与插入点的注意力选择"),
            ("resident.sample", "FxRuntime.Machine", "冻结当前角色与本拍输入"),
            ("body.feedback", "FxRuntime.Machine", "提取速度、步态、视线与手部进度"),
            ("world.local", "FxRuntime.Machine", "按控制代次与时钟合并测量"),
            ("workspace.priority37", "R37Workspace", "预留让行优先权与 R32Workspace 避让"),
            ("resident.decide", "FxRuntime.Machine", "核对角色与权限后请求决策"),
        ),
    ),
    Group(
        "计划执行与造物",
        "复用展位几何、未完目标身份和工作区准入规则。把活动执行、步行许可、目标生成及实际接触测量分开。",
        "plan.activity47 依赖宿主 IActivityBody47。FxPlan 的工作区与移动阶段仍需宿主边界。造物画面出现不能证明手指接触，续接需要同一件作品的证据。",
        ("R36Plan", "Exhibit49", "R44Return", "R44Follow", "ActivityGraph47"),
        (
            ("plan.snapshot", "FxRuntime.PlanFlow", "读取计划初稿"),
            ("stage.exhibit49", "FxExhibit49", "按左右空间和锁定侧选择展位"),
            ("ink.stars48", "Ink48", "本机星光造物的作品工厂"),
            ("notice.resume44", "R44Return", "保留并重新核对未完成观察的锚点"),
            ("plan.activity47", "FxActivity47", "把获准活动交给身体执行适配器"),
            ("plan.workspace", "FxRuntime.PlanFlow", "工作区准入与计划约束"),
            ("plan.locomotion", "FxRuntime.PlanFlow", "受约束的移动与转向"),
            ("plan.goal", "FxRuntime.PlanFlow", "生成 M18Goal"),
        ),
    ),
    Group(
        "活动候选与持续决策",
        "优先复用 Soul/Activity47.cs、Activity47Contracts.cs 和 Activity47Offers.cs 中的选择、饱和度及打断逻辑。把新增候选和每个角色的历史分开。",
        "FxActivity48 提供三个替换候选。Model3DRenderer.Activity47 的外部扩展有独立回执路径，私有场景还会排除外部候选。选中能力后仍要核对实际执行。",
        ("Activity47", "ActivityGraph47", "Activity51", "Resident48", "R37Extension"),
        (
            ("ability.quiet47", "FxActivity47", "安静陪伴候选"),
            ("ability.rest47", "FxActivity47", "放松休息候选"),
            ("ability.observe47", "FxActivity47", "观察目标候选"),
            ("ability.room48", "FxActivity48", "为造物腾出空间的移动候选"),
            ("ability.stars48", "FxActivity48", "结合兴趣与未完作品的造物候选"),
            ("life.extension37", "Model3DRenderer.R37Extension", "舒展的准备、用力与回收控制"),
            ("ability.stretch47", "FxActivity47", "舒展候选"),
            ("ability.cover47", "FxActivity47", "掩口候选"),
            ("ability.ponder48", "FxActivity48", "依赖实测支撑的沉思候选"),
            ("opportunity.collect47", "FxActivity47", "收集配置选中的活动能力"),
            ("planner.continuous51", "FxActivity47", "持有活动决策权并推进 Activity47"),
            ("observer.none", "FxRuntime.Daily", "关闭独立旁观者"),
        ),
    ),
    Group(
        "运动派发、恢复与健康检查",
        "保留 M17 后端、校准与恢复判据。显式区分目标派发、姿态发布和实际呈现，用 Core/M4/ActivityExecution51.cs 的票据、控制代次、运动代次核对结果。",
        "Model3DRenderer.M17 仍通过 M17Backend 的具体类型接入启动策略和呈现反馈。body.receipt 记录派发时的状态，仅凭提交成功无法判定动作完成。",
        ("M17Backend", "R48MotorRecovery", "Startup50", "StartupHealth50", "Activity51"),
        (
            ("control.goal", "FxRuntime.Daily", "目标命令入口与否决边界"),
            ("motion.flow51", "Core/M4/FxMotor51", "M17 运动后端与新分支的躯干、肩部衔接"),
            ("motion.recovery48", "Core/M4/R48Recovery", "恢复等待与朝向试探"),
            ("motion.startup50", "Core/M4/Startup50", "首次接管前的重试预算"),
            ("health.startup50", "Core/M4/StartupHealth50", "按端口检查启动状态"),
            ("body.submit", "FxRuntime.Daily", "把获准目标或撤回交给运动后端"),
            ("body.receipt", "FxRuntime.Machine", "读取派发序号、拒绝状态和请求及发布代次"),
        ),
    ),
)


def unique(ids, origin):
    counts = Counter(ids)
    repeated = sorted(key for key, n in counts.items() if n > 1)
    if repeated:
        raise ValueError(f"{origin} 重复 ID：{', '.join(repeated)}")
    return set(counts)


def read_baseline():
    # Accept only the simple list form used in this profile. No general YAML parser.
    data = PROFILE.read_bytes()
    lines = [line.partition("#")[0].rstrip() for line in data.decode("utf-8").splitlines()]
    lines = [line for line in lines if line]
    if lines[:2] != ["schema: 3", "components:"]:
        raise ValueError("r51.yaml 应为 schema 3 的 components 清单")
    ids = []
    for line in lines[2:]:
        match = re.fullmatch(r"  - ([A-Za-z0-9._-]+)", line)
        if not match:
            raise ValueError(f"r51.yaml 无法识别的条目：{line!r}")
        ids.append(match[1])
    actual = unique(ids, "r51.yaml")
    known = unique((key for group in GROUPS for key, _, _ in group.entries), "盘点表")
    if actual != known:
        raise ValueError(f"未归类 ID：{sorted(actual - known)}，基线缺少 ID：{sorted(known - actual)}")
    if len(known) != 115 or len(GROUPS) != 9 or sha256(data).hexdigest() != BASELINE:
        raise ValueError("R51 基线已变化，请复核配置、分组与迁移判断")
    return {key: index for index, key in enumerate(ids, 1)}


@lru_cache(maxsize=None)
def source_text(file):
    return (ASSETS / "Scripts" / (file + ".cs")).read_text(encoding="utf-8-sig")


def check_registration(key, file):
    text = source_text(file)
    if file == "ProductComposition":
        found = re.search(r"^\s*Add<" + re.escape(key) + r">\s*\(", text, re.MULTILINE)
    elif file == "FxPose" and key != "pose.source":
        # Standard layers are registered from Role rather than literal IDs.
        enum = re.search(r"\benum\s+Role\s*\{([^}]*)\}", text)
        found = enum and key in {"pose." + role.strip().lower() for role in enum[1].split(",")}
        found = found and 'Layer("pose." + role.ToString().ToLowerInvariant()' in text
    else:
        found = f'"{key}"' in text
    if not found:
        raise ValueError(f"{key} 在 Scripts/{file}.cs 中缺少注册依据")


def link(path):
    if not (ASSETS / path).is_file():
        raise ValueError(f"找不到证据文件：Assets/{path}")
    return f"[{path.split('/', 1)[1]}](../../code/desktop_unity/Assets/{path})"


def render():
    order = read_baseline()
    lines = [
        "# R51 组件迁移盘点",
        "",
        f"基线为 {link('StreamingAssets/Profiles/r51.yaml')}，schema 3，共 {len(order)} 个唯一组件，分为 {len(GROUPS)} 组。",
        f"配置文件 SHA-256 为 `{BASELINE}`。",
        "",
        "序号沿用配置顺序，实际执行顺序由端口依赖和调度阶段决定。注册路径相对 `Assets/Scripts`，测试路径相对 `Assets/Editor`。",
        "脚本核对配置、注册源码线索和测试文件是否存在。机制归属与迁移建议来自人工审阅。这里没有运行测试，也不据此判断实机是否调用或迁移是否完成。",
        "",
        "在 `FuXuanNext` 下运行 `python -B tools/inventory.py` 可预览，增加 `--check` 核对本文，增加 `--write` 重新生成。",
    ]
    for number, group in enumerate(GROUPS, 1):
        tests = "、".join(link(f"Editor/Tests/{test}Tests.cs") for test in group.tests)
        lines.extend([
            "",
            f"## {number}. {group.name}（{len(group.entries)} 项）",
            "",
            f"**迁移建议**　{group.migration}",
            "",
            f"**依赖与风险**　{group.risk}",
            "",
            f"**相关测试源码**　{tests}",
            "",
            "| 序号 | 组件 ID | 注册文件 | 机制归属 |",
            "| ---: | --- | --- | --- |",
        ])
        for key, file, role in sorted(group.entries, key=lambda item: order[item[0]]):
            check_registration(key, file)
            source = link(f"Scripts/{file}.cs")
            lines.append(f"| {order[key]} | `{key}` | {source} | {role} |")
    return ("\n".join(lines) + "\n").encode("utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--write", action="store_true", help="生成 architecture/inventory.md")
    mode.add_argument("--check", action="store_true", help="核对 architecture/inventory.md，不写入")
    args = parser.parse_args()
    try:
        report = render()
        if args.write:
            REPORT.parent.mkdir(parents=True, exist_ok=True)
            REPORT.write_bytes(report)
        elif args.check:
            if not REPORT.is_file() or REPORT.read_bytes() != report:
                raise ValueError("architecture/inventory.md 缺失或已过期，请复核后运行 --write")
        else:
            sys.stdout.buffer.write(report)
    except (OSError, ValueError) as error:
        print(f"inventory: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
