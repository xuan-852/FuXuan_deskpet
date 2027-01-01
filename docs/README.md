# 📚 docs/ 文档总索引

> **2026-12-31** · 已更新 R36 组件装配与运行核验入口。
> **AI 加载入口**：每次开发任务先读根目录 [`AGENTS.md`](../AGENTS.md) 与最高红线 [`governance/AGENT_CONSTRAINTS.md`](governance/AGENT_CONSTRAINTS.md)，再按任务包的 `contextManifest` 或 [`generated/document-map.md`](generated/document-map.md) 按需加载；本文件用于人类与 AI 快速导航。

---

## 一、目录分层（目录位置即状态）

```text
docs/
├── ../record/Latex/           权威论文式技术白皮书与演进编年史 (report.tex / report.pdf)
├── PROJECT_OVERVIEW.md        早期架构与运动研究沿革（2026-12-16）
├── governance/                仓库级强制红线与工程治理约束
├── decisions/                 跨模块架构决策与顶层设计基线
├── guides/approved/           已批准可下发实施的功能指导文档
├── guides/proposed/           讨论中的功能指导草案
├── modules/                   14 个核心子系统模块文档（作用/架构/迭代/注意）
├── truth/                     已验证的代码与运行时事实记录
├── evidence/                  阶段验收与回归证据
├── lessons/                   研发经验与复盘教训
├── archive/                   已归档的历史报告、冻结路线图与旧版评估
└── generated/                 脚本自动生成索引（禁止手工编辑）
```

> 刷新自动索引命令：`node scripts/docs/generate_document_map.cjs`

---

## 二、首选阅读与核心入口

| 文档 | 定位 | 适用时机 |
| --- | --- | --- |
| [`../README.md`](../README.md) | 《第一颗星》目标、R36 结构、构建与隔离验证 | 首次了解项目 |
| [`../FuXuanNext/README.md`](../FuXuanNext/README.md) | Next 独立内核与 R51 迁移盘点 | 复现 P0–P3.5 离线对照和 [Next 整机验收](../FuXuanNext/architecture/host.md) |
| [`modules/component-runtime.md`](modules/component-runtime.md) | R36 组件装配、版本替换与运行报告 | 看清日用版选了哪些组件、谁实际执行过 |
| [`PROJECT_OVERVIEW.md`](PROJECT_OVERVIEW.md) | **核心架构、演进脉络与开发见解总览（2026-12-16）** | 回顾早期架构与 G4.2 路线 |
| [`governance/AGENT_CONSTRAINTS.md`](governance/AGENT_CONSTRAINTS.md) | **最高优先级工程红线**（双轨隔离、双门禁、隐私与证据口径） | **任何开发、测试或 Git 操作前必读** |
| [`../AGENTS.md`](../AGENTS.md) | AI 协作入口、常用命令、铁律与防乱规约 | AI 代理开工前 |
| [`site/README.md`](site/README.md) | **单一前端观看网站规范**（`docs/site/dist/index.html`、FX Journey 收敛与三家 AI 设想入口） | 查看或新增评审 HTML、更新项目设想 |
| [`../record/Latex/report.pdf`](../record/Latex/report.pdf) | **符玄桌面生命体完整技术白皮书与演进编年史**（23 页论文体例，源码 [`../record/Latex/report.tex`](../record/Latex/report.tex)） | 系统性研读架构设计、RTOS、3D 动作与完整历史演进 |

---

## 三、活跃工程规范（`docs/` 根目录）

| 文档 | 作用 | 阅读时机 |
| --- | --- | --- |
| [`development-standards.md`](development-standards.md) | 权威开发规范（编码、测试、UI 终端触发协议等） | 编写代码或测试前 |
| [`build-workflow.md`](build-workflow.md) | 编译工作流（构建入口、授权/沙箱问题与验证闭环） | 修改 C# 后构建或排查构建问题 |
| [`code-truth-architecture.md`](code-truth-architecture.md) | R36 整机装配入口与历史架构审计 | 调整子系统架构前 |
| [`embodied-intelligence-guidance.md`](embodied-intelligence-guidance.md) | 具身智能能力边界与安全约束 | 设计或验收具身行为前 |
| [`encoding-protocol.md`](encoding-protocol.md) | 全仓 UTF-8、BOM 与行尾规范 | 排查乱码或新增脚本/配置前 |
| [`installer-plan.md`](installer-plan.md) | Windows 安装包与分发方案（Inno Setup / 随包 Node） | 打包分发或制作体验版安装包前 |
| [`token-saving-architecture.md`](token-saving-architecture.md) | 省 Token 基础架构与成本闸门 | 调整对话上下文或模型路由前 |
| [`token-cost-testing.md`](token-cost-testing.md) | Token 消耗测试与成本保护规范 | 涉及云端调用测试前 |
| [`api-key-billing-attribution.md`](api-key-billing-attribution.md) | API Key 归属与账单核对边界 | 核查云端消耗归属前 |
| [`third-party-and-model-licensing.md`](third-party-and-model-licensing.md) | 第三方模型与动作数据许可边界 | 引入模型或训练数据集前 |

---

## 四、关键架构决策（`docs/decisions/`）

| 文档 | 定位 |
| --- | --- |
| [M22 目标与验收](decisions/2026-12-20-m22.html) · [首轮实机记录](evidence/m22-integration.md) | 全身控制交接、RTOS 观察反馈、研究播放器与日用分批合入范围 |
| [`decisions/2026-12-10-embodied-physical-life-vision.md`](decisions/2026-12-10-embodied-physical-life-vision.md) | 具身桌面生命体长期愿景（物理身体、生理稳态与自主成长） |
| [`decisions/2026-12-05-physiology-inspired-motion-architecture.md`](decisions/2026-12-05-physiology-inspired-motion-architecture.md) | 符玄 3D 生理启发式控制架构与 RTOS 四级循环 |
| [`decisions/2026-12-03-embodied-perception-autonomy-and-tri-tier-convergence.md`](decisions/2026-12-03-embodied-perception-autonomy-and-tri-tier-convergence.md) | 桌面感知、自主栖息与三端权威收敛 ADR |
| [`decisions/2026-12-02-six-systems-northstar-and-acceptance.md`](decisions/2026-12-02-six-systems-northstar-and-acceptance.md) | 六大系统顶层验收标准与春节前 v2.0 节奏 |
| [`decisions/2026-09-24-product-experience-and-project-goals.md`](decisions/2026-09-24-product-experience-and-project-goals.md) | 产品体验原则（陪伴存在感、交互清晰感、工作完成感） |
| [`decisions/documentation-governance.md`](decisions/documentation-governance.md) | 文档治理与任务分发规范 |

---

## 五、模块文档（`docs/modules/`，每份含「作用 / 架构 / 迭代 / 注意」）

| 模块 | 文档 | 覆盖范围 |
| --- | --- | --- |
| AI 对话 | [`modules/ai-chat-system.md`](modules/ai-chat-system.md) | ChatManager 轮环、本地/云端路由、Token 优化 |
| 工具系统 | [`modules/tool-engine.md`](modules/tool-engine.md) | 65 工具（声明 65 / 注册 62）、分级审批、执行链路 |
| 动作系统 | [`modules/action-agent.md`](modules/action-agent.md) | 决策循环、动作验证闭环与安全护栏 |
| Live2D 渲染 | [`modules/live2d-rendering.md`](modules/live2d-rendering.md) | Live2D 历史渲染管线与参数映射 |
| 对话界面 | [`modules/chat-ui.md`](modules/chat-ui.md) | 桌面气泡、IMGUI 历史与前端界面演进 |
| 桥接通信 | [`modules/bridge-communication.md`](modules/bridge-communication.md) | C# ↔ Node Bridge (:19876) ↔ Gateway / Python |
| 记忆人格 | [`modules/memory-personality.md`](modules/memory-personality.md) | 三层记忆、五维人格、本地知识库 |
| 编码协议 | [`modules/encoding-protocol.md`](modules/encoding-protocol.md) | UTF-8、BOM 与乱码排查 |
| 办公工具 | [`modules/office-tools.md`](modules/office-tools.md) | PPT / Word / Excel / LaTeX 生成链路 |
| Next 独立内核 | [`modules/next-kernel.md`](modules/next-kernel.md) | 架构边界、替换组件、重放与依赖检查 |
| 组件装配 | [`modules/component-runtime.md`](modules/component-runtime.md) | R36 整机 YAML、端口契约、实现替换与执行回执 |
| 运行时状态 | [`modules/runtime-readiness.md`](modules/runtime-readiness.md) | 启动自检、请求状态、停止恢复与云端保护 |
| 多角色运行时 | [`modules/character-pack-system6.md`](modules/character-pack-system6.md) | 角色包导入、切换与记忆隔离 |
| 灵魂层 | [`modules/soul-layer.md`](modules/soul-layer.md) | 非脚本心智—真实账本—连续参数身体闭环与跨日习惯 |
| 三位一体切片 | [`modules/trinity-continuum.md`](modules/trinity-continuum.md) | 掌中星印任务/审批投影与黄昏退潮→独处→撞见距离导演 |

---

## 六、历史归档（`docs/archive/`）

7–9 月期间的历史阶段测评报告（`project-evaluation-*`、`ui-acceptance-*`、`tool-benchmark-*`）、已冻结的旧版路线图与任务清单（`desktop-assistant-roadmap.md`、`task-inventory.md`、`optimization.md`）、Live2D 节日皮肤专项评测及早期排障记录均已统一归档至 [`archive/`](archive/)，仅供追溯历史背景，不再作为现行开发入口。
