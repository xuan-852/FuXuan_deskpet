# 单一前端观看网站规范（`docs/site/dist`）

> **强制规约（2026-12-23 起生效）**：本机**只允许存在一个**统一前端观看网站入口：
> - 研发总览入口：[`dist/index.html`](dist/index.html)（`D:\Unity\projects\Desktop_per_pro\docs\site\dist\index.html`）
> - 对外分发手册：[`dist/manual.html`](dist/manual.html)（自动剥离研发页、纪要与内部链接）
>
> 任何分支、任何 Agent 新增的独立 HTML 页面（含 FX Journey 研发纪要、验收板、决策专题页、日常实机对照页）**不得再另起独立观看网站**，最终必须收敛进本站点，经 `build.py` 统一索引后在「纪要」(`#journal`) 中同站浏览。

---

## 一、构建命令

```powershell
python docs/site/build.py --mode dev      # 生成 docs/site/dist/index.html（研发统一入口）
python docs/site/build.py --mode release  # 生成 docs/site/dist/manual.html（分发版，不含内部纪要）
python docs/site/build.py --mode all      # 同时生成两版
```

快捷命令（已统一指向本站点，`E:\FuXuanLab\scratch\20261220-journal\fx.ps1`）：
- `fx site`：构建并打开 `docs/site/dist/index.html`
- `fx journal`：先刷新 FX Journey 源页，再构建并打开 `docs/site/dist/index.html#journal`
- `fx visions`：构建并打开 `docs/site/dist/index.html#visions`

- `build.py` 会自动扫描并注入三类动态内容（仅 `--mode dev`）：
  1. **四家 AI 设想**（`docs/site/visions/*.md`）→ 渲染在「远景」(`#future` / `#visions`) 顶部「四家设想 · 共创总结与开发反推」区域。
  2. **跨分支 HTML 与 FX Journey 统一索引**（`#journal` 纪要工作台）：
     - `E:\FuXuanLab\scratch\20261220-journal\`（FX Journey 主站 `index.html`、`acceptance.html`、`reading-*-review.html`、`2026-12-*.html` 等；以 `file:///` 直连同目录 `.mp4`/`.png`，**不复制大体积视频/压缩包进仓库**）
     - `docs/decisions/*.html`（决策专题页）
     - `scripts/daily/*.html`（各轮实机同屏对照与评审页）
     - `scripts/docs/reading_board.html`（共读验收板）

  3. **工坊**（`#workshop`）按本地任务记录生成。操作入口见第四节。
     [H04.1 目标构思](dist/index.html#workshop:h041) 仅在研发版展示，构建时嵌入 [H04.1 执行提示词](../evidence/H04.1-GOAL.md)。修改任务书后重建研发版即可同步正文与复制按钮。复制不会派单、登记领取或启动推理。[H04 历史协议与停点](dist/index.html#workshop:h04) 保留原判，已移除旧派发按钮。
    [从目标到行动](dist/index.html#workshop:h06exec)（H06 回放，仅研发版）展示离线合成网格上的三轨逐步对照：模型原首批（统一首批口径重放）、仅补通用网格导航（离线反事实，零模型调用）与规划上界（真值枚举 BFS，仅作可达性上界）。数据来自 `data/h06_exec_replay.json`（脱敏合成坐标、动作原语、重算回执与汇总；不含原始请求文本），构建研发版时自动注入。页面标明「事后诊断、非新盲测」；原在线早停首轮与原完整两轮成绩只作单独参考，不与首批修正配对。支持播放/暂停、前后步、批次/结果/执行者筛选与快捷键（空格、←/→、F），不改变工坊账本。
    [H08-K 目标执行与身体舞台](dist/index.html#workshop:h08stage)（仅研发版）第一屏为左右 2.5D 双舞台，区分「LIVE 现场模式（浏览器内实时运行确定性 reducer）」与「REPLAY 证据回放（只读冻结记录）」。现场左侧画布点击：首次打断当前事项（epoch+1、清空未执行队列、已发生差分不回滚），再次点击切换非目标格临时隔板（改变 BFS 路线）；空格暂停/继续（输入框或下拉聚焦时不劫持）。顶部「盲看」（或快捷键 `B`）隐藏臂/来源标签；策略对照可切 A/B/C/D/never_act，「对照方式」可在「换执行器（同一表现器）」与「换身体表现（同一决策）」间切换；证据回放可选 H06 冻结任务、A/B/C/D/PLANNER 臂与「定位首次失败/门拒时刻」，并显示逐项失败原因对照表。下方「K3 外部成果接入面板」提供窄接口契约（`h08-narrow-k3-v1`）、Dot 封存概率分布驱动选工位（工位内目标为 Kimi 衍生）、Grok 封存轨迹动作序列驱动三装置且目标达成由 `room.T` 与预算独立裁定（印记为三位三进制投影的设计映射）、综合样机三个单变量开关，以及仅内存解析的安全 JSON/JSONL 导入器（白名单版本、≤5MiB、拒绝路径穿越与未知版本、纯 `textContent` 渲染）。接入来源切回 `H06 装置世界（默认）` 即为默认行为；切换来源/点击不会写工坊账本。原速无声 canvas 录像、30 分钟模拟和冻结证据只存于实验 scratch 证据目录（不复制进 `dist/`、不在本页内嵌大媒体）；下方「两组原速无声录像原路径…与最差反例一键跳转」折叠卡给出 `file:///` 原路径引用与三个含 D 自身负结果的一键回放定位按钮，完整路径与复算命令见实验交接文档。本页在研发站内的验证为浏览器页面测试，不等同于 WebView2 宿主或 Unity 桌宠本体验收，也不改变工坊任务状态。
     研发首页和「远景」可直达[四层总设计](dist/index.html#workshop:design)，查看世界、灵魂、身体、能力的职责与联调提案。证据快照由 `src/workshop.js` 的 `design()` 维护，独立于任务计数，实验结果变化时应同步更新日期与证据链接。

---

## 二、如何填入四家 AI 的项目设想

直接打开并覆盖粘贴以下四个文件（纯 Markdown / 纯文本均可，即使删掉头部 `---` 配置行也能正常构建）：

- [`visions/ai_1.md`](visions/ai_1.md)
- [`visions/ai_2.md`](visions/ai_2.md)
- [`visions/ai_3.md`](visions/ai_3.md)
- [`visions/ai_4.md`](visions/ai_4.md)

可选头部字段（保留更好看，不填也有默认值）：

```markdown
---
title: 给这条设想起个短标题
model: GPT / Claude / Gemini / DeepSeek 等
summary: 一句话摘要（可选）
---
正文直接粘贴……
```

粘贴保存后执行 `python docs/site/build.py --mode dev`，刷新 `docs/site/dist/index.html#visions` 即可查看；后续需要调前端排版时直接说明即可。

---

## 三、分支 HTML 收敛与迁入原则

1. **禁止再另建新站点**：各分支（`codex/*`、`research/*` 等）产出的独立评审 HTML、报告 HTML、验收 HTML，统一通过 `build.py` 的 `collect_journal_pages()` 自动收编进 `#journal`。
2. **禁止把大媒体塞进主仓**：临时 `.mp4` / `.zip` 继续留在 `E:\FuXuanLab\scratch\<任务>\` 或 `E:\_FuXuan_Archive\`；HTML 页面通过同目录相对引用或 `file:///` 链接复用，不复制进 `docs/site/dist/`。
3. **FX Journey 迁移口径**：在 `20261220-journal` 的历史媒体与脚本完成正式拆分迁移前，FX Journey 通过 `docs/site/dist/index.html#journal` 内嵌访问，不再作为另一套顶层导航网站对外宣传或单独跳转脱离主站。
4. **安全边界**：`build.py` 注入的四家设想正文一律按纯文本节点（`textContent`）安全解析渲染，不使用 `innerHTML` 执行任意 HTML/脚本。`template.html` CSP 仅在本地页面框架上放行 `frame-src 'self' file:`。
5. **新分支收口自检**：合入或交付前确认新建的 `.html` 落在 `docs/decisions/`、`scripts/daily/`、`scripts/docs/` 或 `docs/site/visions/` 下，并跑一次 `python docs/site/build.py --mode dev` 确认能在 `#journal` 看到；不要修改 `dist/` 手工产物，一切修改回到 `src/`、`data/`、`visions/` 或 `build.py`。


## 四、工坊 · 太卜司的一日一夜

[任务池](dist/index.html#workshop) · [路线草案](dist/index.html#workshop:routes) · [联调与实证](dist/index.html#workshop:evidence) · [协作规则](dist/index.html#workshop:guide)

### 当前主线 · 她自己的事

[H01 自主立意](dist/index.html#workshop:open) 展示去掉预填目标的 32 对离线轨迹。仅研发版嵌入 `data/soul_open.json`，切换实验可对照模型原始轨迹和独立程序回放。见[实验记录](../evidence/soul-open.md)。

[H00 三日观察](dist/index.html#workshop:observe) 是 S01 前的离线模拟入口。派单信息为静态快照，接单看 Agent Mail 线程 `fx-soul-h00`。在页面手动导入 5 MB 以内的脱敏 `soul_report.json`，按 A–H 分组、作息和世界切换，展开节点查看目标、尝试、回执、后续和模拟 F2。仅在当前页内存中读取，不写账本。刷新或清除视图后重新导入。

快照根对象含字符串 `updated` 和数组 `runs`。每条运行含 `group`（A–H）、`status`、`timeline` 数组，可补充字符串 `model/profile/world/summary/proof`。节点含字符串 `time`，可补充字符串 `event/goal/action/result/next/f2`。虚拟三日不计作真实三天。

[四层总设计与五项验收](dist/index.html#workshop:design) · [第一项 S01](dist/index.html#workshop:S01) · [独立评审 S07](dist/index.html#workshop:S07)

一次只推进一段完整体验。先说明改善哪一刻、复用什么、结果交给谁、用户能看到什么变化。S01 对齐同一事项记录，通过后并行接入 S02 世界、S03 灵魂、S04 身体、S05 能力。四项通过后，S06 在同一隔离构建里交叉对照决策与表演，S07 独立核验自主提出、持续在意、经历塑造选择、意外且合理、观众看得懂。证据不足保留待审。任务通过数与体验结论分开记录。共 37 项，原 30 项保留原状态。

### 体验目标与拆分

洞天是用户窗口后的整屏住处。夜色会改变天光，身体有疲劳和恢复，正在做的事情有进度和代价。用不同经历对照她继续投入、暂时放下或休息的选择。揭开窗口不触发欢迎，不补演用户没看到的动作。工作、个人探索和共同创作可以相互影响，保留私人内容需经同意。

- [任务定义](data/workshop.json)保存冻结基线、四份原文对应的 12 个草案节点、共同接口和任务。路线引用同一批编号。某个条件通过，全体引用方同时可见。下一节点只提请讨论，不自动批准开发。
- 一期共 30 项。W01–05 管时间与空间，L01–06 管日常和身体，C01–06 管创造与工作。早期讨论的 P01–03 对应工坊数据、交互和审核流程，已在本站实现，不再重复发包。保留 P04 证据核对、P05 首夜联调。另列 IN01–03 三项体验实证。这些编号只在工坊内生效，与共读的 RD/IN 旧账本分开。
- [长台边安静的一分钟](dist/index.html#workshop:R08) 共 8 项。沿用 [P8 观察基线](../evidence/room-repose.md)。R01 表演参考、R02 双手卸力、R03 休息中的注意力通过后接 [R05 站姿联调](dist/index.html#workshop:R05)。R01 与 R04 动作能力探测通过后接 [R06 长台全身动画](dist/index.html#workshop:R06)。R05 与 R06 可并行，分别预约文件、错开同一 Unity 工程的构建。两项通过后由 R07 接入自主选择，R08 独立静音盲评。
- 2026-12-23 起按[硬约束第 1–3 节](../governance/AGENT_CONSTRAINTS.md)选线。R06 使用隔离 Player 比较三种坐姿，选一种贯通坐下、重定向、换支撑与起身。动画按可见接触、轮廓和过渡验收。物理双门禁只管动力学研究，原研究暂停。[旧实验](../evidence/rest-ledge.md)和原交接记录可从 R06 详情查阅。账本中的 supersede 保存换版边界，旧领取和退回仅归档，新任务重新领取并独立复核。
- 把静音 15 秒、真实遮挡 30 分钟、连续 3 天日用分开验证。模型意见、代码、隔离构建、原生输入和真人体验分别记录。已通过代表该项审核完成，结果可能仍然是负面的。请查具体结论。
- 共读的原有派单器仍可拟稿。任务池以[本机交接记录](data/workshop_events.json)为准。工坊不会自动发消息、预约文件、赋予工具权限或启动桌宠。

### Agent 的固定入口

从主仓根目录执行。先按项目规则读治理文件，运行 `list` 取得本轮主线优先、其余按共用路线数量排列的候选。用 `show` 查完整任务包。请使用自己在 Agent Mail 登记的身份。网页的“复制取单说明”仅复制操作流程，选择身份后还可复制具体领取命令。

```powershell
python -B docs/site/workshop.py list
python -B docs/site/workshop.py list --all
python -B docs/site/workshop.py show W01
```

下方是命令格式。把 ID、NAME 与说明文字换成实值。成功领取后再检查和预约文件，未取得预约不得编辑。任务范围仅指实现，交接事件与统一网站由命令更新。隔离证据按仓库规则存放，勿写入私人数据、令牌或大媒体。

```powershell
python -B docs/site/workshop.py claim ID --as NAME
python -B docs/site/workshop.py submit ID --as NAME --note "结果、未通过项及局限" --proof "版本与证据位置"
python -B docs/site/workshop.py return ID --as NAME --note "复现条件和返工要求"
python -B docs/site/workshop.py takeover ID --as NAME --note "接管理由"
python -B docs/site/workshop.py approve ID --as NAME --note "独立复核结论" --proof "独立证据位置"
python -B docs/site/workshop.py release ID --as NAME --note "代码与预约的交接情况"
```

审核退回后原领取人用 submit 重新交付。接管者继续提交，另请未实施该项的审核人复核。release 只退领，不改工作区、不解除 Agent Mail 预约。当前协作名单见 [workshop.py](workshop.py)。署名与证据引用依赖受信任的本机协作，命令不验证真实身份或证据内容。

### 状态与恢复

同一份主仓内共用账本。写入前重放历史，核对依赖、文件冲突与署名，独占写入后原子替换并重建研发页。浏览器刷新读取最新快照，不用 localStorage 写任务。若账本成功但重建失败，先查 show 再重跑 `python -B docs/site/build.py --mode dev`，不重复登记。若看到锁占用，先检查是否正在构建或写账本。异常退出遗留的锁需在确认无写入者后处理。多个工作树、跨机器同步和身份认证不在此版范围内。

回归检查用 `python -B docs/site/test_workshop.py`，临时目录按项目要求指向本次登记的 scratch。测试不领取正式任务。本次检查同时覆盖统一站点、四条路线、任务状态和分发版隔离，因此读取了远景原文、共读旧账本实现和站点生成器。

### H09 观星手记

研发版 `#workshop:h09` 接入 H08-D 的 M 更新、H08-G 的 W2 预测（两者移植到 JS）和 H08Core 实际寻路、门禁及接触回执。实验代理共用一份状态。浏览器 localStorage 的 workshop.h09.v1 只存当前实验，刷新可接续，切换房间、经历或重开会覆盖。没有接入 Unity、F2 或生产记忆。

两座仪器对应四个操作。初始偏好和房间履历来自不同模拟任务，映射由本轮指定。新经验把房间编号状态的奇偶作为线索，把灯色是否改变作为二值反馈。目标偏好由开发者给定，找能单独改变一盏灯的记录对。只从历史预测，最多向前看三步。按缺失对照、新鲜度、未完目标、偏好和路程选一步，实际接触后用回执重算。落空是人为注入的无变化回执。每个分支按当前状态推演，只有选中一边进入本局。

在仓库根目录运行 `node docs/site/test_h09.js holdout`（也可换 dev、main），`node docs/site/test_h09_long.js` 和 `node docs/site/test_h09_control.js`。后两项是追加对照。复用 H08 的 12 个留出房间 × 2 份经历，完整策略 23/24 找齐，119 步，无完全重复的转换。906 B 提前停下。保留手记和完成条件、移除新对照加分，2/24 找齐。只保留当下图案，24 局均耗尽 32 步观察期，768 次有 668 次重复转换。分支有相关性，不作独立样本推断。此结果只说明显式目标与记忆能协同，未证明持久自主兴趣。

