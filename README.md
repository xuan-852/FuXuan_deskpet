# 符玄桌面生命体 — FuXuan Embodied Desktop Companion

<div align="center">

![引擎](https://img.shields.io/badge/引擎-团结引擎%20Tuanjie%202022.3.62t7-purple)
![平台](https://img.shields.io/badge/平台-Windows%2010%2F11%2064位-green)
![表现](https://img.shields.io/badge/表现-3D%20番剧级渲染%20%2B%20XPBD%20衣发-blue)
![前端](https://img.shields.io/badge/前端-原生%20WebView2%20轻玻璃态-teal)
![工具](https://img.shields.io/badge/工具-65%20声明%20%2F%2062%20注册%20%7C%20危险审批-orange)
![架构](https://img.shields.io/badge/架构-双轨隔离%20(main%20%2F%20research)-red)

**「穷观妙算，天机尽显。」**

一个以**符玄**为主体打造的 Windows 桌面具身 AI 伴侣项目：  
从早期的 Live2D 对话桌宠出发，持续演进为**拥有物理身体、独立人格、环境感知、自主行为与持续学习能力的桌面数字生命体**。

</div>

---

## 一、我们最终想做什么

本项目源于对**符玄**这一角色的喜爱，目标不是做一个“播预设动画 + 关键词复读”的提线木偶，而是让符玄真正以**连续、可理解、可打断、可恢复**的方式活在你的桌面上：

- **真实物理身体**：她能在桌面上自然散步、观察、休息、坐在任务栏边缘；受到外力时调整重心，失衡时摔倒并自主爬起，而不是靠查表播片或假坐姿凑数。
- **懂分寸的贴身伴侣**：在你专注工作时安静守候，在你需要时能对话、能记住长期相处点滴、能可靠地调用本机工具与多代理协作帮你把事情真正办成。
- **随相处持续成长**：随着时间推移，她逐渐熟悉自己的身体、桌面环境以及你的使用习惯。

项目分三个演进阶段，**当前主攻第一阶段向第二阶段的过渡**：

| 阶段 | 核心目标 |
| --- | --- |
| **第一阶段** | 拥有稳定、自然、可控制的物理身体 |
| **第二阶段** | 能够根据环境与意图自主使用身体，完成现实桌面交互 |
| **第三阶段** | 能够主动探索环境、学习新技能并形成长期个体差异 |

### 角色与交付定位

- **符玄（项目主体与长期个人伴侣）**：项目的出发点、核心原动力与实机研究主体。所有前沿具身能力与物理控制探索均优先在符玄隔离版本中验证与沉淀。
- **流萤体验版（春节前朋友分发线）**：作为阶段性里程碑（DDL）面向朋友交付的体验版本，只开放已经成熟、经过验证的功能（对话、记忆、基础运动、成熟交互与独立安装），用于收集真实用户的上手反馈。

---

## 二、系统架构全景

项目采用**“大脑—意图—运动控制—物理身体—感知反馈”**分层闭环，并与本地 `Node.js Bridge`（`:19876`）和原生 `WebView2` 前端协同：

```text
                       认知大脑
          人格、三层长期记忆、主观意志、65 工具与 OpenClaw
                          ↓
                      意图管理
          目标、约束、优先级、ControlEpoch 跨端抢占与取消
                          ↓
            ┌───────────────────────────┐
            │   B · 上位运动控制模型      │◄────────────┐
            │   选择、调控、维持运动意图   │             │
            └─────────────┬─────────────┘             │
                          ↓                           │
            ┌───────────────────────────┐             │
            │   GPC · 通用运动基模       │             │
            │   全身协调与连续动作生成     │◄──────┐     │
            └─────────────┬─────────────┘       │     │
                          ↓                     │     │
              物理身体（3D 赛璐璐 + XPBD）        │     │
                          ↓                     │     │
               全身轻量传感器 ── 快速保护反射 ────┘     │
                          ↓                           │
            ┌───────────────────────────┐             │
            │   C · 运动预测与评价       │─────────────┘
            │   预期偏差、稳定性、进度评估 │
            └─────────────┬─────────────┘
                          ↓
             经验记录与三时间尺度持续学习
```

### 通信与运行时分层

```text
Unity 3D 透明桌面舞台 (Tuanjie 2022.3.62t7)
  ├── 3D 番剧级着色器 + XPBD 衣发 + BodyPoseCommit 统一姿态提交
  ├── 本地 System 1 (<100ms 呼唤/抓取/注视快路径) + 4 环 RTOS 节律
  ├── --l2-realtime 共享内存实时姿态桥（断连 >80ms 平滑回退安全站姿）
  └── HTTP JSON (x-bridge-token) ──→ openclaw_bridge.js (:19876，三端状态权威)
                                       ├── WebView2 轻玻璃态前端（对话/任务/记忆/皮肤）
                                       ├── WebSocket ──→ OpenClaw Gateway (:18789) / LLM
                                       └── Python 工具链（PPT/Word/Excel/LaTeX）
```

---

## 三、截至 2026-12-16 的真实推进状态

> 本仓库严格遵循**双轨隔离**（见 [`docs/governance/AGENT_CONSTRAINTS.md`](docs/governance/AGENT_CONSTRAINTS.md)）：`main` 仅保留稳定可日用能力；物理控制研究与多角色交付在独立分支推进，未通过双门禁前不合入 `main`。

| 系统 | 当前进展 | 下一阶段重点 |
| --- | --- | --- |
| **3D 视觉与舞台** | 3D 赛璐璐番剧着色器、球面脸光、方向轮廓光、XPBD 衣发、`BodyPoseCommit` 与 `--l2-realtime` 实时桥已落地 | 衣发物理精修、过渡消抖与真实接触反馈 |
| **AI 大脑与工具** | 本地优先（Ollama）+ 可选云端对话；65 声明 / 62 注册工具 + 危险审批闭环；OpenClaw 外部任务代理 | 与新物理身体控制系统深度联动 |
| **人格与记忆** | 五维人格（5 天半衰期）+ 情绪状态（2 小时半衰期）+ 三层记忆；分支已验证分角色 SQLite 存储与回滚 | 长期持续成长与身体经验结合 |
| **前端与通信** | 原生 WebView2 轻玻璃态前端 + 东方气韵/节日皮肤；Bridge 三端权威与 `ControlEpoch` 抢占已建 | 正式版集成、原生宿主重开与全量回归 |
| **桌面感知与隐私** | 4 Hz 桌面状态消费、`WorldStateSnapshot`（500B / 5s 失效）、隐私黑名单熔断、心流让位、WinRT 授权视线 | 真实桌面接触、倚靠、坐下与攀爬舞台 |
| **物理运动基模** | 已完成 `G3.3 → G3.5` 步态/转向探索、`G4.0` 引入 NVIDIA GPC、`G4.1` 冻结 GPC 的 PEFT 配对评测 | **主攻 `G4.2`（`B + GPC + C` 独立控制与反馈闭环）** |
| **双角色交付** | 符玄隔离客户端已跑通定点走停/出屏返回（12/20 动作已接）；流萤体验版已验证加载、独立记忆与窗口恢复 | 符玄攻关真实控制；流萤完成春节前朋友版验收 |

---

## 四、核心设计原则与工程红线

详细架构与开发见解见 [**`docs/PROJECT_OVERVIEW.md`**](docs/PROJECT_OVERVIEW.md)，仓库强制红线见 [**`docs/governance/AGENT_CONSTRAINTS.md`**](docs/governance/AGENT_CONSTRAINTS.md)：

1. **双轨隔离**：`main`（日用稳定）与 `research/*`（物理控制研究）严格隔离；永久废止假坐姿与离线坐姿烘焙。
2. **五项运动控制原则**：大脑定目的与约束；身体自主选步态；快速保护拥有临时干预权；传感器形成持续闭环反馈；持续学习走授权记录 → 离线仿真 → 独立验证 → 可回滚更新。
3. **安全与隐私底线**：屏幕/UIA/剪贴板输入一律作为只读不可信数据隔离；自主陪伴通道（L1/L2）零工具权；危险工具必须用户显式审批；密钥严禁入库。
4. **事实诚实优先**：不伪造工具结果，不靠演戏掩盖失败，五类验证证据（代码 / 隔离 Player / 正式构建 / 离线仿真 / 原生键鼠实机）绝不混同。

---

## 五、快速上手与构建验证

### 环境要求
- **OS**：Windows 10 / 11 64 位
- **Unity**：团结引擎 Tuanjie `2022.3.62t7`
- **Node.js**：用于运行 `code/desktop_unity/openclaw_bridge.js`（`:19876`）
- **Python 3.10+**：用于办公文档生成与 `research/` 物理仿真训练（日用客户端运行不强制依赖）
- **LLM**：本地 Ollama（默认优先）或可选云端 API（通过环境变量/本地配置提供，严禁提交密钥）

### 常用构建与验证命令
```powershell
# 1. C# 编译快速检查（改 C# 后必跑）
.\build.ps1 -Quick

# 2. Unity EditMode 单元测试（核验 logs/build/test_results.xml）
.\build.ps1 -RunTests

# 3. 完整构建正式桌面客户端 → Build/DesktopPet.exe
.\build.ps1

# 4. 检查桥接服务语法
node --check code/desktop_unity/openclaw_bridge.js

# 5. 无记忆污染的隔离冒烟测试
node scripts/test/smoke/runtime_smoke.cjs
```

> 隔离测试铁律：调试与测试必须通过 `FU_XUAN_DATA` 指向临时目录（或使用 `runtime_smoke.cjs`），避免污染生产记忆与人格数据。

---

## 六、文档导航

| 文档 | 定位 |
| --- | --- |
| [`docs/PROJECT_OVERVIEW.md`](docs/PROJECT_OVERVIEW.md) | **核心架构、演进脉络与开发见解总览**（读懂全项目的最佳入口） |
| [`docs/governance/AGENT_CONSTRAINTS.md`](docs/governance/AGENT_CONSTRAINTS.md) | **仓库级强制红线**（双轨隔离、门禁、隐私与证据口径） |
| [`docs/README.md`](docs/README.md) | `docs/` 文档目录总索引与 10 个核心模块文档入口 |
| [`record/Latex/report.pdf`](record/Latex/report.pdf) | **符玄桌面生命体完整技术白皮书与开发编年史**（23 页论文式架构报告，含矢量架构图与索引；源码见 [`record/Latex/report.tex`](record/Latex/report.tex)） |
| [`AGENTS.md`](AGENTS.md) | AI 协作快速入口、命令清单与防乱规约 |
| [`docs/third-party-and-model-licensing.md`](docs/third-party-and-model-licensing.md) | 第三方模型与动作数据许可边界 |

---

## 七、模型与版权边界

本仓库仅包含程序源码、架构文档与合规工程脚本，**不将受版权保护的第三方角色模型、纹理、动作或素材作为公开分发承诺**。本地运行的符玄（及体验版流萤）模型资产均为本地合法自备资源，第三方动作训练数据严格区分清权发布集（如 100STYLE `CC BY 4.0`）与本地研究对照集。详见 [`docs/third-party-and-model-licensing.md`](docs/third-party-and-model-licensing.md)。
