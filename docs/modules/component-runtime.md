# R33 组件装配与运行核验

## 作用

同一份 Windows 日用程序可以在启动时选定组件组合。新实现可以注册独立的组件名，提供与旧实现相同的具名端口。每个输出端口只允许一个提供者，允许多个读取者。策略只提出计划。打断、窗口注意、工作区让位、身体提交和工具审批保留各自的职责。

源码配置在 [StreamingAssets/Profiles](../../code/desktop_unity/Assets/StreamingAssets/Profiles)。使用 JSON 对象和组件名数组，便于直接审阅差异。安装包读取自身 `DesktopPet_Data/StreamingAssets/Profiles` 下的文件。修改源码目录不会改变已安装的旧程序。

| 配置 | 决策 | 运动 | 适用范围 |
| --- | --- | --- | --- |
| `daily` | M18 主控，Soul 旁观 | M17，M4 后备 | 兼容 R32 日用入口 |
| `soul` | Soul 主控 | M17，M4 后备 | 与 daily 共享桌面输入和让位 |
| `hybrid` | Soul 选意图，M18 协助执行 | M17，M4 后备 | 组合策略 |
| `matching` | M18 和旁观者继续采样 | M4 | 缺少手部目标通道，决策只观察 |
| `standard` | 原标准模式 | 原标准模式 | 普通构建及兼容入口 |
| `palm` | 受限掌中回忆审阅 | 专项审阅 | 仅原有隔离条件触发，禁止附加聊天或工具 |

带 `FX_DAILY` 的构建可用 `DesktopPet.exe -fx-profile daily` 选择日用配置。旧的 `-h42resident -r32daily` 仍有效。保持原有本地模型、禁云、站姿等独立设置。配置名只能使用小写字母开头的安全文件名。插件和模型须已随程序发布。切换配置要重启，旧版本复现还要保留对应代码、权重、Bridge 和角色资源。

## 架构

| 时机 | 输入和输出 | 负责代码 |
| --- | --- | --- |
| 启动、窗口、服务 | 先验证整张图，再按三个时机安装 Unity 组件。单个图只挂载一次 | `DesktopPet`、`ProductComposition`、`FxRuntime` |
| 约 4 Hz 观察 | M15 读取本地信号。撤权后丢弃旧历史并暂停，显式再授权后恢复 | `sense.desktop`、`Model3DRenderer.ScreenAttention` |
| 决策 | 同一份 M18Input 含 DesktopDecisionSample、当次观察和已测得的身体状态 | `world.local`、`resident.decide`、`CompanionRuntime` |
| 提案到执行 | 生活、注意和工作区仍在渲染器内参与仲裁。发往 M17 的最终目标统一经 SubmitBodyGoal | `control.goal`、`body.submit` |
| 逐帧呈现 | 小脑和姿态层继续走 BodyPoseCommit。实际提交后才记录呈现 | `body.commit` |
| 异步结果 | 服务端和本地服务保留原有执行线程。结果状态在主线程合并更新 | `services.results`、`FxRuntime.Report` |

`FxGraph` 按名称和类型配对，检查缺失、重复、环和未经采样的跨时钟依赖。运行时输入只能读取声明过的端口。失败时下游不能再读到该轮之前的值。快时钟可以消费启动阶段的已安装对象。跨轮共享数据由宿主明确采样，避免把前一轮的愿望当作本轮的身体结果。

### 添加可替换实现

在启动装配前通过 `FxRuntime.RegisterComponents` 注册编译进程序的实现，或在对应目录的注册函数中声明。组件须有唯一名称。选择相同域及相同输出名称与类型，声明实际需要的输入。在新配置中用新名称替换原提供者。把两个实现同时写入同一输出会在启动前报错。可参考 [R33RuntimeTests](../../code/desktop_unity/Assets/Editor/Tests/R33RuntimeTests.cs) 的 `PluginReplacementLeavesRestOfGraphUntouched`，它在测试中替换提案生产者并读取新返回值。

现有决策策略通过 `self/strategy` 和 `self/shadow` 组装。Soul 主控配置使用 `observer.none`，防止同一策略同时主控和旁观。当前公共数据仍借用 M18Input、M18Plan 和 M18Goal。运动执行器专有的校准、接触与恢复仍由 M17 适配层处理。M4 能保持感知、观察和基础身体更新，不提供与 M17 等价的全身技能。新增运动后端仍需实现对应的能力适配。

## 核验

Player 在自身数据根目录持续覆写 `runtime-assembly.json`。日用默认位置为 `%LOCALAPPDATA%/FuXuan/DailyData`。报告包含 UTC 时间、程序集 MVID、运行配置、节点顺序、端口、执行计数及有限的状态字段。使用诊断时先检查时间，关机后保留的快照只代表上次运行。

```powershell
python scripts/test/component_runtime_report.py --live --require-activity
```

检查其他构建时传入报告路径，并用 `--profiles` 指定该构建的配置目录。省略 `--live` 可复核历史快照。显式要求 M17 时，退回 M4 会使活动检查失败。保留该差异有助于定位配置与实际能力不一致的原因。

- `components[].runs` 只计成功执行。启动组件通常为 1，不能由此断言它已做成一次任务。
- `signals` 记录最后状态和上报次数。窗口身份只在本地短期几何跟踪中使用。报告不写入标题、键入内容、影像、审批参数或对话。
- 感知 `suppressed` 时没有可用桌面线索。允许安静，不把零偏移当成目标就在手边。
- 让位的 `accepted` 表示请求被接收。停稳后仍须用有效证据确认 `cleared`。仍遮挡且有新输入时只允许一次重选。失效、打断、失败各自结算。
- 工具注册、审批、任务返回、产物存在、用户可见结果分开验证。当前 3D 模式不会借用 2D 认证技能的成功回执。
- 对话和工具执行仍受权限限制。任务轨迹按角色在本机保存，默认不把历史内容附到下一次委托。Bridge 继续持有会话、任务、记忆和世界快照的写权限。迟到结果复核角色与控制代次。

## 迭代和边界

此次以主线为基底，引入日用 R32 运行依赖、相关测试及共用的场景部件。保留独立研究分支和旧实现。当前没有运行中 DLL 热替换，也没有将所有历史分支直接并入日用版。桌面连续体验、真人输入、跨端服务版本和跨日记忆要分别核验。配置不能授权屏幕采集、开启云端、解除工具审批或自动安装版本。
