# NextFlow 开发与核验

开发前先读 [AGENTS.md](../../AGENTS.md) 和[工程约束](AGENT_CONSTRAINTS.md)。装配由一份整机 YAML 选择。[发布基线](../../scripts/governance/release.json)记录已验证的日用构建及配置指纹，[组件职责表](../generated/next-components.md)记录接线与源码位置。两者只供开发核对，均不参与运行时调度。

## 从正确的工作树开始

在准备修改的工作树根目录运行以下命令。第一条命令适用于安装有正式日用版的本机。第二条无需账号、Unity 或联网。

~~~powershell
python -B scripts/governance/next.py status
python -B scripts/governance/next.py check --base origin/main
~~~

- 先核对 Git 工作树、目标提交、差异和已有文件锁。脚本只读本地缓存的 `origin/main`。涉及同步时先核对远端。旧分支缺少入口时用 `git worktree list` 和 `git show main:AGENTS.md` 查找正确版本，保留他人的改动。不要把命令跨工作树借用。
- `status` 在 Windows 上读取日用进程路径、随包 YAML 摘要和本机装配报告。要求唯一日用进程、当前进程启动后的新鲜心跳、构建和内核一致、动态阶段有执行、运动有呈现。未安装、启动未完成、隔离实例仍在运行或实际装配与基线不同，均不能作日用通过的依据。先说明差异，再选用正确证据。离线任务无须启动桌宠。
- `check` 比较指定祖先提交与当前索引、工作区及新增文件。提交后仍传入本轮开工基线或目标分支，避免只看未提交改动。无可用的远端引用时传已核实的完整 Git 提交。CI 对合并请求和主分支推送自动复核，同时在独立的 Windows 环境分族编译并跑 .NET 验证。只有远端启用了必需检查，CI 失败才会阻止合并。

## 给接手的 AI 一张短任务单

| 开发前填清楚 | 示例 |
| --- | --- |
| 可观察的目标和失败表现 | 星盘转动待手部更新时仍有余势，松手后不凭空增加触碰 |
| 当前权威、替换项与回退 | 查 `ink.inertia52` 的上下游。新增同端口提供者，另建试验 YAML，保留原清单 |
| 输入时钟、写权、失效条件 | 使用已提交手位和经过时间。只改造物。撤权或角色更换时丢弃旧握点 |
| 验收和影响范围 | 固定外界输入，同一 Player 比较两份 YAML，检查打断、恢复、相邻帧、真实呈现与下一拍回执 |

并行时各自认领组件和测试路径。共享契约与整机 YAML 由负责整合的人统一审阅。需要新端口时先说明现有输入缺什么，再列出唯一写方、读方、失效、默认行为和兼容方案。旧组件留作对照。兼容转换只转换数据，活动评分和决策留在组件内。保持角色参数与通用基座分离。以日用实测验证节日版本的陪伴、画面和助手体验。

## 写代码时

1. 按职责表从输出反查作者和消费者。相同能力键可以同时存在于 Unity 注册和 Next 估价中。改造物意愿看 [Offers.cs](../../FuXuanNext/Components/Activities/Offers.cs)，改执行看 [Activity47](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.Activity47.cs)，改惯性看表中的 `ink.inertia52`。宿主只装配和适配，工作区保留独立否决权。所有最终骨骼提交归 `BodyPoseCommit`。
2. 复用契约并增加可替换提供者，保留正式清单和已发布的 `rNN*.yaml`。不要为新实验修改 `release.json` 或用包内 `daily.yaml` 覆盖仓库同名文件。若目标是有意升级正式配置，连同新旧装配差异一起审核发布基线。
3. 检查输出中的 `ERROR` 必须处理。`REVIEW` 指向需审查的宿主业务分支、角色特判、适配器和旧实现改动。说明为何必须改、能否留在组件内及如何验证。词法检查只识别显式违规，反射、间接调用、姿态草稿相互覆盖和行为是否自然仍靠编译、对照与评审。修改门禁本身也要有通过和拒绝的例子。

## 刷新地图

~~~powershell
python -B scripts/governance/catalog.py --check
python -B scripts/governance/catalog.py --check --report "$trial\runtime-assembly.json"
~~~

`$trial` 为已授权的隔离实机目录。源码位置变化时使用 `--write` 重建页面。正式接线变更时先核对同一构建的实际报告和 YAML，再更新 [职责说明](../../scripts/governance/catalog-roles.json)，使用 `--update --report "$trial\runtime-assembly.json"` 提取静态拓扑并生成页面。复核差异并重新运行检查。提交的 [拓扑](../../scripts/governance/catalog.json)只含声明字段，禁止提交完整报告、账号路径、活动数据、凭据及临时产物。支持显式注册和约定工厂；新增注册模式时补定位器与反例。报告缺失的隐式回调和画面效果仍要追溯。

## 同源构建与发布

在具备本地授权、依赖、`ChatConfig.cs` 和完整 Unity 缓存的工作树内运行。先登记符合工程约束的隔离任务目录 `$task` 和有效清单，`$motion` 指向已验证的运动包。新任务使用空的独立测试数据目录。保持项目规定的 C# 快速编译检查。以下例子使用 PowerShell 7。

~~~powershell
$env:FU_XUAN_DATA = $env:TEMP = $env:TMP = $task
$env:FU_XUAN_NO_CLOUD = '1'
$engine = '.\FuXuanNext\Host\build-engine.ps1'
& $engine -OutputRoot $task -Mode Quick
$tests = & $engine -OutputRoot $task -Mode Tests
$bin = & $engine -OutputRoot $task -Mode Player -MotionSource $motion -TestRun $tests
$env:CEILING_ENGINE = Split-Path $bin -Leaf
python -B scripts/daily/ceiling_run.py $task boot 27 Smoke clean 247 nextflow
if ($LASTEXITCODE) { throw 'Startup did not complete' }
~~~

`Tests` 依次运行独立 `-Verify`、实际 `NEXT_PORTABLE` 条件分族编译、Unity EditMode 和日用决策用例。`Player` 未指定 `-TestRun` 时自动跑一次 Tests。指定时只复用同一任务且源码、配置、内核一致的测试。保留同一任务中的 `next-*`、`engine-*` 证据及冷启动目录，直至验收结束。证据是本地一致性检查，不能对抗主动伪造。独立 CLI、隔离 Player、日用运行和原生交互分开记录。按[整机验收](../../FuXuanNext/architecture/host.md)继续做必要的动作、打断、回退和视觉对照。

提交待发源码后再做只读预检。`$version` 是计划安装的版本号，`$previous` 是本机已有且符合固定摘要的启动器版本目录名。每轮隔离测试用独立标签。下例不安装、不退出进程。

~~~powershell
$hash = git rev-parse --short=8 HEAD
$report = Join-Path $task 'Smoke\runtime-assembly.json'
.\scripts\daily\publish_daily.ps1 -Player "$bin\Player" -Version $version -Hash $hash -NextFlow -QuietStartRelease $previous -AssemblyReport $report -Preflight
~~~

只有另获安装授权后，才可把 `-Preflight` 换为 `-Publish`。两者都重新核对提交、输入、分族检查、执行程序集、启动回执、安装清单和运动包。发布成功后用新包的配置和实际报告更新 `release.json`、说明与职责表。`source` 指向构建时的提交，后续文档提交可有不同编号。重新运行 `status` 和 `check`。曾发布的旧包仍可按[只读命令](../modules/component-runtime.md)核验，不追认旧包具备新流程的证据。
