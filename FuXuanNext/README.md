# FuXuanNext · 独立组件内核

[发布基线](../scripts/governance/release.json) · [组件职责表](../docs/generated/next-components.md) · [开发与核验流程](../docs/governance/next-development.md)

**整机与独立 CLI 分开验证。** [nextflow](../code/desktop_unity/Assets/StreamingAssets/Profiles/nextflow.yaml) 是 R52 使用的整机配置。整机用 `executor.phased` 调度，Unity 负责窗口、角色与身体适配。参见[接入与实机证据](architecture/host.md)、[整机构建](Host/build-engine.ps1)和[行为追溯](../scripts/test/next_trace.py)。

在**仓库根目录**运行 `python -B scripts/governance/next.py status` 检查本机装配，运行 `python -B scripts/governance/next.py check --base origin/main` 检查源码改动。以下独立 CLI 示例在 `FuXuanNext` 目录执行，只能验证离线链路。

**P3.5 已离线验证故障隔离、慢任务与统一提交。** [接入规则与对照结果](architecture/p35.md) · [P3 桌面与活动选择](architecture/p3.md) · [P2 八项估价与回执校验](architecture/p2.md)。独立 CLI 从 YAML 选实例、按端口自动接线、运行固定逻辑时钟并报告真实读写。独立 CLI 不启动桌宠或接管身体、屏幕、服务和记忆。

[设计与 RMCS 对照](architecture/p0.md) · [R51 的 115 个配置项](architecture/inventory.md) · [模块开发规则](../docs/modules/next-kernel.md) · [离线验收记录](architecture/verification.md)

## 复现一次离线对照

在本目录运行 PowerShell。需要 .NET 8 运行时和支持 C# 12 的 Roslyn。此机已用 VS 2022 Community 自带的编译器跑通，无需下载依赖。脚本也提供从已装 SDK 查找编译器的路径，该路径此机未测。可用 `-Compiler` 指定本地 csc.exe 或 csc.dll。验证和盘点另用 Python 3 标准库。

```powershell
# 改为当前任务已登记、未过期的 E 盘目录
$task = 'E:\FuXuanLab\scratch\20270102-NextP35'
$bin = & .\build.ps1 -OutputRoot $task -Verify -AuditR51
dotnet "$bin\Next.Cli.dll" .\Profiles\guarded.yaml --inspect
dotnet "$bin\Next.Cli.dll" .\Profiles\guarded.yaml --ticks 40 --trace
dotnet "$bin\Next.Cli.dll" .\Profiles\desktop.yaml --ticks 48 --trace
dotnet "$bin\Next.Cli.dll" .\Profiles\geometry.yaml --ticks 48 --trace
dotnet "$bin\Next.Cli.dll" .\Profiles\activity.yaml --ticks 24 --trace
dotnet "$bin\Next.Cli.dll" .\Profiles\base.yaml --inspect
dotnet "$bin\Next.Cli.dll" .\Profiles\base.yaml --ticks 24 --trace
dotnet "$bin\Next.Cli.dll" .\Profiles\direct.yaml --ticks 24 --trace
dotnet "$bin\Next.Cli.dll" .\Profiles\outage.yaml --ticks 24 --trace
Get-Content "$bin\results.txt" -Tail 30
```

新任务先按仓库规则在 `E:\FuXuanLab\scratch\<YYYYMMDD>-<任务>` 下写 MANIFEST.json，含 owner、task、created、expires。只使用本次成功返回且带 `COMPLETE` 的新输出目录。脚本不读旧输出，也不部署到日用版。

- [guarded.yaml](Profiles/guarded.yaml) 采用具名故障域，CLI 只报告提案，未绑定真实出口。带模拟身体的正反对照由 `-Verify` 运行。从 `Faults`、`Budgets`、`Exits` 分别查故障、耗时和宿主接收情况。
- 默认编译运行时、契约、目录中各组件族和命令行宿主。
- `-Verify` 增加四个真实编译反例、内核测试和跨进程重放，结果在 `results.txt` 与 `replay.json`。
- `-AuditR51` 独立核对固定基线和九组原始源码依赖，结果在 `legacy-probes/results.json`。同时编译独立的旧版对照程序，结果在 `compare-0.json`。按 [P2 说明](architecture/p2.md) 加 `-ActivityTrace` 可回放隔离轨迹。旧源码只作对照，不进入组件名录。按 [P3 说明](architecture/p3.md) 加 `-WithBodyTrace` 另核对同目录的五项身体字段。
- `--inspect` 只装配，构造函数仅可声明端口。`--trace` 输出每拍 JSON 对象，包含 Tick 与 Publications，末行是运行报告。`--paced` 用墙钟近似限速，默认尽快步进。全部示例都有有限结束时间。

## 读懂基准示例

[base.yaml](Profiles/base.yaml) 把显示端放在清单第一行。真正运行顺序为传感器、策略、模拟显示。基准时钟 120 Hz，各自每 4、2、1 拍运行一次。目标值、请求值、模拟结果是三种不同的值类型。

```text
sensor.observation ─── /local/target ──────▶ policy.target
policy.goal ────────── /display/request ───▶ display.request
display.actual ─────── /display/presented ─▶ policy.last  (上一拍)
```

[direct.yaml](Profiles/direct.yaml) 只改策略类型。第一拍目标为 8，策略直接请求 8，显示端每拍最多移动 2，实际只到了 2。[outage.yaml](Profiles/outage.yaml) 只替换传感器。缺测时旧请求会过期，模拟显示保持位置，乱序数据被拒绝，恢复后从实际位置继续。

从 `Order[].Spec` 看选用的类型、实例与周期，从 `Inputs[].Source` 看实际连接，从 `Reads / Writes / Expired / Rejected / Skipped` 看是否真正流动。`Warnings` 标出本次观察期内从未成功读取、全部跳过及拒收的情况。短窗口里的警告需要结合时长解释。

## 加一个实现

1. 在 `Components/新目录/` 增加一个公开、可无参构造的 Component，目录名用 ASCII 标识符。参考 [Sparse](Components/Replay/Sparse.cs)。同目录属于一个程序集，不同目录不能互相引用实现。
2. 用 `[Export("sensor.example")]` 声明新 ID，在构造函数中用 `In<T>` 和 `Out<T>` 声明端口。保持公共契约和通道才能原位替换。新增共享值类型放到 Contracts。
3. 保留旧清单，新 YAML 只替换相应 type。新源码需要重新编译，已在名录内的版本可直接改配置重启。无需在宿主注册类型、加分支或为每条线写调度代码。
4. 检查连接、实际读写、错序、断流和复位。未读到有效样本时按职责等待、保持或撤回。持续可见的结果要单独测量。

Schema 1 仅支持仓库示例采用的 YAML 子集。根键 schema、tick_hz、components 必填，connections 可省。实例的 type 和 name 必填，period 默认 1。频率和周期取正整数。可选的 `domain` 指定共同停用的组件组，缺省按原规则严格停图。可选的 `budget_us` 指定 Tick 返回后、发布前核对的正整数微秒预算。使用两空格列表、四空格字段、ASCII 标识符与行注释。禁止任意标签、脚本、路径加载、锚点和任意嵌套对象。按通道自动接线，可用下述根级字段为指定输入显式重映射。类型检查和单一来源规则始终生效。

```yaml
connections:
  - [sensor.observation, policy.target]
```

## 范围

组件图在单一线程内步进，后台任务只交换值。装配限制和编译依赖检查不提供恶意代码沙箱。CLI 演示值全是合成数据，默认诊断不复制载荷。不要对生产画面、聊天、记忆或凭据启用载荷跟踪。整机采用 schema 3，保留 R51 作为对照。
