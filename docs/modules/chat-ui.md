# 对话界面 UI — 日用 WebView2 与经典面板

## 2026-12-21 日用版的对话入口

- 日用 Player 使用 F2 打开自带的 WebView2 聊天窗。再按 F2 最小化或恢复同一窗口，保留当前草稿。直接关闭窗口后重开不保证保留未发送文字。Shift + ~ 仍打开经典面板，可访问原有设置和审批功能。其他构建沿用既有热键。
- `RightPanel.WebChat.cs` 只启动同目录下的 `Chat/FuXuan.WebView.exe`。宿主退出时解除关联，Player 退出时关闭宿主。缺少组件或宿主报告初始化失败时退回经典面板。页面由本机 Bridge 服务，窗口参数不含令牌。背景画布聚焦时按约 30 Hz 绘制，离焦时约 15 Hz，隐藏后暂停。这项限制仅作用于装饰。
- `scripts/test/bridge_phase2_desktop.cjs <Player> <宿主> <新隔离目录> --daily-webchat` 使用临时回环端口、合成数据和 `@@view:webchat`，核对开启、认证事件流、最小化与恢复。加 `--local-ollama --default-ollama` 时通过同一会话接口提交合成问候，核对真实的本地推理回包。单独运行无选项的原生宿主套件验证页面交互。两者均不等同于物理 F2 验收。

> **2026-08-16 验证记录**：审批弹窗现统一在 `DrawPanelContent` 的视图分发之后绘制，因此会覆盖会话列表、设置、便签、报告和消耗等外置视图；`ExternalChatWindow.Shutdown()` 通过窗口线程消息执行 `DestroyWindow`，并用 `PostQuitMessage` 结束消息循环，避免 Unity 主线程跨线程销毁窗口。`WindowOverlay` 会按 `FuXuanChatWindowClass` 排除外置窗口，防止延迟重试误加全屏透明置顶样式。`build.ps1 -Quick`、完整构建、EditMode 测试 78/78 和隔离冒烟测试已通过；真实退出崩溃仍需后续运行时观察。

> **2026-08-30～31 节日适配验证**：`HolidayThemeRuntime.ThemeSkin` 统一管理 5 个中国传统节日主题，运行时为 17×24 像素符玄叠加独立配饰，并将 RightPanel、ChatBubble 及子面板切换到各自配色；`@@sim:holiday:*` 命令可在测试模式切换/查询主题。`HolidayFireworksField` 按主题绘制烟花、灯笼、水波、星桥和月兔。万圣节、圣诞节、元旦因不符合当前诗词驱动范围已移出正式主题。Live2D 渲染链路未修改。

> **文档作用**: 本模块文档描述桌宠「交互界面」子系统的**代码真相**——纯 IMGUI 架构（无 UGUI/无 Prefab）、四类界面元素（悬浮球/BallPanel/RightPanel/ChatBubble）、对话核心事件链，以及 17×24 像素符玄 × 对话界面的开源方案可移植汇总（换字体/换头像/加表情差分三件事）。改任何 UI 相关代码前必读。
> **基本架构**: 全部界面为 **IMGUI**（`OnGUI`/`GUI.DrawTexture`，无 UGUI、无 Prefab、无美术贴图管线），视觉元素（圆角气泡/云纹/星点/CRT 扫描线/像素边框）均运行时 `Texture2D.SetPixel` 程序生成。核心：`RightPanel.cs`（终端窗）、`ChatBubble.cs`（头顶气泡）、`ChatManager.cs`（Entry 历史 + SplitSentences 逐句事件）、`AutoChat.cs`（气泡驱动 + 点击本地轻回应）。2026-08-12 起 RightPanel 支持 OpenClaw 任务进度可视化：标题栏状态区（思考中部位）步骤显示 + 模态审批弹窗（todo 5/6）。
> **开发历史迭代**: 2026-08-08 像素化调研（Fusion Pixel 字体/17×24 精灵表/ink 对话引擎）；P0 落地清单（半天）：17×24 头像 + FilterMode.Point + 整数倍绘制 + 程序描边；P1（1 天）：Fusion Pixel 12px + 表情差分 + 气泡小立绘；P2 可选：程序化微动/ink/像素本体模式。
> **编写注意事项**: ①不引入 UI 框架/UGUI/Preafab（架构铁则，ink 除外但 UI 仍自绘）；②像素图只能 ×2/×3/×4 **整数倍**放大 + `FilterMode.Point`，绝不平滑插值；③动态字体 fontSize 用 12/24/36 整数倍；④像素符玄角色版权属米哈游，仅个人自用/学习；⑤OFL-1.1 字体需随包保留许可证文本（`Assets/Resources/Licenses/`）。

---

## 一、文档作用

- **服务对象**: 开发者 + AI 编码代理。任何涉及对话窗口、头顶气泡、输入栏、悬浮球、菜单面板、像素化视觉的改动。
- **回答的问题**:
  - 界面组件有哪些？各自在哪？什么尺寸？
  - 消息流怎么从 ChatManager 到气泡的？~
  - 像素化改造的完整落地清单是什么？成本多少？
  - 引入外部素材的许可约束是什么？
- **关联文档**: `code-truth-architecture.md`（UI 表现层）｜`modules/ai-chat-system.md`（对话核心事件）｜`modules/live2d-rendering.md`（像素模式与本体的关系）｜`modules/action-agent.md`（言出法随触发 UI）

## 二、基本架构

### 2.1 界面元素清单

| 元素 | 触发 | 尺寸 | 功能 |
|------|------|------|------|
| 悬浮球 | 右下角粉✦ | 36×36 | 展开辐射菜单 |
| BallPanel | 点击悬浮球 | 420×580px | 设置/报告/便签 |
| RightPanel | `~`键 / 划过右边缘 | 220px | 聊/设/签/告 + 输入栏 |
| ChatBubble | AI 回复 / 提醒 / 闲话 | 自适应 | 手绘圆角 + 12 星点 |
| 输入栏 | 自动显示 | 固定坐标 | Windows 搜索风格 |

**消息优先级**：High(AI 回复) > Normal(提醒/交互) > Low(闲话/问候)

**OpenClaw 任务进度显示**（2026-08-12，方案七 todo 5/6）：

| 元素 | 位置 | 状态 | 视觉 |
|------|------|------|------|
| 任务步骤 | RightPanel 标题栏状态区（思考中部位，L471-489 附近） | 任务中 | 金色呼吸 `⚙ 第n步: tool summary`（Color(0.95,0.78,0.40)）；状态优先级 **任务步骤 > 思考中 > 就绪** |
| 步骤日志 | 日志区系统行（kind=2） | 新步骤 | `[openclaw] 第n步: tool summary` 灰字追加 |
| 审批弹窗 | OnGUI 末尾模态（最上层） | 待审批 | 全面板 62% 黑色遮罩 + 居中红边（0.85,0.35,0.35）弹窗：命令高亮 + 60s 倒计时自动拒绝 + 三按钮「✓ 允许一次 / ↻ 总是允许 / ✕ 拒绝」 |

**工具执行状态**（2026-09-13）：标题栏直接读取 `ChatManager.RequestStatusText`。本地规划和云端 tool-call 在执行前均调用 `GetToolDisplayName()`，显示“正在搜索文件… / 正在打开文件夹…”等用户可读动作，而非 `search_files` 等内部标识；未知工具保留其名称，便于如实定位问题。

**具身动作终态与隐私开关**（2026-09-25）：`RightPanel.Update()` 增量读取 `Live2DRenderer.BehaviorCoordinator` 的 `request_body_skill` 执行记录，动作进入 `Completed`、`Cancelled`、`Expired` 或 `RecoveryFailed` 时在聊天动态日志按 execution ID 各写一次结果。执行账本裁剪旧终态时，UI 读取 `OldestExecutionIndex` 跳到仍保留的最早索引，避免长期运行反复扫描已删除项。隔离 Player 已验证 m06 的四种回执：正常完成、主动停止、测试推进超时、活动中销毁模型导致恢复失败；禁用再启用及模型自动重建后的新请求均可完成。`关于与数据` 提供默认关闭的前台进程类别统计开关；测试模式可用 `@@privacy:activity:on|off|status` 检查，无需模拟鼠标点击。真实按钮点击尚未做 Player 验收。

> 数据流：`OpenClawBridge` 后台轮询 `RefreshTaskProgress` 写静态原子属性 → RightPanel `Update` 第 4c 步 `CheckOpenClawTaskProgress()`（新步骤写日志、新审批开弹窗 + `_approvalShownAt` 计时、60s 超时 `AutoDenyApproval`）→ 按钮调 `ResolveApproval(decision)`（用 `ActiveTaskId`→`LastTaskId` 兜底）→ `ApproveTaskAsync` POST 回执。任务结束自动关弹窗、清 `PendingApproval`。

### 2.2 对话核心事件链

| 组件 | 文件 | 说明 |
|------|------|------|
| 头顶悬浮气泡 | `ChatBubble.cs` | 单条消息，跟随桌宠世界坐标，圆角+尾巴+云纹+星点，无头像 |
| 终端聊天窗口 | `RightPanel.cs` | "符玄@太卜司" 终端窗，QQ 式左右气泡列表 + 输入框 |
| 对话核心 | `ChatManager.cs` | `Entry{role,content}` 历史，`SplitSentences` 逐句 + `OnSentenceChanged` 事件 |
| 气泡驱动 | `AutoChat.cs` | `OnNewReply`/`OnSentenceChanged`/`OnRequestError` → 驱动气泡逐句播放 |
| 点击本地轻回应 | `AutoChat.cs` + `ChatBubble.cs` | `DragHandler.OnPetClicked` → `AutoChat.HandleClick()`：普通点击只播本地短句（`clickLightResponses`，Low 优先级，`clickLightResponseDuration`），**不调用 `ChatManager.SendMessage`、不写会话记录、不请求任何 LLM**；沿用 `interactionCooldown` 与 `_lastInteractionTime`，在播气泡/正在回复/动作锁（`IsActionLocked`/`IsAiControlLocked`）期间让位 |

### V1 头顶气泡共用呈现

- `ChatBubble` 保留现有的提醒、审批和回复入口。3D 本地台词向同一组件提供 `DialoguePerformance`，气泡读取可见文本和透明度，嘴型读取同一时序的形态权重。标点暂停和末字闭口由同一状态推进，文本在末字后继续停留供阅读。
- 原有高优先级提示可以占用气泡，此时本地表情与口型淡出。被抓取或再次呼唤时，现有气泡同帧接收取消或替换后的状态。
- Windows Player 将原有 IMGUI 气泡绘制到局部 RT，再用 `NativeLive2DOverlay` 显示。`DialogueBubbleView.cs` 及其 `.meta` 已移除。
- **2026-12-01 高分屏排版与字体可读性验证**：`ChatBubble.cs` 已改为按整句预测量自适应宽高（短句紧凑单行水平垂直居中，长句按约角色宽 1.75 倍上限自动折行并严格对称上下 Padding 10~12px / 左右 16~20px，多行块垂直居中且打字机输出零跳动；移除 `ExpressionProfile.bubbleHeight` 刚性底高下限）；字号随 DPI/分辨率/角色缩放自适应（`ExpressionProfile.asset` 基准字号 `17`，2560×1600 实测 `26px`），优先选用 `customFont` 资产替换入口、缺省回退清晰系统中文字体（`Microsoft YaHei UI` 等），外框、圆角和尾标使用 SDF 抗锯齿，降低外围星点、角饰与多行时顶部装饰线的亮度，叠加柔暖白文字轻投影。测试模式新增 `@@sim:bubble:<文本>` / `@@sim:bubble:clear` / `@@sim:bubble-snapshot:<名>`；`build.ps1 -RunTests`（P0-4 独立提交时 468 项，464 通过、4 跳过、0 失败，`ChatBubbleLayoutTests` 两项通过）与 1:1 原像素实机截图（`logs/build/goal_audit/m5a1-bubble-closeup.png`）已验证。

### 2.3 像素头像（RightPanel）

`DrawMascotAvatar()` 统一使用 `GetActiveMascotTex()` 的 17×24 像素立绘（眨眼/表情差分优先）；无可用差分时才回退到 `LoadPixelFx()`。`LoadPixelFx()` 优先加载 `Resources/PixelFuXuan_17x24` 并强制 `FilterMode.Point` 与 `Clamp`，旧 `PixelFuXuan` 仅作为 Point 采样的兼容回退，最后才使用代码生成占位头像。

| 位置 | 尺寸 | 绘制方式 |
|------|------|----------|
| 标题栏 | 34×48 | 竖长像素立绘 + 状态/卦象装饰避让 |
| 消息列表（符玄气泡旁） | 34×48 | 与用户方形头像区分，按立绘高度参与行高计算 |
| 输入框最左 | 34×48 | 立绘比例，不压缩输入区域 |
| 会话列表 / 侧栏 | 51×72 / 34×48 | 同一头像渲染和像素边框 |

非端午主题使用深色半透明底、紫色像素边和对角高光；端午主题仍沿用自己的主题边框。所有头像以 `ScaleMode.ScaleToFit` 绘制，避免正方形裁切与平滑插值造成的风格割裂。

### 2.4 现有像素基建（可复用，勿重复造）

- `DrawPixelRect()`（L1000）：2px 紫硬边 + 四角加粗
- `GenPixelFx(scale)`（L1173）：代码生成像素小人（`FilterMode.Point`）
- `_scanlineTex`、`_titleBarPixelTex`、`_inputBarPixelTex`：CRT/像素渐变
- 头像资源：`Resources/PixelFuXuan*.png` 系列 + 8 张 `candidate_texture_*.png`

### 2.5 17×24 像素角色定位

宽高比 ≈ 0.71（瘦高站立半身），GBA 角色 / Shimeji / Undertale 风格。
- **主用途** → 对话头像（消息列表/输入框/头顶气泡小立绘），×2/×3 整数倍放大锐利
- **次用途** → 桌宠本体（需 ×5~×6 放大，且与 Live2D 是两种美术，建议先做头像，本体切换做成可选项）
- 建议补 2~4 帧：眨眼/说话口型/点头，共用同一精灵表

### 2.6 QQ 式两级界面（会话列表 ⇄ 聊天，2026-08-13）

**视图模型**：`PanelView` 枚举（`SessionList`=第一级窄条会话列表 / `Chat`=第二级展开）。热键打开**默认落 SessionList**（`Toggle()` 强制），双击会话条目进 `Chat`，◀ 返回收窄，✕ 关闭。

**尺寸常量**（QQ Win32 实测 324×846 窄条为基准，**边长 ×1.5** 放大）：

| 常量 | 值 | 含义 |
|------|-----|------|
| `SESSION_LIST_W/H` | 486 × 1269 | 第一级窄条（324×1.5 / 846×1.5） |
| `CHAT_PANEL_W/H` | 1290 × 1269 | 第二级展开（420 + 870） |
| `SIDEBAR_W` | 420 | 第二级左侧会话栏（280×1.5） |
| `MIN_PANEL_W` | 300 | 拖拽最小宽度下限 |

**视图分发**（OnGUI 顶部，RightPanel L652-660）：SessionList 直接 `DrawSessionListView` 并 return；Chat 先 `DrawSessionSidebar(px,py,SIDEBAR_W,ph,mp)` 画左会话栏，**然后 `px += SIDEBAR_W; pw -= SIDEBAR_W`** 把聊天区整体右移 420px（⚠️ 第二级拖拽必须意识到 px 已偏移，见下方拖拽修复）。

**布局细节**：第一级标题栏 76px（头像 48 + 状态 + 时间 + ✕）+ 搜索胶囊 48px + 会话列表（滚动 itemH=96, av=60）+ 底部工具 50px；第二级左栏标题 30px、itemH=84、av=54、单击切换 `_activeSession`；聊天标题栏 titleH=54（◀ backRect 34×34、头像 42、状态/卦象、字体按钮 40×34、✕ 32+）。

**字体 QQ 化**：Microsoft YaHei（`_monoFont`），标题 19 / 状态 17 / 时间 17 / 工具按钮 18 / 日志 18 / 气泡 17（padding 12,12,10,10）/ 输入 18 / 提示 20。字体档位按钮（A→A2→A3→A4，`CycleFontScale`）在标题栏时间左侧。

**窗口尺寸切换**：`ApplyViewSize()` 按视图切宽（486⇄1290），**左上角保持**，超界自动收拢（`Mathf.Min` 夹到屏内），打 `视图切换 → {视图}，窗口={w}x{h} @ ({x},{y})` 日志（自动化验证靠它读窗口位置）。

**★ 拖拽实现与坑（2026-08-13 修复验证）**：

| 位置 | 代码 | 说明 |
|------|------|------|
| 第一级标题栏 | `_dragOffset = mp - new Vector2(px, py)` | px/py 即窗口原点（未偏移），正确 |
| 第二级标题栏 | `_dragOffset = mp - new Vector2(_panelRect.x, _panelRect.y)` | ⚠️ **必须用窗口原点**——此处 px 已被 `+= SIDEBAR_W` 右移 420px，若用 `new Vector2(px, py)` 会把 420px 混入偏移，窗口固定在离鼠标点击点 420px 处拖动（用户报的「固定在离边框多远的地方」bug 根因） |
| 防误触 | `!closeRect.Contains(mp) && !backRect.Contains(mp) && !fontBtnRect.Contains(mp)` | 拖标题栏时排除 ✕ / ◀ 返回 / 字体按钮 |
| 防吸鼠标 | MouseUp 复位 `_isDragging=false; _isResizing=false`（两个视图都要）+ Update 中 `!Input.GetMouseButton(0)` 强制结束 | 漏复位会导致窗口一直吸在鼠标上 |

拖拽更新在 `Update`（L317-336）：`newPos = mp - _dragOffset`，`Mathf.Clamp` 到屏内后写 `_panelRect.x/y`。**验证**：Chat @ (1037,166) 拖标题栏 (1300,190)→(1200,290)，`_dragOffset=(263,24)`，终点精确落 (937,266)（与理论值一致，跟手无偏移）。

### 2.7 设置/便签/报告页内子面板 + 淡入淡出 + 工具提示（2026-08-13）

**遗留面板依赖收口（2026-11-08）**：BallPanel.Start 只读取既有 ReminderManager，不再自建持久化服务。产品装配与 PanelType/DragHandler 兼容保留，独立旧宿主须显式提供提醒服务。独立 main 后续工程 Quick、EditMode 387 项（383 通过 / 0 失败 / 4 跳过）、新 Player 与隔离启动通过；遗留 GUI 和外部宿主未验证，见 [依赖记录](../evidence/legacy-panel-dependency-20261108.md)。

**子面板页内化**：设置/便签/报告/消耗/忆境不再开独立的灰色 BallPanel 窗口，而是在 RightPanel 对话框内以 860×900 子面板视图呈现（`SUB_PANEL_W/H`）。新增 `PanelView.Settings / Reminders / Report / Usage / Memory` 视图 + `IsSubPanelView()` 判断，由 `OpenSubPanel(BallPanel.PanelType)` 打开（记录 `_prevView` 供 ◀ 返回），`BackFromSubPanel()` 返回来源视图。BallPanel.cs 保留仅用于 `DragHandler` 兼容与 `PanelType` 枚举。

**三个子面板内容**：- **设置（DrawSettingsSubPanel）**：⚙任务权重 5 行（`DrawWeightRowGui`，读写 `DesktopPet` 的 taskWeight 字段，✓应用权重即时生效）+ 📦预设（好动 3,3,3,3,1 / 均衡 2,2,2,2,2 / 安静 1,1,1,1,6）+ 💾持久化（💿保存配置 / 🗑清空忆境，走 PetConfig/PetMemory）；
- **报告（DrawReportSubPanel）**：🔄刷新 / 📋复制 + `MotionMemoryManager.Instance.GetStatistics()` 统计展示（try/catch 兜底空数据）；
- **便签（DrawRemindersSubPanel）**：✚新建（文本 + 时间输入）/ 🔄刷新 / ✅已完成⇄⏳看待办切换 / 列表项 MarkDone / DeleteReminder。

**提醒状态发布收口（2026-11-08）**：ReminderManager 移除三条托盘刷新自订阅，改由 NotifyDataChanged 更新托盘；新增/手动完成不再各重复刷新两次。自动一次性完成、重复提醒推进均在共同保存点发布 DataChanged，错过归档按批次发布，公开 Added/Done/Due 语义保留；删除无用聊天依赖。当前混合工作区 Quick、EditMode（463 总数 / 459 通过 / 0 失败 / 4 跳过）、临时 Player 及隔离启动通过；真实到期投递、托盘显示及独立提交树未验证，见 [状态发布证据](../evidence/reminder-state-publication-20261108.md)。
- **消耗（DrawUsageSubPanel，2026-08-15）**：💰 Token 统计——近 1 小时 + 累计两个口径（调用次数/输入输出 tokens/缓存命中率/估算费用）+「来源明细」（chat/motion/idle/weather/reflect/glm/local 分源）。数据源 `UsageStats.cs`（内存近期窗口，`ApiClient.ExtractUsageSummary` 每次带 usage 的响应自动 `Record`）+ `UsageLogger.cs`（JSONL 持久化 `DataRoot/usage_log.jsonl`，启动时 `LoadHistoryIntoUsageStats` 回填跨重启累计，2MB/2 万行封顶）；本地 Ollama 不计费（src=local cost=0）。价格常量 DeepSeek 非高峰价 ¥2/0.5/3 每 M 可调。测试命令 `@@view:usage`。
- **忆境（DrawMemorySubPanel，2026-08-21）**：🧠 只读展示核心事实与长期记忆元数据（来源/重要度/可信度/访问次数/过期状态）；「清理过期」安全移除已过期条目；「清空忆境」二次确认后清空记忆数据。测试命令 `@@view:memory`。

**淡入淡出**：`_isOpen / _closing / _animAlpha / _panelTint`（每帧 `GUI.color = _panelTint` 施加全局透明度），`FADE_SPEED=5f`；Update 中推进 alpha，`_closing && _animAlpha<=0.001f` 时隐藏面板；`Toggle()` 第二次按下取消淡出，`Close()` 置 `_closing=true`。**坑**：① 绘制星星/拖尾等自设颜色的代码必须显式 `* _animAlpha`（它们覆盖 `GUI.color`）；② 任何 `GUI.color` 赋值后须在分支结束/OnGUI 末尾恢复 `Color.white`，否则全局淡入淡出失效。

**工具提示（hover tooltip）**：鼠标悬停工具行「设/签/告/耗」按钮时右侧浮出说明文字（工具按钮行 `toolY = py + ph - 76`，btnRect 高 50，实际 y≈1276-1326）。

**★ 终端测试链路（铁律 §6.6）**：UI 自动化不依赖模拟鼠标点击。`CheckTestInbox()` 在测试模式（`D:\DesktopPetData\.test_mode` 存在）下每 0.25s 轮询 `D:\DesktopPetData\inbox.txt`：

| 命令 | 效果 |
|------|------|
| `@@view:settings\|reminders\|report\|usage\|memory` | 打开对应页内子面板（usage=Token 消耗统计，memory=忆境治理） |
| `@@view:chat` | 切聊天视图（无会话时建默认会话） |
| `@@view:list` | 切回会话列表 |
| `@@view:back` | 子面板 ◀ 返回来源视图 |
| `@@view:open\|close` | 打开 / 淡出关闭面板 |
| `@@view:external\|embed` | 进入 / 退出独立面板窗口（等价标题栏 ⧉ 按钮） |
| `@@view:extclick:x,y[,dbl]` | 模拟独立窗口点击（坐标=面板逻辑坐标；dbl=true 双击） |
| `@@approval:命令` | 注入 OpenClaw 审批弹窗（仅测试模式） |
| `@@emote:xxx` | 注入表情（不走 LLM） |
| `@@sim:model-snapshot` | 保存 Live2D 叠加 RT 快照，确认模型相机实际渲染（仅测试模式） |
| `@@sim:screen-snapshot` | 保存 Unity 最终帧，确认透明桌面中的 Live2D 已进入最终画面（仅测试模式） |
| 其他文本 | 作为用户消息发送（走 LLM）；工具验收可直接写入“请搜索项目里的 README.md 文件”“请打开桌面文件夹”等自然语言 |

轮询与 `@@view`、`@@approval`、`@@emote` 处理位于 `RightPanel.TestInbox.cs`。`@@sim` / `@@input` 由 `RuntimeInputSimulator.Core.cs` 按原顺序分发到各命令域，截图命令在 `RuntimeInputSimulator.UI.cs`。未知视图仍由 `HandleTestViewCommand()` 记录警告，命令执行留痕 `[TestInbox] @@view 命令: xxx` 于 Player.log。**新增 UI 视图/按钮时必须在命令表中补等价命令。**

2026-09-12 的本地工具验收使用上述“其他文本”路径，而不是模拟鼠标：隔离 `FU_XUAN_DATA` 下搜索项目 README 必须留下 `search_files` 结果，打开桌面必须留下 `open_folder` 结果；脚本只管理自己启动的 PID，并检查正式数据文件未被改动。

### 2.9 面板整体外置独立窗口（2026-08-16，大工程 Phase A1-A5）— QQ 式可被遮挡

**背景**：用户要求 `~` 唤出的整个面板「不需要始终置顶，按 QQ 那样可被其他窗口遮挡」，桌宠本体（透明窗）保持置顶不变。方案：**原生 Win32 普通窗口**承载整个面板（所有视图），与桌宠窗口解耦——「普通窗口外壳 + Unity 渲染引擎 + 原生交互层」。

**架构**（`ExternalChatWindow.cs`，静态类 + 后台 STA 线程；`RightPanel` 外部模式状态机）：

| 环节 | 实现 | 说明 |
|------|------|------|
| 窗口 | `CreateWindowExW` + `RegisterClassW`（**非置顶** `WS_OVERLAPPEDWINDOW`，无 `WS_EX_TOPMOST`） | 可拖动/可遮挡/可最小化/可缩放，标准标题栏，标题「符玄 · 太卜司」 |
| 线程 | 后台线程 `FuXuanChatWindow`（STA + `GetMessageW` 消息循环） | 不阻塞 Unity 主线程 |
| 渲染桥 | 整个面板 → `DrawExternalPanelToTexture()`：IMGUI → RenderTexture（尺寸=当前视图）→ AsyncGPUReadback BGRA → `SetBuffer` → `WM_PAINT` `SetDIBitsToDevice`；外置性能档位 High/Normal/Low 为 60/45/30 FPS | **所有视图**（会话列表/聊天/设置/便签/报告/消耗/忆境）渲染；`ValidateRect` 防风暴 |
| 尺寸 | `SetSize`/`ApplyClientSize`：客户区与 RT 1:1（`AdjustWindowRectEx` 边框补偿），随视图切换（486/1290/860 逻辑宽） | 客户区=面板逻辑尺寸 |
| 位置 | `WM_EXITSIZEMOVE`/关闭时 `PlayerPrefs` 记忆，重开恢复（屏幕外校正） | 重启保持位置 |
| 交互 | **手动命中表**（IMGUI `Event.current` 无法注入，故 `_extHitZones`：渲染时登记矩形+动作，每帧重建）；`WM_LBUTTONDOWN/DBLCLK` → 物理坐标×DPI 比例 → 逻辑面板坐标 → `MainThreadDispatcher` → `HandleExternalInput` 查表执行 | 会话双击/按钮/滚动条 |
| 输入 | 原生 EDIT（IDC_EDIT=101）+ 发送（IDC_SEND=102），`ShowInputBar` 显隐；点输入区唤起聚焦 | 中文不乱码（CharSet.Unicode） |
| 审批 | `DrawApprovalDialog` 外置渲染，模态（打开时清空下层命中区，只留三按钮）；`@@approval:` 测试注入 | 安全操作仍须人工确认 |
| 关闭 | ✕（`WM_CLOSE`）= 隐藏 + 主线程 `OnClosed` → `DisableExternalMode` 退回内嵌 | 窗口生命周期归 Unity 管 |

**状态切换**：标题栏 ⧉ 按钮 / `@@view:external` → `EnableExternalMode()`；`@@view:embed` / ✕ → `DisableExternalMode()`。外部模式激活时 OnGUI 改画到 RenderTexture（`_externalRender` 抑制屏幕事件处理），屏幕不再画面板。

**测试链路**（铁律 §6.6 终端驱动，`scripts/test/smoke/runtime_smoke.cjs` 已覆盖）：
- `@@view:external|embed` — 进出外置面板
- `@@view:extclick:x,y[,dbl]` — 模拟外部点击（坐标=面板逻辑坐标，非屏幕坐标）
- `@@approval:命令` — 注入审批弹窗（`OpenClawBridge.InjectTestApproval`，仅测试模式）

**★ 已踩的坑（真机验证）**：

1. `GetModuleHandleW` 在 **kernel32.dll**（不是 user32.dll）→ `EntryPointNotFoundException`；
2. `RegisterClassExW` 收 `WNDCLASSEX`（首字段 cbSize），传 `WNDCLASS` 结构会失败 → 改用 `RegisterClassW`；
3. `PAINTSTRUCT` 含 `System.Drawing.Rectangle` 不可封送（`BeginPaint` 包装层 NRE）→ 改用 `GetDC`/`ReleaseDC` + `ValidateRect` 直接画；
4. **`Show()` 必须先赋值尺寸再 `EnsureCreated()`**——窗口线程按当时的 `_width/_height` 建窗，后赋值会丢高度；
5. `GetWindowTextW`/`SetWindowTextW` 必须 `CharSet.Unicode`，否则中文经 ANSI 封送变乱码；
6. `MainThreadDispatcher` 必须随 `DesktopPet` 自动挂载，否则窗口线程回调进队列没人排空，发送静默丢失；
7. **外置点击坐标是物理像素，命中表是逻辑像素**——144 DPI 下必须 ×(逻辑/物理) 比例换算，否则点击错位（命中表坐标系=面板逻辑坐标）；
8. **审批弹窗模态**：外置渲染时打开弹窗必须 `_extHitZones.Clear()`，否则下层视图按钮仍可点（模态被破坏）；
9. 会话列表/便签滚动列表的命中矩形须加滚动偏移补偿（`+viewRect - scrollPos`）；
10. `@@view:extclick:` 是**带参数命令**，不能放 switch 精确匹配，须 `StartsWith("extclick:")` 前缀匹配。

**验证标准**（`runtime_smoke.cjs` 已含 external/embed/extclick/approval 链路 + 交互闭环标记）：窗口可见且 `exStyle` 无 0x8（非置顶）；桌宠主窗仍带 `WS_EX_TOPMOST`；导航闭环（会话双击→聊天→设置→返回）命中；审批模态拦截+按钮执行；中文发送不乱码；窗口尺寸随视图变化；位置记忆生效。手动验证用 Win32 枚举（`EnumWindows` 找 `FuXuanChatWindowClass` + `GetDlgItem` + `SendMessageW`），不移动真实鼠标。



### 2.8 RightPanel 拆分（2026-08-14，文件 3520 → 1666 行）

`RightPanel.cs` 曾为 3,520 行全项目第二大文件，按职责拆分为 **1 主文件 + 3 分部文件**（全部保持行为逐字节不变，EditMode 78/78 验证通过）：

| 文件 | 行数 | 职责 |
|---|---|---|
| `RightPanel.cs` | 1,666 | 主控：生命周期/状态机/视图分发/样式初始化/像素头像/审批弹窗 |
| `RightPanel.ChatView.cs` | 657 | 分部（partial）：会话字段 + `DrawChatArea`（聊天区整体）+ 会话列表/侧栏/刷新 |
| `RightPanel.SubPanels.cs` | 573 | 分部（partial）：子面板（设置/便签/报告）+ `InitSubPanelStyles` |
| `UiTextureFactory.cs` | 413 | **独立静态类**：17 个纹理生成函数（圆角/渐变/云纹/星空/太极/六芒星/气泡） |
| `StarField.cs` | 272 | **独立类**：星空系统（分层星点/流星拖尾），`_animAlpha` 改为参数传入 |

**拆分要点**：
- 纯静态纹理生成 → `UiTextureFactory`（public static class，调用点加前缀）
- 自包含状态的星空 → `StarField`（`Init(seed)` / `UpdateStarMotion()` / `DrawStars(..., animAlpha)`）
- 强耦合实例状态的子面板/聊天区 → **partial class**（跨文件共用私有成员，零风险）
- 坑：聊天区提取时 `bgRect`（OnGUI 局部变量）被带入，改用等价字段 `_panelRect`（语义=窗口矩形）；新文件 `.meta` 由 Unity 首次编译自动生成
- **坑（2026-08-14 真机验证发现）**：`StarField _starField` 字段拆分后必须**实例化**（`= new StarField()`）。漏了会引发双重故障：① `InitStyles` 内 `_starField.Init(42)` 首帧 NRE，且 `_stylesReady=true` 在抛异常**之前**已置位 → 900 行后全部样式/纹理永不创建（半初始化锁定）；② 面板打开后 `_starField.UpdateStarMotion()` 每帧 NRE，OnGUI 在视图分发前中断 → 面板只剩背景、列表/聊天/输入框不渲染。EditMode（nographics）跑不到 OnGUI 测不出，**必须真机开面板验证**（`@@view:open` 后查 Player.log 无 `NullReferenceException` 洪流）

### 2.9 星空动画更新边界（2026-08-29）

`StarField` 的运动状态现在由 `RightPanel.Update()` 每帧驱动，`OnGUI()` / `DrawPanelContent()` 只负责读取状态并绘制星点。这样可以避免 IMGUI 在同一帧触发多次 `Layout`/`Repaint` 时重复推进动画，保证星空速度不随绘制事件数量变化；面板关闭时不推进星空状态。

本轮验证：`build.ps1 -Quick`、完整 `build.ps1` 和隔离 `runtime_smoke.cjs --verbose` 均通过；外置面板、多视图命令链路正常，无 NRE，生产记忆零污染。星空改动的实际 CPU/GPU 收益仍需后续可见播放器 Profiling。

### 2.10 模型设置页（2026-08-21）

模型页沿用同一套 IMGUI/外置 RenderTexture 渲染链，不新增 UGUI 或独立原生设置窗口：

- 入口：设置页的「AI 模型设置」按钮；测试链路为 `@@view:model`。
- 左侧：聊天模型选项栏，应用时只调用 `LocalLLMClient.SetChatModel`，动作模型仍保持轻量配置。
- 右侧：`qwen3:8b` 使用 `LocalModelDemoData` 的真实隔离基准样例；其他本地模型切换后使用同一组问题实时生成自己的样例，显示回复、耗时、字数和规则评分；未完成前不复用其他模型文本，样例不进入忆境。
- 模型策略：设置页显示当前模型的温度、输出预算、超时和上下文档位；实际聊天与样例生成共用 `LocalChatModelProfiles`，保证用户看到的样例参数与真实对话一致。
- 云端：当前为锁定占位，明确提示 API Key 安全工作未完成，避免把密钥输入框直接放入 IMGUI 并误写日志。
- 返回：模型页从设置页进入时支持一层嵌套返回；返回后会清除旧来源，避免重复点击一直停留在设置页。
- 外置交互：模型选项、样例标签和应用按钮均登记 `RegisterExtHit`；页面切换后的首击由外置坐标兜底并在命中表更新后回放，避免切页瞬间点击无效。
- 字体层级：模型页使用专用 15/14/11 号样式，标题、选项、回复正文和说明文字分层，避免复用任务页大字号造成重叠。

## 三、开发历史迭代

| 版本 | 日期 | 变更 |
|------|------|------|
| — | — | 纯 IMGUI 界面 + 程序生成视觉（圆角/云纹/星点/CRT） |
| `feat(chat)` | 2026-10-12 | **普通点击改为本地轻回应**：`AutoChat.HandleClick()` 不再调用 `ChatManager.SendMessage`（原「戳戳额头」注入删除），改为播一句本地短句（`clickLightResponses` 顺序轮换、Low 优先级、默认 3s、可关 `clickLightResponseEnabled`），沿用既有 `interactionCooldown`(20s) 与 `_lastInteractionTime`；在播气泡 / 正在回复 / 动作锁（`IsActionLocked`/`IsAiControlLocked`）期间让位，连点不刷屏、不排队、不延长、不补播。待工具审批分支（点击=确认，ESC=拒绝，60s 超时）语义不变；拖拽自动聊天策略本轮未改造。验证：EditMode `ClickLightResponseTests`(12 用例) 与隔离运行时 `scripts/test/click_light_response_drive.cjs` 全通过（failed=0）；实际桌宠尺寸下的真人自然度未验证。 |
| `fix(chat)` | 2026-09-11 | 聊天标题、消息、输入框和会话列表统一改用 17×24 像素立绘比例；默认头像取消 Bilinear 高清图路径，统一 Point 采样与像素边框。Quick、隔离 EditMode、隔离运行时冒烟及聊天截图验证通过。 |
| N40 | 2026-08-08 | 17×24 像素化调研完成（`pixel-dialogue-optimization.md`）：开源方案汇总 + P0/P1/P2 落地清单 |
| 2026-08-12 | **OpenClaw 任务可视化**（方案七）：标题栏状态区步骤显示（金色呼吸，优先级 任务>思考中>就绪）+ 日志区 `[openclaw]` 系统行 + 模态审批弹窗（红边三按钮，60s 自动拒绝，`DrawApprovalDialog`） |
| 2026-08-13 | **QQ 式两级界面**：热键打开默认「会话列表」窄条（第一级），双击条目展开「左会话栏+右聊天区」（第二级），◀ 返回收窄；尺寸按 QQ 实测 324×846 基准 **1.5 倍放大**（486×1269 / 1290×1269 / SIDEBAR_W=420），字体全量 QQ 化（Microsoft YaHei，标题 19 / 气泡 17 / 输入 18）；**修复第二级拖拽偏移 bug**（`_dragOffset` 改用窗口原点 `_panelRect` 计算，排除 ✕/◀/字体按钮误触，MouseUp 复位 + Update 防吸保险），拖拽跟手验证通过 |
| 2026-08-15 | **独立聊天窗口（大工程 Phase 1）**：原生 Win32 窗口（非置顶、可被遮挡、QQ 式）+ IMGUI→RenderTexture→BGRA 像素桥 + 原生 EDIT 输入 + 发送按钮 → `MainThreadDispatcher` → `ChatManager`；标题栏 ⧉ 切换 + `@@view:external/embed` 终端命令；桌宠主窗保持置顶不变。详见 §2.9 |
| 2026-08-16 | **面板整体外置（大工程 Phase A1-A5）**：整个 `~` 面板（全部视图）搬入独立普通窗口——渲染桥扩展为整面板（`DrawPanelContent` 双模式共用）、标准窗口行为（非置顶/拖动/缩放/位置记忆）、手动命中表交互（会话双击/按钮/滚动/审批三按钮，DPI 坐标换算 + 模态清空）、原生 EDIT 输入唤起；新增 `@@view:extclick`/`@@approval` 测试链路。详见 §2.9 |
| 2026-08-21 | **外置 UI 升帧**：打开外置聊天窗口时 `PerformanceMonitor` 临时切换为 High/Normal/Low = 60/45/30 FPS，关闭后当时恢复后台 30/24/15 FPS；2026-08-29 Live2D 局部 RT 优化后，后台目标调整为 60/45/30 FPS；高负载仍允许自动降档，RenderTexture 推送频率跟随当前档位。 |
| 2026-08-21 | **模型设置页**：增加聊天模型独立选择、真实本地生成样例和云端安全占位；新增 `@@view:model` 冒烟路径，修复嵌套子面板返回状态未清理问题。 |
| 2026-08-21 | **模型页交互与排版修复**：补齐外置命中区、切页首击暂存/坐标兜底；模型页改用专用字体层级；冒烟测试实际点击模型、样例和应用按钮。 |

### 像素化落地清单（按成本排序，2026-08-08）

| 阶段 | 内容 | 工作量 |
|------|------|--------|
| **P0** | ①新增 `Resources/PixelFuXuan_17x24.png`（LoadPixelFx 优先加载 + FilterMode.Point）②三处头像整数倍绘制（标题栏 ×1 居中 / 消息列表 ×2 / 输入框 ×2）③程序描边 `GenOutline` 替换黑方块底衬 | 半天 |
| **P1** | ④Fusion Pixel 12px 进 Resources（GUIStyle 赋 font，fontSize 12/24 整数倍）⑤表情差分 2~4 帧（OnRequestStarted→思考中 / OnNewReply→开心 / OnRequestError→困惑）⑥头顶气泡加小符玄（sin 呼吸浮动 y ±2px） | 1 天 |
| **P2** | ⑦程序化微动动画（正弦浮动/2° 倾斜/两帧眨眼）⑧ink 接入本地对话（`戳戳额头`等，UI 仍自绘）⑨像素本体模式（×5 放大 + Shimeji 式状态机） | 以后再说 |

### 开源方案选型（可移植性排序）

| 方案 | 选型 | 理由 |
|------|------|------|
| 像素字体 | **Fusion Pixel 12px 等宽**（`TakWolf/fusion-pixel-font`，OFL-1.1） | 泛中日韩、等宽/比例双模式、OTF 放 Resources 即用 |
| 精灵表工具 | Aseprite / LibreSprite（GPLv2 仅作编辑工具） | 导出 17×24*N 精灵表 + FilterMode.Point |
| 放大算法 | xBRZ / HQ4X（仅 ≥5 倍且嫌锯齿时） | 聊胜于无 |
| 对话引擎 | **ink / ink-unity-integration**（MIT） | 纯 C# DLL 当对话状态机，UI 完全自绘（OnGUI 不用动） |
| 桌宠状态机参考 | Shimeji（kilkakon/shimeji-windows） | 闲逛/拖拽/群聚状态划分可抄 |
| 像素 UI 包 | **跳过** | 气泡/边框程序生成且风格已统一，外部贴图破坏一致性 |

## 四、编写注意事项

1. **架构铁则**：本项目是**纯 IMGUI**（OnGUI/GUI.DrawTexture），**不引入 UGUI/Preafab/UI 框架**；ink 是例外（只当对话状态机，UI 仍自绘），Yarn Spinner/Fungus 强依赖 UGUI **不用**
2. **像素放大铁律**：17×24 只能 ×2/×3/×4 **整数倍**放大（34×48 / 51×72 / 68×96）+ `FilterMode.Point` 最近邻，**绝不平滑插值**（Bilinear = 糊）
3. **字体整数倍**：动态字体 `GUIStyle.fontSize` 用 12/24/36 整数倍，配合 IMGUI 屏幕像素对齐天然锐利；推荐 Fusion Pixel 12px 等宽（与 `_monoFont` 终端排版一致）
4. **许可合规**：Fusion Pixel/Zpix/Ark/Fusion Bold 为 OFL-1.1（可免费商用、可嵌入游戏，**必须随包保留 OFL 许可证文本**放 `Assets/Resources/Licenses/`）；17×24 像素符玄角色版权属米哈游（**仅限个人自用/学习**，同人分发注意合规）；AI 生成像素画建议人工修一遍
5. **头像三处引用**：`LoadPixelFx()`（RightPanel L1159）是三处头像唯一入口，改头像资源只动这里；`GenPixelFx`/`DrawPixelRect` 是已有基建，勿重复造
6. **测试模式**：UI 自动化测试须开 `.test_mode`，且注意 `LogAssert.Expect` 声明预期日志（Unity 把 Error/Warning 计为失败）
7. **消息优先级**：新增 UI 弹出类型时遵循 High(AI 回复) > Normal(提醒/交互) > Low(闲话/问候)，防止闲话打断重要回复
## 五、2026-08-17 修复阶段回归

- 外置窗口使用真实鼠标坐标驱动 IMGUI hover，发送按钮与工具按钮提示可在外置窗口显示。
- 原生输入控件保留用于键盘输入，但原生黑色发送按钮始终隐藏，避免覆盖 Unity 绘制的输入栏。
- 符玄小人注册到外置窗口命中表，点击互动在内嵌和外置两种模式保持一致。
- 修复阶段通过 `--ollama`、`--local` 或 `FU_XUAN_OLLAMA=1` 进入本地聊天模式；本地失败不回退云端。自启动注册项暂时写入 `--ollama`。
- 回归：`build.ps1 -Quick`、`build.ps1 -RunTests`（78/78）、完整构建和隔离 `runtime_smoke.cjs` 均通过。
## 六、2026-08-17 窗口层级与关闭链路

- Live2D 的 Unity 透明窗口持续保持 `TOPMOST`；独立聊天窗口不设置置顶，不再通过挖洞改变桌宠置顶层。
- 独立窗口的原生发送按钮和输入控件不覆盖 Unity 绘制区域。
- `Shift+~` 关闭打开中的面板使用 `Close()`，避免 `Toggle()` 在淡出期间反向取消关闭。

## 七、独立窗口入口与完整关闭（2026-08-17）

- 遗留 `BallPanel` 不再由 `DesktopPet` 自动创建；场景中若存在旧组件，启动时关闭并禁用。设置、便签、报告等页面继续由 `RightPanel` 内嵌视图承载。
- `~`、F2、反斜杠热键首次直接进入独立聊天窗口，再次触发请求独立窗口关闭。
- 独立窗口渲染时不绘制“独立”切换按钮，避免独立窗口内出现无效入口；内嵌窗口仍保留切换按钮。
- Live2D 所在 Unity 窗口始终保持置顶；独立聊天窗口保持普通 Windows 层级，透明置顶层不挖洞，因此模型经过独立窗口区域不会被裁剪。
- 外置窗口 X 通过一次性关闭通知统一执行 `Hide`、退出外置模式和 `RightPanel.Close()`，避免 X 后内嵌面板或旧系统面板残留。

## 八、外置窗口单标题行与 X 关闭（2026-08-17）

- 外置窗口不再额外绘制“独立面板”标题栏，直接使用会话/聊天面板自身标题行。
- 最小化 `—` 与标题行 X 同行显示；外置模式下 X 注册为 `ExternalChatWindow.RequestClose`。
- 外置关闭回调先立即隐藏 Unity 内嵌面板状态，再解除外置模式，避免淡出期间闪回 Unity 面板或留下紫色 RT 最后一帧。
- 外置窗口使用面板标题行中间区域作为原生拖动带，返回、字体、最小化和 X 区域交由 Unity 命中表处理。

## 九、外置窗口视觉回归与构建验收（2026-08-17）

- 外置窗口通过 `GetCursorPos`、`GetWindowRect` 和 `ClientToLogical` 将真实 Windows 鼠标坐标转换为 IMGUI 逻辑坐标；DPI 144 环境下实测客户区物理尺寸约 `860×846`、渲染逻辑尺寸约 `1290×1269`。
- 真实鼠标移动到“聊”按钮后，按钮出现 hover 高亮并显示“聊天”提示；工具提示绘制在内容层、Live2D 和 CRT 扫描线之后，避免被后续绘制覆盖。
- 保留隐藏原生 `EDIT` 作为键盘输入通道，`GetInputText()` 每帧轮询文本；聚焦链路实测为 `input hit → hit+rect → focused`，原生黑色发送控件未覆盖 Unity 输入栏。
- 用户与符玄的窗口气泡继续使用独立的左右布局、头像和自动换行；UTF-8 中文消息实测无裁切、无越界、无字符重叠。
- 测试模式新增 `@@view:exthover:x,y`，仅用于稳定注入 hover 坐标，不改变生产鼠标链路。

最终回归通过：`build.ps1 -Quick`、完整构建、`build.ps1 -RunTests`（78/78）和隔离 `runtime_smoke.cjs --verbose`；测试数据使用临时目录，生产记忆零污染。

## 十、输入焦点、热键与子面板关闭回归（2026-08-17）

- 外置原生 `EDIT` 曾作为屏外透明输入通道；2026-08-19 验证直接覆盖会引入黑色客户区后，保持为屏外输入桥，文字、光标和中文输入法视觉统一由 Unity 负责。
- 外置窗口类显式设置箭头/I-beam 系统光标，并处理 `WM_SETCURSOR`；输入状态下鼠标不再因透明控件而消失。
- 启动和热键触发时遍历禁用所有遗留 `BallPanel` 实例，兼容旧 prefab 将该组件挂在独立对象上的情况，避免左下角旧系统面板偶发出现。
- 子面板（设置/便签/报告/消耗）的 X 统一走 `RequestClosePanel()`：内嵌模式播放淡出，外置模式直接请求原生窗口关闭，避免停留在紫色 RenderTexture。

验证：最终 Quick、完整构建、EditMode 78/78、隔离 `runtime_smoke.cjs --verbose` 均通过；真实外置输入日志达到 `input hit → hit+rect → input focused`，子面板 X 日志确认已退出独立窗口。

## 十一、热键唤出前台层级（2026-08-17，2026-08-19 修订）

- 外置窗口首次由热键或统一唤出链路显示时，窗口线程执行 `ShowWindow(SW_RESTORE)`、临时 `HWND_TOPMOST` 提升、`BringWindowToTop` 和 `SetForegroundWindow`，随后恢复 `HWND_NOTOPMOST`，确保瞬间显示在当前普通窗口之上但不永久置顶。
- 唤出后的聊天窗口仍是普通 Windows 窗口，后续可被用户新激活的其他窗口遮挡。Live2D 所在 Unity 透明窗口继续由 `WindowOverlay` 保持 TOPMOST。
- `F2` 与 `Shift+~` 均通过全局按下沿轮询，不再受外置窗口焦点或旧 IMGUI 输入框焦点影响。

## 十三、外置输入框统一（2026-08-19）

- 原因：外置窗口若让 Win32 `EDIT` 直接覆盖皮肤，Windows 主题/客户区擦除可能留下大面积黑色矩形；同时 Unity 与原生控件各绘制一套文字也容易错位。
- 现在：可见输入框的背景、文字和光标统一由 Unity 绘制；Win32 `EDIT` 保留在输入栏真实矩形内作为中文输入法宿主，但由 `EditProc` 拦截原生绘制并设为透明，避免原生黑块/白框进入 RenderTexture/外置窗口。
- `RightPanel.ChatView` 仍按当前逻辑矩形和 DPI 同步 `ExternalChatWindow.SetInputRect`，保留输入命中、焦点和布局记录，但不再把原生控件放入可见区域。
- `_termInputStyle` 的 normal/focused/hover/active 背景显式绑定透明纹理；圆角背景、发光描边、占位符、光标和发送按钮均由 Unity 绘制。
- 原生发送按钮保持隐藏，外置发送由 Unity 命中表处理；输入焦点时屏外 EDIT 仍接收真实文本，Unity 每帧通过 `GetInputText()` 同步显示。
- 2026-08-19 视觉回归：输入区改为底部留白的单行消息栏（高度 64、左右内缩 16），移除 `>` 提示和头像黑色衬底；头像缩至 40px，输入框默认低对比度，仅悬停/聚焦显示柔和描边，发送按钮统一为圆形箭头。
- 2026-08-19 输入交互回归：光标仅在获得焦点时显示，并按 1 秒周期闪烁；位置使用 `GUIStyle.GetCursorPixelPosition(Rect, GUIContent, int)`，避免重复叠加输入样式 padding 造成文字与光标间距异常。窗口顶部可能出现的白色候选条属于 Windows 中文输入法，不属于桌宠绘制层。
- 2026-08-19 输入法定位修复：原生 `EDIT` 继续作为不可见的键盘/输入法桥接层，但通过 `imm32` 的组合/候选窗口定位 API 将候选栏锚定到底部输入栏；`WM_IME_COMPOSITION` 的正在组词文本同步由 Unity 绘制，用户可在输入栏内看到完整的拼音/组词反馈，避免黑色原生客户区再次出现。
- 2026-08-20 崩溃修复：禁止在 `EditProc` 处理 `WM_IME_*` 回调时再次调用 `ImmSetCompositionWindow`；该 API 会回发输入法消息，导致 `EditProc → IMM → EditProc` 递归并触发 Mono 原生崩溃。候选栏定位仅在输入框获得焦点或布局矩形更新时执行，输入法回调只读取组词文本。
- 2026-08-20 最终视觉回归：真实尺寸透明 `EDIT` 使候选栏稳定显示在 Unity 输入文字下方；组词期间短时枚举并隐藏微软输入法的 `CiceroUIWndFrame` / `MSCTFIME Composition` 原生组词窗口，仅保留候选栏，Unity 继续绘制唯一可见文字和光标。隔离实机截图通过。
- 2026-08-20 IME 稳定性修复：`ImmGetCompositionStringW` 改用精确的非托管 UTF-16 缓冲区读取，严格按“字节数 → UTF-16 字符数”转换，避免组合文本末尾出现伪字符；原生 `EDIT` 改为持久 IME 宿主，输入期间不再重复 `ShowWindow`、布局或启动隐藏计时器。`build.ps1 -Quick`（114/114）、完整构建和隔离运行时冒烟测试通过。
- 2026-08-19 第二轮视觉统一：空消息区增加“本座已候命 / 输入消息，开始与符玄对话”空状态；聊天工具项保持当前态底色和强调线，其他工具仅在 hover 时提亮；标题头像移除黑色方形衬底，侧栏头像缩小为 44px，减少头像层级差异。

### 输入编辑与低延迟回归修复（2026-08-22）

- `ExternalChatWindow` 在 EDIT 默认过程完成后同步 `EM_GETSEL` 的 UTF-16 选区；左右键、Home/End、鼠标选区和删除键现在同时更新 Unity 渲染层的插入点与文本。
- Unity 渲染字层的光标不再固定在文本末尾，而是按原生 EDIT 的真实插入点绘制；Win32 EDIT 仍只作为不可见 IME/键盘宿主。
- 输入获得焦点时，`PerformanceMonitor` 临时将外置 UI 目标帧率提高为 High/Normal/Low = 90/75/60 FPS；失焦或关闭外置窗口立即恢复普通外置档位，避免常驻增加负载。
- 长文本输入现在维护独立的 Unity 水平视口：光标接近右边界时自动向左跟随，删除或向左移动后视口自动回收，不再把光标夹在输入框最右侧。
- 外置输入栏点击使用 `_termInputStyle.GetCursorStringIndex` 按实际字体宽度计算最近的 UTF-16 插入点，再通过窗口线程消息安全同步给隐藏 Win32 EDIT；可在中英文混排文本中点击中间位置继续编辑。
- 已补充 EditMode 路由回归单测；最终 `build.ps1 -Quick` 与隔离 `runtime_smoke.cjs --verbose` 通过，生产记忆目录零污染。

本次回归（2026-08-22）：宿主交互式环境 `build.ps1 -Quick` 19 秒通过，完整构建 24 秒通过并更新 `Build/DesktopPet.exe`；隔离 `runtime_smoke.cjs --verbose` 通过，生产记忆目录未写入。

## 十二、外置窗口残留生命周期修复（2026-08-17）

- 外置 Win32 窗口创建时不再带 `WS_VISIBLE`，完成 Unity 事件订阅、客户区尺寸和输入控件初始化后才由 `Show()` 显示，避免启动阶段在旧位置闪现原生窗口外壳。
- `Hide()`、`WM_CLOSE` 和 `WM_APP_SHUTDOWN` 均清空 BGRA 缓冲及尺寸状态，避免关闭后继续显示上一帧紫色/残留画面。
- 最新构建通过 Quick、完整构建、EditMode 78/78 和隔离 `runtime_smoke.cjs --verbose` 验证；手动打开→关闭→重新打开外置窗口，日志未出现 NRE/Fatal 或外置窗口残留错误。

## 十四、像素符玄节日主题（2026-08-30）

- `HolidayThemeRuntime` 统一维护主题状态、完整 `ThemeSkin` 颜色槽位、节日配饰和测试命令；当前提供 `default`、`cn_new_year`、`lantern_festival`、`dragon_boat`、`qixi`、`mid_autumn`，另支持 `auto`、`status`、`list`。
- 新春主题不新增贴图依赖：在加载 17×24 像素符玄后，用确定性的 17×24 像素遮罩叠加红色帽体、金色帽檐/绒球和流苏，再按原有整数倍 Point 采样放大。
- `RightPanel` 在主题 revision 变化时全量重建程序生成的背景、星云、星点、边框、输入栏、按钮、标题、子面板和像素头像纹理；终端按钮背景强制透明，避免 Unity 默认 skin 叠色；`ChatBubble` 同步切换红金气泡配色。
- 节日头像统一经 `DrawMascotAvatar` 取当前主题合成帧，覆盖聊天标题、会话列表、消息气泡和输入栏；新春截图已确认红金帽饰在这些位置可见，默认主题回退到原始像素帧。
- `@@sim:screenshot:<label>` 优先请求 Unity 窗口重绘并从自身 RenderTexture 保存面板 PNG；透明层回读不可用时才使用窗口/面板区域兜底，禁止把桌面截图当正式视觉证据。
- 端午主题保留原始像素符玄，不再合成头像叶饰；`DrawMascotAvatar` 在头像外绘制竹叶、金线和水波式头像框。`HolidayFireworksField` 在右侧聊天内容区绘制龙舟、龙头、旗帜、船桨、新荷、两侧艾草、酒盏和低对比度端午诗句；龙舟按实际运动方向成组换向，船头不会倒着走。
- 新春主题将默认的 `StarField` 星空/流星层替换为独立 `HolidayFireworksField`：低密度红金像素烟花依次升空、快速爆裂并渐隐，周期约 3～4 秒，爆点上下分层分布，单朵爆裂半径约为面板短边的 12%～20%；火星带轻微角度扰动，使用初速、重力项和分段短尾迹形成抛物线下坠，避免规则齿轮状放射。其余节日使用同一绘制入口切换到月柳灯市、水波、星桥和月兔动态层；每个主题都使用独立节日色槽，切回默认主题后恢复星空，避免两套背景叠加。
- 元宵主题以欧阳修《生查子·元夕》为画面骨架：右侧内容区绘制七段像素月轮、垂柳、花市横梁和上下三层共 8 盏灯笼；词句按“去年元夜时 / 花市灯如昼 / 月上柳梢头 / 人约黄昏后”从右向左竖排，列内自上而下，使用行楷/行书字体回退、18～42px 响应式字号、4～7 秒呼吸亮度和 1～2px 中轴线轻微偏移，且避开标题、导航和输入区。
- `UiTextureFactory` 保留旧颜色绘制点的兼容映射，但新代码必须直接使用 `ThemeSkin`；透明色不会参与映射，防止透明按钮变成实体色块。
- 适配边界明确为像素符玄与聊天窗口/气泡，Live2D 模型、参数映射、物理和渲染 RT 均不参与节日主题。

### 测试命令

普通聊天输入框可发送本地快捷命令 `/tell theme <主题ID>` 切换主题，支持上述 5 个主题以及 `off`、`auto`、`status`、`list`；命令在 `ChatManager` 本地处理，不进入 LLM、聊天历史或忆境。设置页的“🎨 节日皮肤”区域展示完整用法。自动化仍在测试模式下通过 Inbox 发送：`@@sim:holiday:cn_new_year`、`@@sim:holiday:lantern_festival`、`@@sim:holiday:dragon_boat`、`@@sim:holiday:qixi`、`@@sim:holiday:mid_autumn`、`@@sim:holiday:off`、`@@sim:holiday:auto`、`@@sim:holiday:status`、`@@sim:holiday:list`。截图仍使用 `@@sim:screenshot:<label>`，可将所有主题放入同一轮回归对照。

### 验证记录

`build.ps1 -Quick`、完整构建、隔离 `runtime_smoke.cjs --verbose` 均通过；端午主视觉重做后，`holiday_eval_drive.cjs --theme=dragon_boat --verbose` 通过，生成 static/motion/recovery 三张隔离截图并完成人工检查，确认主题切换、龙舟主视觉、头像框和默认恢复。元宵完成诗词驱动画面优化，并通过 `holiday_eval_drive.cjs --theme=lantern_festival --verbose` 的 static/motion/recovery 三张隔离截图人工检查，确认月轮、柳枝、花市灯笼、竖式诗词、交互安全区和默认恢复。元宵最终轮 Quick 构建 CPU 峰值 24%，完整构建 CPU 峰值 29%，均使用 16/32 逻辑核负载保护；所有测试均使用隔离数据目录，生产记忆目录未参与测试。

### 五主题最终预验收状态（2026-09-04）

- 五个正式主题 `cn_new_year`、`lantern_festival`、`dragon_boat`、`qixi`、`mid_autumn` 均已完成独立 `static/small/motion/default_recovery` Unity 截图、`list/status/off` 命令日志和隔离退出检查；综合预评分为 91/92/91/91/91，当前均无 P0/P1/P2。
- `@@view:list/chat` 只提供自动化的小/大界面证据，不能替代真实 GUI。负责人仍需逐主题完成双击展开、拖拽/收回，并确认诗词列距、配饰、动效方向、UI 遮挡和默认恢复后，才能关闭 T3/T5。

### 节日动态重绘复测（2026-09-04）

- `HolidayFireworksField.UpdateMotion()` 现在在 `RightPanel.Update()` 中以 `Time.unscaledDeltaTime` 推进独立动态时钟，`OnGUI()` 只读取状态并绘制；诗词呼吸亮度扩大到可见范围，避免 IMGUI 多次事件导致动画停顿或跳变。
- 节日主题激活时，`RightPanel` 通过 `WindowOverlay.RequestRepaint()` 按性能档位以 30～60 FPS 主动刷新透明窗口，避免无输入时停留在上一帧；不触碰 Live2D、局部 RT 或生产数据。
- `b531d03` 后五个主题逐一完成隔离 `static/small/motion/default_recovery` 截图和命令链路复测，均通过；真实 GUI 双击展开与拖拽/收回仍是 T3/T5 的人工签字门槛。
### 端午最新复核补充（2026-09-01）

- 龙舟的船体、龙头、旗帜和船桨在同一屏幕坐标系下按实际行进方向成组换向，避免回程倒行和脱离船体的黄线；艾草、水波和龙舟均限制在右侧聊天内容区。
- 端午诗词背景采用响应式字号、呼吸亮度和中文行楷/行书字体，列内自上而下、列间从右向左，并保留小幅字符偏移。
- 最新端午单主题闭环测试和 static/motion/recovery 人工检查通过；本轮完整构建 CPU 峰值 29%，使用 16/32 逻辑核负载保护。

### 端午验收预归档补充（2026-09-04）

- 端午四图复测目录：`%TEMP%/fuxuan_final_eval_dragon_boat_20260904_final/test_screenshots/`。`dragon_boat_static`、`dragon_boat_small`、`dragon_boat_motion`、`default_recovery` 均大于 4KB；日志确认 `@@sim:holiday:list`、`@@sim:holiday:status`、主题切换、`off` 和 `@@test:quit` 均完成，未发现 `NullReferenceException`。
- 人工审核结果：诗词按列内自上而下、列间从右向左显示，呼吸亮度可见；龙舟船头保持在右侧且往返方向正确，船体/旗帜/船桨未脱离，无异常飞行黄线；艾草、荷叶、水面和龙舟层次清晰；恢复图回到默认紫色界面、默认星空和原始头像。
- 本轮预评分 **91/100**（视觉 54、功能 18、稳定性/性能/安全 19），未发现 P0/P1/P2；头像维持原始像素形态、诗词层次微调均列 P3。真实 GUI 双击/拖拽仍未取得稳定独立证据，因此尚未关闭 T3/T5。
- 单实例回归：两个不同 `FU_XUAN_DATA` 数据根可并行启动且无互斥冲突；同一数据根单实例约束保持不变。Live2D 文件和参数未修改。

### 春节最新复核补充（2026-09-01）

- 春节烟花的升空轨迹、爆心和火星均限制在右侧聊天内容区，主线采用红橙金过渡以提升深红面板上的可见度，避免左侧会话栏出现残影。
- 最新春节单主题闭环测试和 static/motion/recovery 人工检查通过；本轮完整构建 CPU 峰值 24%，使用 16/32 逻辑核负载保护。

### 中秋最新复核补充（2026-09-01）

- 中秋主题保留月亮主视觉，并补强右侧聊天区的云朵、玉兔和桂枝桂花前景；月光呼吸、云朵慢移和玉兔轻跳构成环境与事件动效。
- 最新中秋单主题闭环测试和 static/motion/recovery 人工检查通过；本轮完整构建 CPU 峰值 17%，使用 16/32 逻辑核负载保护。

### 七夕最新复核补充（2026-09-01）
- 2026-09-04 复测将七夕收敛为“静态构图＋呼吸灯”：高对比拱形鹊桥、两端双星、纤云和两只像素鹊影固定在聊天内容区，移除流星位移和星桥上下移动；诗词只做整列透明度呼吸，字符位置保持稳定，避免小界面卡顿。
- 最新代码提交为 `df8b80e`。`holiday_eval_drive.cjs --theme=qixi --verbose` 重新通过，生成 `qixi_static`、`qixi_small`、`qixi_motion`、`default_recovery` 四张 Unity 截图；`list/status/off`、`@@test:quit` 日志齐全，截图目录为 `%TEMP%/fuxuan_qixi_final_eval_20260904/test_screenshots/`。
- 后续星光微调提交为 `225accb`：扩大普通星点和重点星的亮度呼吸范围，并为重点星增加金色十字光晕；不改变鹊桥、诗词和静态字位，也不增加位置移动。

- 七夕星点限制在右侧聊天区，采用少量高亮星和十字闪烁；鹊桥由连续桥段连接两颗端点星，避免仅显示零散横线。
- 最新七夕单主题闭环测试和 static/motion/recovery 人工检查通过；本轮完整构建 CPU 峰值 27%，使用 16/32 逻辑核负载保护。

### 元宵最新复核补充（2026-09-01）

- 元宵灯笼限制在右侧聊天主视图，采用上下三层布局、明确挂线和较高亮度；月轮、柳枝和花市横梁均避开标题与导航安全区，避免左侧会话列表或交互控件出现节日残影。
- 元宵词句使用“去年元夜时 / 花市灯如昼 / 月上柳梢头 / 人约黄昏后”四列竖式排版，右向左阅读，列内自上而下，字体使用行楷/行书回退，亮度呼吸且字符只做中轴线附近的小幅偏移。
- 最新元宵单主题闭环测试和 static/motion/recovery 人工检查通过；本轮 Quick 构建 CPU 峰值 24%，完整构建 CPU 峰值 29%，均使用 16/32 逻辑核负载保护。

### IME 分层修复（2026-08-20）

- 渲染字层：Unity 绘制已提交文本、组合文本和闪烁光标；光标横坐标由 `GUIStyle.CalcSize` 的文本末端计算，避免英文输入时跑到字符中间。
- 输入文字栏：继续保留 Windows 原生 IME 候选栏，使用 Unity 实际光标矩形和 `CFS_EXCLUDE` 定位到渲染字层下方。
- Win32 原生字层：隐藏 EDIT 绘制，并在 `WM_IME_SETCONTEXT` 关闭默认组合窗口；`WM_IME_START/COMPOSITION/ENDCOMPOSITION` 由 `EditProc` 接管，提交结果手动写入 EDIT，组合文本交给 Unity 绘制。
- 外置窗口的 EditMode 构建测试已生成 128/128 通过结果；完整构建已生成 `Build/DesktopPet.exe`。`runtime_smoke.cjs --verbose` 仍有既有窗口尺寸日志缺失项，未将其误记为通过。

### 发送后输入冻结回归修复（2026-08-22）

- 原因：Win32 `EDIT` 已在 `DoSend()` 中清空，但 `RightPanel.OnExternalSend()` 又把刚发送的原句写回 Unity 渲染字层；当 `MainThreadDispatcher` 与 `RightPanel.Update()` 的执行顺序交错时，旧句子会永久残留，后续输入表现为冻结。
- 修复：发送回调只提交消息，不回写旧文本；同时同步输入版本、清空组合文本并标记外置 RenderTexture 立即刷新。
- 验证：`build.ps1 -Quick` 通过；隔离 `runtime_smoke.cjs --verbose` 通过，生产记忆目录零污染。

### 外置窗口退出竞态收敛（2026-08-26）

- `DesktopPet` 不再从托盘或测试退出入口手动调用 `OnDestroy()`；托盘、测试命令、`OnApplicationQuit` 和对象销毁统一进入幂等 `BeginShutdown`。
- `BeginShutdown` 在 Unity 组件释放前主动调用 `ExternalChatWindow.Shutdown()`，先停止窗口线程，再由 `RightPanel` 释放 RenderTexture/NativeArray，降低 `destroyTJDevice` 退出竞态。
- `ExternalChatWindow` 增加 `_shutdownRequested`：窗口线程尚未设置 `IsCreated` 时收到关闭请求，也会在建窗前退出；`EnsureCreated()` 不会在旧线程退出期间重复创建新线程。
- 验证：本轮 Quick、完整构建通过；新构建包隔离 `runtime_smoke.cjs --verbose` 通过，零 NRE 且生产记忆零污染。真实退出崩溃仍需按 P1 做多轮观察。

### Windows 关机/注销退出链路（2026-09-04）

- `WindowOverlay` 的 Unity 主窗口代理显式处理 `WM_QUERYENDSESSION` 和 `WM_ENDSESSION`：前者快速返回允许，后者才触发 `DesktopPet.BeginShutdown`，避免用户取消关机时提前拆除外置窗口。
- 清理仍遵循既有顺序：先停止 `ExternalChatWindow` 线程，再发出在途任务取消请求、解绑日志和释放互斥体；通知具有幂等保护。隔离消息探针已确认回调和清理日志，真实系统关机/注销仍需人工观察。

## 十五、首启引导、帮助与本地版本中心（2026-09-11）

- `UserExperienceState` 将首启完成/跳过/轻量提示状态原子写入 `DataPathConfig.UserExperienceStateFile`；该文件属于用户数据目录，覆盖安装只替换程序目录时不会丢失。没有该文件但已有偏好、记忆、活动或其他 JSON 的目录会判为旧用户，不自动弹引导。
- 新用户启动时仅显示“点击本体或按 F2 打开聊天”的头顶轻提示；首次进入聊天显示三步欢迎页（聊天、拖动、托盘）。称呼可空，填写后经 `PreferencesManager.SetPreference("call_me", ...)` 保存；自启默认关闭，只在用户明确选择时调用托盘管理器，测试模式绝不写 HKCU。
- 聊天标题栏增加 `?`，托盘增加“使用帮助”，均可重新进入欢迎/帮助页。外置窗口的称呼框仍用隐藏原生 EDIT 输入桥，并通过 `RegisterExtHit` 处理命中，避免出现只可见不可点击的页面。
- 设置页新增“关于与数据”：显示随程序 `version.txt`（开发构建回退 `Application.version`）、运行目录、数据目录与可写性、自启状态、本地 `release-notes.txt` 摘要，并提供打开数据目录/复制路径。该页不联网检查或下载更新。
- 新增测试入口 `@@view:onboarding`、`@@view:about` 与 `@@onboarding:complete|skip|name:<值>|autostart:on|autostart:off`；短链路 `runtime_smoke.cjs --ui-experience-only` 截图、验证自启隔离及完整退出。
- 验证：2026-09-11 `build.ps1 -Quick`、独立输出完整构建、`runtime_smoke.cjs --ui-experience-only --verbose` 均通过；欢迎页/版本中心截图成功，零 NRE，生产数据零污染。

## 十六、五个传统节日预验收证据（2026-09-04）

- 当前正式范围固定为新春、元宵、端午、七夕、中秋；诗词分别为《元日》《生查子·元夕》《少年游·端午赠黄守徐君猷》前半段、《鹊桥仙·纤云弄巧》开篇和《水调歌头·明月几时有》节选。
- 五个主题均已使用最新构建完成独立隔离评测：每主题保存 `static`、`small`、`motion`、`default_recovery` 四张 Unity 截图，并在 Player.log 中留下主题切换、`list`、`status`、`off` 和 `@@test:quit` 记录；各目录无 `NullReferenceException`。
- 截图视觉预审结果：新春 53/60、元宵 54/60、端午 54/60、七夕 53/60、中秋 53/60；综合预评分分别为 91、92、91、91、91/100，当前均无 P0/P1/P2，细节微调列 P3。
- `@@view:list/chat` 仅作为自动化的小/大界面证据；正式关闭 T3/T5 前仍需负责人用真实 GUI 完成双击展开和拖拽/收回，并确认诗词列距、配饰、动效方向和默认恢复。证据与状态以 [`holiday-skin-evaluation-2026-08-31.md`](../holiday-skin-evaluation-2026-08-31.md) 为准。

### 五主题视觉优化复测（2026-09-04）

- `HolidayFireworksField` 增加按聊天面板宽度启用的紧凑安全区，并按宽度而非高度选择诗词列数，避免窄而高的会话列表误用大界面排版，遮挡标题、会话项或输入栏。
- 新春补充低对比门窗背板并延长烟花可见相位；元宵增加灯笼事件点亮和底部倒影、收紧灯笼横向范围；端午放大并减速龙舟、减少重复水纹；七夕提高诗词呼吸可读性；中秋按大小窗口调整月轮、放大大窗口玉兔并增强桂枝层次。
- 最终隔离目录 `%TEMP%/fuxuan_visual_optimization_eval_20260904_final/test_screenshots/` 生成 16 张非空 Unity 截图（五主题各 `static/small/motion`，加统一 `default_recovery`）；EditMode `failed=0`、完整构建、异常检查和生产数据隔离均通过。该复测不替代真实 GUI 双击展开与拖拽/收回签字。
## 本地模型状态入口（2026-09-13）

- “AI 模型设置”页现在显示当前聊天模型的最近健康检查结果，并提供用户主动点击的“检查连接”。打开页面本身不会隐式启动 Ollama。
- 检查复用实际聊天前的 `LocalLLMClient.CheckHealthAsync`，明确区分服务不可达、服务在线但缺少模型、以及模型已就绪。
- 隔离 UI 测试可写入 `@@view:model-settings` 后再写 `@@view:model-check`，不依赖鼠标坐标。

## 桌宠位置恢复（2026-09-13）

- 设置页提供“桌宠回到左侧”；它将本体带回默认 `startX` 停靠点并持久化。拖拽完成后只保存横向相对位置，重启时仍按地面物理落地，避免保存不会保持的空中高度。
- 隔离测试可通过 `@@sim:drag:offset:dx,dy,steps` 后写入 `@@view:pet-home` 验证位置文件和恢复行为。
> **2026-09-14 稳定发布基线**：聊天列表、聊天页与子面板依据 Windows 主屏工作区计算尺寸和位置，并额外保留边缘安全区。窗口在拖动、切换视图或工作区不足时完整夹紧，避免任务栏遮挡关闭、返回、帮助和输入区。

> **2026-12-01 头顶气泡与模型体量比例对齐**：`ChatBubble.ComputeDisplayScale()` 改为以角色实际渲染缩放（`modelScale` / `294px` 基准高度）为主轴，高分屏仅叠加克制的 `+12%` 清晰度微调，不再独立乘以 1.5× DPI 放大导致气泡相对 294px 角色过大失衡；同步收紧默认字号（`15px`）、对称内边距（12~15px / 7~9px）、圆角/尾标及最大宽度上限（`ExpressionProfile.asset` `bubbleWidth=248`、`fontSize=15`、`headOffset.y=12`）。`ChatBubbleLayoutTests` 2 项及全量 EditMode（477 项，failed=0）已静默通过。

> **2026-12-03 系统 2 WebView2 轻玻璃态前端与七套东方气韵皮肤（首期落地）**：
> - 新增零依赖轻玻璃态前端 `frontend/`（`index.html`、`styles/themes.css`、`styles/app.css`、`app.js`、`launch_app.ps1`），通过本机 Edge/WebView2 `--app` 无框模式独立运行，彻底取代旧版双层标题栏、`[聊][设][签]` 缩写与遮挡文字的像素粒子。
> - 内置 **7 套低饱和东方美学皮肤**（纯 CSS 变量 + 边角极简 SVG 纹样，零干扰正文）：`starlight`（星夜琉璃·默认深色）、`moonpaper`（月白宣纸·清雅浅色）、`cn_new_year`（新春·朱砂鎏金）、`lantern_festival`（元宵·绯霞暖玉）、`dragon_boat`（端午·天青竹影）、`qixi`（七夕·银汉星河）、`mid_autumn`（中秋·月魄桂华），支持节令自动轮换与 `气韵皮肤` 卡片画廊一键切换。
> - 内置本地桥接（`127.0.0.1:19876/health`）连通性检测、无网独立预览模式及 `window.chrome.webview.postMessage` 原生宿主协议钩子。
> - 验证：`node --check frontend/app.js` 通过；静默无头 Edge 渲染全部 7 套皮肤 + 皮肤画廊共 8 张 PNG（`logs/ui_v2_preview/`），目视核验并修复了端午/中秋用户气泡文字对比度与次级滚动条样式，零文本遮挡/重叠。

### 2026-12-13 原生窗口与断线恢复

2026-12-18 21:03:41 隔离回归复核。Windows Player 与原生 WebView2 四文件发布包通过关窗重开、跨端取消、断线草稿、Unity 空闲离线及冷启动回退。测试以宿主内 DOM 触发，没有模拟 Win32 键鼠，未切换默认入口。

前端以 SSE 首帧恢复会话，断流时禁用发送与快捷提示。草稿保留在当前打开的窗口，重连后由用户主动发送。Unity 租约过期时显示“等待桌宠”。重开窗口可从仍在运行的 Bridge 取回会话，Bridge 进程重启后以新会话为准。

宿主初始化失败时显示原生关闭入口，首次导航失败时另提供重新连接。原有桌宠入口保持可用。`frontend/launch_app.ps1 -StageDirectory <新目录>` 复制并校验四个宿主运行文件；附加 `-StageOnly` 时只生成发布包。已存在的目标目录会被拒绝。发布包仍需本机 WebView2 Runtime、Bridge 和桌宠。开发目录启动仍有已知限制，见[三端回归结果](bridge-communication.md#2026-12-13-原生三端回归)。
