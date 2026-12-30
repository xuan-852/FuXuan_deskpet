# 记忆与人格系统 — PetMemory、人格演化与知识库

## 2026-12-31 · R36 组件装配

memory.rank 和 tasks.rank 分别对符合原检索条件的记忆与任务候选打分。可改用 memory.confirmed 和 tasks.success。评分委托只接收数值特征和状态，角色隔离、存储路径与 Bridge 写入权限不变。 组件入口和验证步骤见[整机装配说明](component-runtime.md)。

> **文档作用**: 本模块文档描述桌宠「记忆与人格」子系统的**代码真相**——PetMemory 三层记忆、PersonalityManager 五维人格演化、KnowledgeBaseManager 本地 RAG 知识库，以及数据持久化文件地图。改记忆读写/人格演化/知识库相关代码前必读。
> **基本架构**: `PetMemory`（entries + coreFacts + conversationSummary 三层存储；entries 按四层配额治理，按当前问题相关性收束注入）；`PersonalityManager`（五维人格 × 三维关系 × 情绪联动，`pet_personality.json`）；`KnowledgeBaseManager`（Ollama nomic-embed-text 嵌入 + 余弦 TopK 检索，`knowledge_base.json`）；反思链路（CheckReflection → DoReflection → CommitReflection）。数据根目录由 `DataPathConfig.cs` 统一解析：默认 `%LOCALAPPDATA%\FuXuan\DesktopPetData\`，可用 `FU_XUAN_DATA` 覆盖，失效配置会在已有旧目录时按代码规则回退，防止重装生成第二份活动目录。
> **开发历史迭代**: N39 修复两大缺口——反思链路实际接线（死回调 OnReflectRequest 删除）、知识库上下文实际注入（GetFormattedContext 返回 LastFormattedContext 缓存）；测试模式 IsTestMode 防污染（.test_mode 标记文件）；2026-08-12 P4 新增 PreferencesManager 偏好结构化存储（`pet_preferences.json` + set/query/remove 三工具）。
> **编写注意事项**: ①测试必须开 `.test_mode`（防污染 pet_memory.json 忆境 + pet_personality.json 人格计数），测后清理用 `scripts/openclaw/clean_test_pollution.cjs`；②人格触发词注意区分正负触发（"我的"/"我在"等 importantMarkers）；③`MotionAgent` 已按帧调用 `DriftTowardNeutral()`，修改动作循环时要防止无交互回归逻辑被移除；④知识库检索是协程异步填充缓存，同步 API 返回最近结果（可能有 1 帧延迟）；⑤`PetMemory` 与 `KnowledgeBaseManager` 必须经 `AtomicFileWriter` 落盘，保留 `.bak` 并在主 JSON 损坏时回退读取备份。

---

## 一、文档作用

- **服务对象**: 开发者 + AI 编码代理。任何涉及记忆读写、人格演化、知识库检索、数据持久化的改动。
- **回答的问题**:
  - 记忆分几层？怎么持久化？格式化输出是什么样？
  - 人格五维是什么？怎么演化？和情绪怎么联动？
  - 知识库 RAG 怎么工作的？
  - 哪些数据文件在哪？谁写的？
- **关联文档**: `code-truth-architecture.md` 六章（感知/记忆/窗口真相）+ 七章（数据持久化真相）｜`modules/ai-chat-system.md`（反思链路 + 记忆注入 prompt）｜`modules/action-agent.md`（MotionMemory 独立于本模块）｜`modules/tool-engine.md`（inspect_personality 工具）

## 二、基本架构

### 2.1 PetMemory — 三层记忆

| 层级 | 容量 | 内容 | 持久化 |
|------|------|------|--------|
| 核心事实 | ≤5 | 用户基本信息 | JSON |
| 重要记忆 | Top-20 | 重要性排序 | JSON |
| 近期琐事 | ≤10 | 最近交互 | JSON |

存储结构：`entries + coreFacts + conversationSummary`；格式化输出为 **4 层**：核心事实 → 【近日印象】→ Top5 重要 → 最近 3 条。

### 2.2 人格演化系统（PersonalityManager）

| 维度 | 初始值 | 范围 | 描述 | 正触发 | 负触发 |
|------|--------|------|------|--------|--------|
| diligence | 0.5 | 0-1 | 勤勉 vs 慵懒 | 工作/学习 | 游戏/娱乐 |
| warmth | 0.6 | 0-1 | 温暖 vs 高冷 | 感谢/称赞 | 负面情绪 |
| playfulness | 0.5 | 0-1 | 活泼 vs 稳重 | 游戏/语气词 | 学习/工作 |
| confidence | 0.5 | 0-1 | 自信 vs 谦逊 | 工具成功 | 工具失败 |
| curiosity | 0.6 | 0-1 | 求知 vs 淡然 | 搜索/提问 | — |

**三维关系**：信任(0.3) / 亲密(0.2) / 熟悉度(0.1, 对数增长)，learningRate=0.01
**人格↔情绪联动**：五维 × 权重 → EmotionState 四维偏移
**持久化**：`pet_personality.json`
`MotionAgent` 在动作循环中按帧调用 `DriftTowardNeutral()`，用于无交互时人格向中性值缓慢回归。

2026-12-04 RTOS 数值回归：`EmotionState.TickDecay(float now)` 使用与实时入口相同的单调时钟，默认半衰期为 7200 秒；忽略非有限值和倒退的时刻。`PersonalityManager.Load()` 以 5 天半衰期把五项特质向初始基线回落，保持关系值、交互计数和实际交互日期。新增可兼容旧存档的 `lastBaselineDecayDate`，随已有 `Save()` 路径保存；已衰减状态单独保存后重载时只计算新增时间，不重复应用同一离线区间。

`PerchRtosRegressionTests` 的 16 例覆盖两小时衰减、时钟分步等价与无效时间、五天人格衰减、关系保留、隔离保存重载、无效日期，以及真实三维骨架手位/坐立时长、气泡投影和感知边界。2026-12-04 本地共享工作区全量 EditMode 为 **568 total / 564 passed / 0 failed / 4 skipped**；隔离 Player 构建和完整 `runtime_smoke.cjs` 通过，生产记忆内容、存在性与修改时间均未改变。测试 XML 保留于 `logs/build/goal_audit/redharbor-330/stage1-test-results.xml`，构建与冒烟日志为 `logs/build/redharbor-330-{quick,tests-r2,player,smoke}.log`。

### 2.3 知识库（KnowledgeBaseManager）

- 本地 RAG：Ollama `/api/embed` + nomic-embed-text 嵌入 → 余弦 TopK 检索
- 25+ 文件类型分块索引
- `knowledge_base.json` 持久化
- N39 修复：`GetFormattedContext()` 返回 `LastFormattedContext` 缓存（`SearchAndFormat` 协程填充），知识库内容已注入对话上下文

### 2.4 反思链路（N39 接线）

```
SendRequestCoroutine → CheckReflection (L518)
  → DoReflection (DeepSeek 提炼)
  → CommitReflection (写入记忆)
```

记忆重要性评估 / 反思提炼已实际驱动（曾有的 `OnReflectRequest` 死回调已删除）。

### 2.5 数据持久化地图（根目录由 `DataPathConfig.cs` 决定）

`AtomicFileWriter` 先把 UTF-8 文本写入同目录的唯一临时文件并 flush，再以 `File.Replace` 原子替换已有正式文件，同时保留 `<file>.bak`。首次保存使用原子移动。`PetMemory.Load()` 与 `KnowledgeBaseManager.Load()` 在主 JSON 解析失败时会读取该备份；两次 EditMode 测试覆盖替换后备份内容和首次写入无临时残留。

| 文件 | 写入方 | 说明 |
|------|--------|------|
| `pet_config.json` | PetConfig | 宠物配置 |
| `pet_memory.json` | PetMemory | 记忆（3 层结构） |
| `pet_personality.json` | PersonalityManager | 人格五维 |
| `pet_preferences.json` | PreferencesManager | 主人偏好（50 条上限） |
| `task_trajectories.json` | TaskTrajectoryManager | 任务执行轨迹（30 条上限，P5.2） |
| `task_templates.json` | TaskTemplateManager | 任务模板（30 条上限，P5.3） |
| `reminders.json` | ReminderManager | 提醒 |
| `motion_memory.json` | MotionMemoryManager | 演武心经（30 条上限） |
| `activity_log.json` | ActivityTracker | 30 天活动日志 |
| `knowledge_base.json` | KnowledgeBaseManager | RAG 知识库 |
| `Documents/` | LatexCompileTool / OfficeTools | LaTeX/办公输出 |
| `ActionRefs/` | ActionReferenceManager | 参考图（512×512 PNG 仅注释） |
| `glm_collages/` | DualModelValidator | 2×2 拼图（上限 50 张） |
| `.test_mode` | 手动创建 | 测试模式标记（存在 = IsTestMode） |

### 2.6 感知侧（ActivityTracker）

- 默认关闭；用户在「关于与数据」明确开启后，约每 2 秒按前台进程名归入 8 类，最多保留 30 天的 `activity_log.json`。关闭时停止轮询，旧数据留在用户数据目录。
- 不读取窗口标题、多窗口标题或浏览器标签；类别不注入聊天 prompt，仅供本地模式判断。测试模式不写活动日志；`@@privacy:activity:on|off|status` 可在隔离 Player 验证开关。

### 2.7 主人偏好（PreferencesManager，P4.2）

- **设计定位**：与记忆（事件流）互补——偏好是「去重、可覆盖、常驻」的结构化条目；文件 `pet_preferences.json`
- **条目结构**：`{key, value, source(user/infer), note, updatedAt}`；同 key 覆盖更新；上限 50 条淘汰最旧
- **注入**：`FormatForPrompt()` → ChatManager.BuildSystemPrompt（人格注入之后），标题「【本座谨记 · 主人偏好】」
- **工具**：`set_preference`（记/改）/ `query_preferences`（查）/ `remove_preference`（删），均为同步工具，自动注册（ToolRegistry 反射）
- **测试注意**：EditMode 下 `AddComponent` 不触发 Awake，测试需手动反射注册单例 + 调用 Load()；测试键用 `test_` 前缀并在 TearDown 清理

### 2.8 记忆治理层（2026-08-21，Phase 3）

`MemoryGovernance` 是不访问 Unity 生命周期和文件的纯逻辑层，`PetMemory` 负责持久化、分层容量和生命周期。新版保持旧 `pet_memory.json` 字段兼容，并为新旧记忆补齐以下元数据：

| 字段 | 作用 |
|---|---|
| `id` | 稳定标识，旧记录载入时自动生成 |
| `source` | `user` / `local_model` / `tool` / `reflection` / `system` |
| `confidence` | 记忆可信度 0-1 |
| `lastAccessAt` / `accessCount` | 记录被检索情况，暂不因每次访问落盘 |
| `expiresAt` | 可选过期时间 |
| `tier` | `durable` / `episodic` / `tool` / `reflection` |
| `evidenceCount` / `lastConfirmedAt` | 被新证据确认的次数和时间，用于淘汰排序 |

当前治理流程为：

```text
候选消息 → 明确记忆信号预筛 → 本地结构化提取 → 来源/置信度/稳定性闸门
         → 近似去重并累加证据 → 分层容量淘汰 → 持久化
当前用户问题 → 中文词元相关性（必须命中） → 最多 3 条 → 1400 字符双预算 → PromptContextBudget
```

具体行为：

- 普通寒暄、感谢、确认、一次性天气/搜索/截图/查询，以及随机闲聊不写入；摘要最长 180 字；
- 只有“我喜欢/我叫/称呼我/请记住”等明确长期信号才启动本地提取；本地结果必须 `importance >= 7`、`confidence >= 0.72`、类型不是 episodic，并与用户原话有词元交集；
- 分层配额默认是：稳定事实 12、短期事件 8、工具轨迹 4、反思洞察 6，总上限 30；超额按重要度、可信度、证据次数、访问/新鲜度淘汰；核心事实另限 12 条；
- 同类、同话题的近似记忆合并并累加 `evidenceCount`；反思使用 ID+时间双游标，不因容量淘汰造成重复反思或漏反思；
- `ChatManager.BuildSystemPrompt()`（云端）和 `LocalLLMAgentService.GenerateFallbackReply()`（本地）共同使用当前用户问题检索记忆；普通记忆无关键词命中时不注入，核心事实最多 3 条，云端忆境段最多 1400 字符，本地最多 700 字符；不再固定注入 Top-N + 最近 N；
- 过期记忆不参与检索；访问次数只在内存中更新，避免每轮对话产生磁盘写入；
- `.test_mode` 下允许内存态测试，但 `PetMemory.Save()` 直接阻断，防止污染生产记忆。

当前仍未实现跨类型事实冲突解决和本地反思完全替代云端；记忆管理 UI 已补齐为只读浏览 + 安全治理入口。

### 2.9 忆境管理 UI（2026-08-21）

`RightPanel` 的底部工具栏新增「忆境」入口，打开 `PanelView.Memory`（`DrawMemorySubPanel`）。面板只读展示核心事实与长期记忆的摘要、类别/来源、重要度、可信度、访问次数、记录时间和过期状态。

「清理过期」调用 `PetMemory.RemoveExpiredMemories()`；「清空忆境」必须再次点击确认，并同时清空长期记忆、核心事实和对话摘要。UI 不直接编辑 JSON，也不在浏览时调用会增加访问次数的检索 API。测试模式可通过 `@@view:memory` 打开该页，使用隔离 `FU_XUAN_DATA`，不会读取或改写生产记忆。

## 三、开发历史迭代

| 版本 | 日期 | 变更 |
|------|------|------|
| N31-N37 | — | 三层记忆、五维人格、知识库 RAG 建立 |
| N39 | 2026-08-02 | ①反思链路接线（CheckReflection→DoReflection→CommitReflection，删除 OnReflectRequest 死回调）②知识库上下文实际注入（LastFormattedContext 缓存替代 STUB） |
| N40 | 2026-08-08 | 新增 `IsTestMode`（.test_mode 标记文件）防自动化测试污染记忆/人格；clean_test_pollution.cjs 清理工具 |
| P4.2 | 2026-08-12 | 新增 PreferencesManager 偏好结构化存储（`pet_preferences.json`，50 条上限淘汰最旧）+ set/query/remove 三工具 + prompt 注入；P4PerceptionTests 10 用例 |
| P5.2 | 2026-08-12 | 新增 TaskTrajectoryManager 任务执行轨迹库（`task_trajectories.json`，30 条上限淘汰最少引用/最旧，bigram Jaccard 相似检索，参考文本附加 referenceCount 计数）+ prompt 注入；P5TrajectoryTests 21 用例 |
| P5.3 | 2026-08-12 | 新增 TaskTemplateManager 任务模板库（`task_templates.json`，30 条上限，5 预置模板）+ query/save/remove 三工具 + openclaw_task 模板参数 |
| Memory Governance P1 | 2026-08-21 | 新增 `MemoryGovernance`；PetMemory 元数据、写入过滤、近似去重、相关性检索、时间衰减、测试模式落盘保护；ChatManager 按当前问题选择记忆 |
| Memory Governance P2 | 2026-08-21 | 移除随机闲聊和低价值工具写入；加入明确信号/置信度/原话交叉验证、durable/episodic/tool/reflection 四层容量、1400 字符注入预算、反思 ID+时间游标 |
| Memory UI P1 | 2026-08-21 | RightPanel 新增「忆境」页：核心事实/长期记忆只读浏览、过期清理、二次确认清空、`@@view:memory` 隔离测试入口 |

## 四、编写注意事项

1. **测试必须开测试模式**：建空文件 `D:\DesktopPetData\.test_mode`（防污染 pet_memory/pet_personality），测后删 + `node scripts/openclaw/clean_test_pollution.cjs`（备份→删测试记忆→回退 totalInteractions→重算 familiarity）
2. **人格触发词敏感**：测试消息仍可能推高 PersonalityManager 计数，务必使用测试模式隔离；记忆写入本身已不再使用宽泛的“我的/工作”关键词直接落盘
3. **知识库异步缓存**：`GetFormattedContext()` 是同步 API 返回协程填充的缓存（可能有 1 帧延迟），不要改成同步阻塞检索
4. **数据根目录统一解析**：所有持久化文件必须以 `DataPathConfig.DataRoot` 为根，不要散落新路径；新增文件先查数据地图表
5. **反思链路不要回退**：历史曾有死回调（OnReflectRequest 恒 null），现在已接线——改 ChatManager 时保持 SendRequestCoroutine → CheckReflection → DoReflection → CommitReflection 链路
6. **`DriftTowardNeutral()` 已由 MotionAgent 接入**：修改 MotionAgent 更新循环时必须保留该调用；如需改变回归速率，应修改调用参数并补充人格测试。
7. **验证方法**：查看 `pet_memory.json` 结构（entries/coreFacts/conversationSummary）与 `pet_personality.json` 五维值；测试后确认无新增测试记忆、totalInteractions 无变化

## 五、第一阶段验证记录

- `build.ps1 -Quick`：宿主用户 `FU\\25295` 编译成功，`Assembly-CSharp.dll` 和 `Assembly-CSharp-Editor.dll` 均重新处理；
- `build.ps1`：完整构建成功，生成最新 `Build/DesktopPet.exe`；
- `node scripts/test/runtime_smoke.cjs --verbose`：通过全部 UI/外置窗口链路，零 `NullReferenceException`，生产记忆 mtime 未变化；
- `@@view:memory` 已纳入隔离运行时冒烟链路，实际打开/返回记忆页通过；
- `MemoryGovernanceTests.cs` 已导入并参与 Editor 测试程序集编译；本轮 `build.ps1 -Quick` 与完整构建通过，Tuanjie 的命令行测试报告仍可能复用旧 `test_results.xml`，因此不把旧的 114/114 计作本轮新增用例结果；运行时隔离冒烟已通过且生产记忆零污染。

## 2026-12-13 长期记忆迁移与回滚

Unity 的 PetMemory 会先读本地 JSON。具备连接条件的正式 Player 再通过 BridgeMemorySync 获取版本并合并变更。SQLite 试用保留该文件，Bridge 为在线写方。角色卡、偏好、人格、知识库和技能进度尚未迁移。

- 数据库 `bridge.sqlite` 版本 1。identity 绑定用户与角色。memory_state 保存文档元数据、当前版本和待投影的前一版本。memories 按顺序保存每条原始对象，并提供 entry_id、tier 生成列，兼容尚无 ID 的条目和未知字段。
- 首次导入保留 JSON 字节和 BOM。在线变更先提交数据库事务，再通过同目录临时文件替换 JSON。中断后若 JSON 仍为前一版本则重建，若已是新版本则校验并确认。遇到其他版本、损坏文件或未知数据库结构时拒绝自动覆盖，先保全两份数据再核对。
- 历史库只处理有明确保存许可的已完成问答和任务状态。删除长期记忆条目不等同于删除历史对话、日志或备份。

### 离线工具

关闭对应数据目录的写入方后运行。使用安装包自带 Node。以下变量为既有输入目录及两个尚不存在的本地输出目录，父目录须已存在。复制前先保留原始目录。迁移仅针对 `pet_memory.json`，不得将输出目录当作完整用户数据备份。

```powershell
& $node scripts/maintenance/bridge_memory_copy.mjs import $legacyDir $newDir $profileId $characterId
& $node scripts/maintenance/bridge_memory_copy.mjs rollback $newDir $rollbackDir $profileId $characterId
```

导入只接受 JSON 源。回滚以只读方式检查数据库身份、版本和镜像一致性，有未完成投影时先以原配置恢复。工具拒绝覆盖已有目录，失败时不要启用未完成的副本。合成数据已验证往返字节一致、角色不匹配拒绝、账号配置不复制。启用条件与范围见[后端审计](bridge-communication.md#2026-12-13-后端-p0-审计与隔离验收)。

## 2026-12-25 该衰减的衰减、不该衰减的不衰减：未完事项非时间衰减与跨进程续接

> 证据口径：隔离分支 `research/memory-continuity-v1`（基于 `research/soul-layer-v1`）上的 EditMode 测试与**隔离离屏 Player（RenderTexture 显存直采，非正式 `Build/DesktopPet.exe`、非原生鼠标投递）**。未合入 `main`，主仓脏工作区未动。

### 分层原则（人体四级记忆对应的代码分工）
- **该快衰的（感觉余韵/注意冲动）保持原时间常数不动**：`AttentionCarry` 朝向/保留余韵（约 5s 尺度）、`LifeContinuity` 的 `residue`/`resolve`（约 3.5s）、`StudyMemory` 的 `Aversion`（40s 衰减）与 `SatisfiedHoldSeconds` 保鲜期、人格向基线回归半衰期 5 天、情绪半衰期 2 小时、`PetMemory` 四层长期记忆的容量与 `expiresAfterDays` 淘汰均未改。
- **不该被时钟抹掉的（已验证进度、未完成目标的存在与事实教训）**：
  1. `StudyMemory`（`Core/M4/StudyMemory.cs`）：**删除了 `Tick` 中 `Exp(-dt/240)` 对 `Progress` 的纯时间衰减**（旧规则 30 分钟 `Exp(-7.5)` 后只剩 **0.055%**，正是 Opus5.5 批评的来源）。现在进度只因真实事实改变而重置（`Discover` 观测值差超阈值）或真实低产会话校正（`Leave`），时间不再擦除已观察进度。
  2. `RoomAttention` 书签（`Core/M4/RoomAttention.cs`）：`Unfinished` 改为按 `bookmark` 有效性判定（目标未实测完成、未失效），不再因 `commitment *= Exp(-dt/75)` 在约 169s 后过期作废；`commitment` 对未结书签保留下限 0.45 作 urgency 调制；书签加分移除了 `portable` 限制（非便携物件的未完工作也能被找回）。瞬时注意焦点 `Target`/`Investment` 在不可用时的原有释放逻辑保持不变。
  3. `RoomBalance` / `RoomThread`：
     - `RoomThread`（原有永不衰减账本，进度只由 `RecordAttempt` 真实观察结果推进）新增无损导出/导入与单调时钟重映射（`RoomThreadPersist.cs` 的 `ExportState`/`ImportState`）：恢复时按 `shift = now - SavedNow` 平移绝对时间戳并保留 `-1d` 哨兵（`ToSnapshot` 哨兵判断改为 `!= -1d`），跨进程单调时钟归零后冷却剩余时间、未完成进度、尝试记录、关闭历史与显式取消墓碑（`Cancelled` 拒绝 `Open` 复活）完整保留；瞬时焦点与遮挡标志不盲目继承（由当前环境重新施加）。遮挡期仍拒绝 `Progressed`/`Resolved` 入账。
     - `RoomThreadStateStore` 提供 `DataContractJsonSerializer` 原子落盘/读取（`.tmp` + `File.Replace` 回退）及 `SaveBalance`/`LoadBalance`（连同 `RoomBalance` 的 `Known` 数组一起导出/恢复）。
     - `RoomBalance.Advance` 中 `Questions.SetOccluded` 改用真实遮挡状态（`PartialOcclusion`/`FullOcclusion`/`Suspended`），不再用 `!time.Observable`（避免单帧时钟间隔非可观测伪造遮挡事件）；`Unfinished` 在 `EvaluateRetry.CanRetry` 时给出随已投入进度与 `Deferred` 恢复加成的回拉（仍乘疲劳折扣、受距离成本与 retry 门禁约束）。
     - **修复「被用户叫一声就永久取消全部目标」调用错误**：`Model3DRenderer.RoomAttention.cs` 原在 `input.Revoked || input.Away` 时调用 `balance.Interrupt(true)`，内部执行 `Questions.CancelAll("withdrawn")`（写入取消墓碑且后续 `Open` 拒绝复活）。现改为 `balance.Interrupt(!_court.Study)`——只有真正退出研究场景才撤回取消；呼唤/权限短暂切换只挂起保留进度（座椅释放等安全行为不变）。显式 `Interrupt(true)` 的取消契约及既有单测保持不变。
- **Soul 日常自主循环接入未完目标账本（`SoulBrain.OpenThreads.cs`）**：
  - `SoulBrain` 新增 `OpenGoals`（`RoomThread` 实例）并挂在 `SoulLedger` 同目录落盘为 `soul_open_threads.json`（DataContract 原子写；状态转移时保存、支持 `PersistOpenGoals()` 立即写盘，`Model3DRenderer.Soul.cs` 在 `rebirth`、周期/退出保存及 `save_open` 收件箱命令中同步保存）。新进程首帧 `TickOpenGoalsPre` 用真实会话单调时钟 `now` 完成 `ImportState` 重锚（进程重启后 `Time.realtimeSinceStartup` 归零也能正确恢复）。
  - 跟踪范围：非说话、非纯静息（排除 `SpeechEmbodied`/`QuietPresence`/`RestSettle`/`SelfSoothe`）的目标与显式心愿。`WristReach`/`RelocateStage`/`OrientGaze` 按**实测身体进度峰值增量**累计 `Progress`（记录历史最佳完成度，重复抬手不累加灌水）；`HoldAttitude` 只跟踪存在、不按时间灌进度。
  - 结局映射（严格只凭环境回执）：`Completed` → `RecordAttempt(Resolved)` 关闭线程；`InterruptedByUser`/`Superseded`（含 `pause`/`HardInterrupt` 硬抢占）→ `Interrupted` 挂起、进度不动、恢复可试；`Blocked`/`SafetyVeto` → `Blocked`（`OnContextChange`/新线索门禁）；`Stalled` → `Failed`（`OnNewClue` 门禁，**不撞墙、也不永久删除愿望**）。
  - 续接候选：恢复时从持久化目标参数重建候选 `SoulIntentOption`，以 `ReasonTag="open_thread:<key>"` 加入 `extraWishes` 进入 `SoulPlanner` **同一竞技场**打分（清洗、多步前瞻、世界模型/账本/内驱照常生效），额外获得一个有界软加分 `OpenThreadScoreBonus = (0.22+0.30*Progress)*(1-0.55*RestNeed)*(1-0.35*(1-Energy))`（上限约 0.22–0.52，绝不强制胜出；尊重冷却/新线索/遮挡门禁，疲劳/用户专注/新刺激照常竞争）。**账本进度绝不被当作完成凭证**——续接后仍要求手腕/位移实时测量达标才判 `Completed`。新增消融位 `SoulPlannerAblation.NoOpenThread=32`（收件箱 `@@sim:soul:ablate:no_open`）。

### 验证结果（代码定稿后实测）
- **EditMode**：最终 XML 时间戳 **2026-12-25 21:24:55**，`total=1153, passed=1148, failed=1, skipped=4`；唯一失败为既有 `LocalToolRouterTests.KeywordFallbackResolvesProjectAndKnownFolderSearchRoots` 硬编码断言路径含 `"Desktop_per_pro"`（worktree 文件夹名为 `memory_worktree` 所致，与改动无关）。新增 `MemoryContinuityTests.cs` **6/6 全部通过**（覆盖：StudyMemory 30min 不缩进度但事实改变重置、书签 30min 不过期且非便携生效、持久化往返时钟重映射/冷却剩余守恒/取消墓碑/遮挡拒绝进度、`RoomBalance` 真中断挂起与显式撤回区分、Soul 未完目标暂停 30min + 跨「新 Brain/新账本/时钟归零」恢复与 `no_open` 消融与 `NoProgress→新线索` 防墙门禁、模拟时钟 1800s 全遮挡下 `RoomClock`→`RoomElapsed`→`RoomBalance.Advance` 不缩进度不造进度且揭开可恢复并落盘往返一致）。既有 `StudyPurposeTests`/`NightWorkshopTests`/`RoomChoiceTests`/`RoomBalanceTests` 等全部通过。
- **隔离离屏 Player 在线验证（Soul 桌面场景，`FU_XUAN_SOUL_SILENT=1` 纯离屏、M17 `m17_active_frac=1.0`，每组含进程 1 与真实杀进程后起的进程 2）**：
  - **完整组 `soul_on`**：硬暂停 `pause:2.5` 严格子窗口 `[+0.3s,+2.3s]` 内 `m17` 停止率 **100%**、`plan_reach<0.06` **100%**，同时 `open_goals` 保持 **1**（目标挂起未丢）。暂停解除后 35s 内出现 `open_resuming` **94 帧（16.18%）**，其中一段连续 **5.59s** 续接 `ot_5_1_2_1_1_0`，段内 Reach 活跃 **100%**、`reach_mean=0.412`、左腕 Y 标准差 **24.9mm**（真实抬手动作，非标签空转）。`save_open` 后杀进程，磁盘 `soul_open_threads.json` 存有 **1** 条未完成线程、最大进度 **0.425**。同 `FU_XUAN_DATA` 起全新进程 2（单调时钟归零）后加载成功，t=5.82 恢复 `open=1`；在 **t=20.37 续接 `ot_2_-1_4_2_0_0`**（26 帧，段内 `reach_mean=0.798`），并于 **t=21.91 以实测回执 `Completed:InvestigateReach`（`plan_reach=0.727`）完成目标**（`open_goals` 1→0、`closed` 1→2）——跨真实进程重启完成「未做完 → 重启记得 → 主动找回 → 身体做到 → 账本关闭」闭环。
  - **消融组 `soul_abl`（`no_open`）**：暂停期、恢复后 35s、重启后 40s 的 `open_goals` 全为 **0**、`open_resuming` 帧数全为 **0**、`p1_saved_unresolved=0`（`open_loaded` 仍为 true 表示空束文件读取成功）。开关因果对比干净。
  - **生产数据与窗口隔离**：生产数据基线（`DesktopPetData`/`DailyData`/`D:\DesktopPetData` 共 **953 个文件**）前后 **0 改、0 增、0 删**。`soul_on` 两进程可见屏幕交叠采样与焦点偷取均为 **0**；`soul_abl` p1 为 0/0，p2 在 801 次 10ms 监控采样中出现 **1 次**可见窗口交叠（10ms 级瞬态），焦点偷取 **0**。

### 负结果、失败与边界（诚实保留）
- **续接是软回拉，不是死磕锁**：恢复后其余帧仍在 `ExpressAffect`/`QuietPresence` 等其它活动间流转（完整组恢复后 `ExpressAffect` 占 351/581 帧）。这是设计选择（共享竞技场公平竞争），不是「100% 黏在一个目标上」；因此也不能仅凭本实验声称「总体目标坚持时长统计显著上升」。
- **预暂停时长不完全配对**：完整组在观察到 `open_key` 后约 1.85s 即暂停，而 `no_open` 组因设计不产生 `open_key` 在 runner 循环里等到了 25s 超时才暂停——故在线对照证明的是**机制存在性与开关因果**，不是「开启后总体坚持度提升多少」的群体统计证明（每组 n=1 连续会话）。
- **书阁外壳在线测试失败、未验证（负结果与主动止损）**：`CourtRoom` 中 `FX_ROOM_CONTINUITY=1` 的接线（含 `cover:on` 测试覆盖注入与 `room_threads_live.json`）通过了 FX_DAILY Player 编译，但在线验收**未通过**：非 `FU_XUAN_SOUL_SILENT` 原生置顶覆盖层每帧自我重置桌面位置，导致实测 660/980 次可见交叠采样和 **288 次前台焦点偷取**，且 t=26.13 时切回 `view=desktop` 使 `SampleTrialClock` 停止推进（`samples=0, unresolved=0`，`RoomThread` 在书阁外壳内从未实际跑起来）。**发现违反离屏约束后立即停止该非静默路径、不再在用户桌面运行**。`RoomThread`/`RoomBalance` 的连续性证据仅来自上述 EditMode 纯 C# 测试；`CourtRoom` 外壳在线行为标记为**未验证**。
- **录像时间戳说明**：任务脚本以 `taskkill` 终止进程确保账本落盘后退出，导致 `frames.time` 用户态小字节缓冲未落盘；AVI 回放帧率按 `soul_trace` 时间跨度恢复（算出约 10.07fps，证实采集确为原速 10fps），录像容器块数与 25/25 抽检 JPEG 解码全部通过。原始 `player.log` 未入归档以避免敏感串外泄。
- **第四级程序性技能记忆仍未解决**：本改动解决的是意图/进度/情节连续性与跨重启续接，**不**等于「夜里练习后明天肌肉技能真的变强」（模型权重/技能习得闭环仍缺）。
- **证据归档与复算**：`E:\_FuXuan_Archive\20261225-memory-continuity-evidence\`（41 个文件，约 27.5 MB；含 `editmode_results_final.xml`、完整 `soul_trace.jsonl` 与 marks、3 段验证通过的 AVI、`online_recompute_report.json`、跨进程 `soul_open_threads` 落盘样本、失败书阁组 `summary_court_cont.json`、`recompute_online.py` 独立离线复算脚本、`README_EVIDENCE.json` 完整负结果说明）。离线复算命令：在归档目录直接运行 `python recompute_online.py`（脚本默认读取自身所在目录的 trace 与 summary，不依赖已删除的 scratch、也不依赖任何推理或 Unity）。
