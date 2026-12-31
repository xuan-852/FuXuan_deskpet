# 系统 6：外置角色包与多角色运行时（含系统 2/3 解耦与流萤闭环）

> 白龙隔离装配保留 r47dragon，在 r47eyes 中改用带眼骨和眨眼形变的本地角色包。已验证 Unity 导入、身高、材质、M17 运动和眼球实际转动。尚未开放日用切换。详见 [R47 证据和边界](../evidence/r47-activity-and-sight.md)。

## 1. 作用

落地春节北极星 **系统 6（平台瘦身与多角色生态）** 及 **系统 2（前端）/ 系统 3（人格与分角色记忆）** 的多角色运行时解耦：
- 新增角色原则上只需提供外置 `Characters/<packId>/character.json` 与本地合规模型（VRM/GLB 或 MMD PMX/FBX），无需改动核心程序；
- Bridge 存储统一收敛于 `18abad7` 的 `bridge-storage.mjs`（`bridge.sqlite` + `pet_memory.json` 原子镜像 + crash 恢复），消灭双库并存；
- 角色切换由 WebView2 → Bridge → Unity 实时贯通，原子取消在途回合/审批/任务，全部记忆与人格状态绑定 `characterId` + `characterEpoch` + `revision`，彻底免疫慢回写与快速 `A→B→A` 串台。

## 2. 架构与交付清单（`feat/spring-role-pack-s6`）

### 第一优先级：多角色运行时与存储统一
| 模块 | 路径 | 职责 |
|---|---|---|
| 清单契约 | [`schemas/character-pack.v1.json`](../../schemas/character-pack.v1.json) | Draft 2020-12 角色包 Schema（21 骨骼、视觉安全范围、4 层人格、记忆隔离） |
| 统一存储底座（P0-1） | [`bridge-storage.mjs`](../../code/desktop_unity/bridge-storage.mjs) 和 [离线回滚](../../scripts/maintenance/bridge_memory_copy.mjs) | `openRoleStorage(dataRoot, characterId, env)` 保留原独立数据根的角色身份。桌宠默认以符玄为主角色，其他角色使用 `characters/<packId>/bridge.sqlite` 与独立 JSON 镜像 |
| 纯文件系统注册表（P0-4） | [`code/desktop_unity/character-pack-registry.mjs`](../../code/desktop_unity/character-pack-registry.mjs) | 负责模板/外置包发现、`active_character.json` 指针持久化、符号链接逃逸拦截、GLB/PMX 二进制头校验，以及全量资产（模型 + 物理配置 + 头像 + `model/` 同级贴图）暂存、SHA-256 复验与失败自动回滚（不再持有独立 SQLite 库） |
| 通用加载器与真实导入 | [`code/desktop_unity/Assets/Scripts/RolePack/CharacterPackModels.cs`](../../code/desktop_unity/Assets/Scripts/RolePack/CharacterPackModels.cs)<br>[`code/desktop_unity/Assets/Scripts/RolePack/CharacterPackLoader.cs`](../../code/desktop_unity/Assets/Scripts/RolePack/CharacterPackLoader.cs) | `DiscoverPacks`（支持源码仓与便携/安装目录 `BaseDirectory/characters/templates`）、`ImportPackFromDirectory` 全量资产原子复制 + SHA-256 复验 + 回滚、`SyncFromBridge`、代际递增切换与回退 `fuxuan` |
| 通用人格卡与对话复位 | [`code/desktop_unity/Assets/Scripts/RolePack/CharacterCardLoader.cs`](../../code/desktop_unity/Assets/Scripts/RolePack/CharacterCardLoader.cs)<br>[`code/desktop_unity/Assets/Scripts/ChatManager.cs`](../../code/desktop_unity/Assets/Scripts/ChatManager.cs)<br>[`code/desktop_unity/Assets/Scripts/ChatManager.ContextBuilder.cs`](../../code/desktop_unity/Assets/Scripts/ChatManager.ContextBuilder.cs)<br>[`code/desktop_unity/Assets/Scripts/ChatManager.Memory.cs`](../../code/desktop_unity/Assets/Scripts/ChatManager.Memory.cs) | 非 `fuxuan` 角色切出硬编码 `Resources/SystemPrompt.txt`，按 `CharacterCardLoader` 动态拼装 4 层人格、示例与 Lorebook；`HandleCharacterSwitched` 联动 `ResetSessionForCharacterSwitch` 清空历史/摘要/知识缓存；后台反思写回受 `IsWritebackCurrent` 护栏保护 |
| 分角色记忆与代际锁（P0-2） | [`code/desktop_unity/Assets/Scripts/BridgeMemorySync.cs`](../../code/desktop_unity/Assets/Scripts/BridgeMemorySync.cs)<br>[`code/desktop_unity/Assets/Scripts/PetMemory.cs`](../../code/desktop_unity/Assets/Scripts/PetMemory.cs)<br>[`code/desktop_unity/Assets/Scripts/Live2DFramework/ActionAgent/PersonalityManager.cs`](../../code/desktop_unity/Assets/Scripts/Live2DFramework/ActionAgent/PersonalityManager.cs)<br>[`code/desktop_unity/Assets/Scripts/Live2DFramework/ActionAgent/MotionMemoryManager.cs`](../../code/desktop_unity/Assets/Scripts/Live2DFramework/ActionAgent/MotionMemoryManager.cs) | `BridgeMemorySync` 全程绑定 `characterId`、`characterEpoch`、`revision`，快速 `A→B→A` 切换立即更新 `_baseline` 并丢弃旧 `epoch` 滞后响应；`PersonalityManager` 与 `MotionMemoryManager` 迁移至 `DataPathConfig.ResolveCharacterDataFile` 并订阅切换重载 |
| Bridge / 前端 / Unity 实时联动（P0-3） | [`code/desktop_unity/phase2-authority.mjs`](../../code/desktop_unity/phase2-authority.mjs)<br>[`code/desktop_unity/openclaw_bridge.js`](../../code/desktop_unity/openclaw_bridge.js)<br>[`code/desktop_unity/Assets/Scripts/BridgeRuntime.cs`](../../code/desktop_unity/Assets/Scripts/BridgeRuntime.cs)<br>[`frontend/app.js`](../../frontend/app.js) | `/v1/characters/select` 原子取消在途回合/审批/任务并推进 `epoch`；`BridgeRuntime.ApplyControl` 监测 `activeCharacterId` / `characterEpoch` 变化后触发 `ToolConfirmManager.CancelPending()`、`CharacterPackLoader.Shared.SyncFromBridge(...)`、`ChatManager.ResetSessionForCharacterSwitch(...)` 与 `Model3DRenderer.ApplyCharacterAdaptation(...)` |
| 便携包与安装器清单（P0-5） | [`installer/build-portable.ps1`](../../installer/build-portable.ps1)<br>[`installer/build-installer.ps1`](../../installer/build-installer.ps1)<br>[`installer/verify-acceptance.cjs`](../../installer/verify-acceptance.cjs) | 打包并验收 `bridge-storage.mjs`、`character-pack-registry.mjs`、`schemas/character-pack.v1.json`、`characters/templates/**`、`scripts/maintenance/bridge_memory_copy.mjs` 及 `scripts/role_pack/{validate_character_pack,package_mmd_pack}.py`，确保脱离源码仓也可独立发现模板并启动 |

### 第二优先级：3D 角色接入准备（零修改训练代码）
| 模块 | 路径 | 职责 |
|---|---|---|
| 外置模型加载器 | [`code/desktop_unity/Assets/Scripts/Model3D/RoleAdapter/IExternalCharacterModelLoader.cs`](../../code/desktop_unity/Assets/Scripts/Model3D/RoleAdapter/IExternalCharacterModelLoader.cs) | `VrmModelLoaderAdapter`（GLB 魔数头校验 + `com.vrmc.univrm` 插件位）与 `HumanoidPrefabLoaderAdapter`（支持 `pmx_imported`/`fbx_humanoid` 文件存在性探测） |
| 骨架/比例/表情/物理适配 | [`code/desktop_unity/Assets/Scripts/Model3D/RoleAdapter/CharacterRigAdapter.cs`](../../code/desktop_unity/Assets/Scripts/Model3D/RoleAdapter/CharacterRigAdapter.cs)<br>[`code/desktop_unity/Assets/Scripts/Model3D/Model3DRenderer.cs`](../../code/desktop_unity/Assets/Scripts/Model3D/Model3DRenderer.cs) | `Model3DRenderer.ApplyCharacterAdaptation` 应用角色身高/视觉限幅并记录外置模型探测结果，同时兼容日文后缀与经典前缀（如 `左腕`、`左足D`）骨骼别名映射 |
| 动作基模风格接口 | [`code/desktop_unity/Assets/Scripts/Model3D/RoleAdapter/IMotionFoundationAdapter.cs`](../../code/desktop_unity/Assets/Scripts/Model3D/RoleAdapter/IMotionFoundationAdapter.cs) | `MotionStyleCondition` 与 `MotionFoundationRouter`，不触碰 G3.1 / L2 训练脚本 |

### 第三优先级：流萤实模打包工具与离线模板
- **流萤模板**：[`characters/templates/firefly/character.json`](../../characters/templates/firefly/character.json)（已根据实模 `流萤3.0.pmx` 校准 `heightMeters = 1.65` 与 21 核心骨骼 `boneAliases`）。
- **本地 MMD 打包器**：[`scripts/role_pack/package_mmd_pack.py`](../../scripts/role_pack/package_mmd_pack.py)（纯标准库，可将本地合规 `.zip/.pmx` 自动解析为外置 `pmx_imported` 角色包并生成 `sha256`、`boneAliases`、66 项表情槽与贴图目录；第三方资产不入库）。

---

## 3. 分项独立验收记录

### 2026-12-19 第 9B 单主工程集成

- Windows 下资产安装到 `CharacterPacks/<packId>`，旧 `Characters` 只参与发现。大小写不同无法隔离目录，更新包不得替换 `characters/<packId>` 中的记忆。默认符玄长期记忆由 Unity 和 Bridge 共用根目录 `pet_memory.json`。
- 切换前先读目标存储。目标损坏时保留旧会话、控制代次与写入器。切换后，记忆修改必须携带读取时的 `characterId`、`characterEpoch` 和 `revision`。本地原版符玄沿用 `FuXuanCharacterCard` 的称谓、示例与设定，流萤使用自己的角色卡。
- 随包 Node 22.22.3 和系统 Node 24.16.0 分别于 00:42:36、00:43:01 完成存储 8 项和 JSON、SQLite 双模式 Phase 2、审批恢复及流萤合成资产 E2E。新增角色包重装、目标镜像损坏与无身份旧写回验证。Python 离线校验 9 项通过。
- Quick 通过。00:46:52 的 Unity EditMode XML 共 616 项，612 通过、0 失败、4 跳过（既有默认目录 1 项、Everything 3 项）。新增 4 项验证角色包回滚与重装、重启后拒绝过期切换、资产与记忆分离、两角色本地称呼和背景隔离。下方为 S6 分支先前的单项记录。

### 3.1 角色包真实性验收
- **结论：通过（离线 + 实模打包验证）**
  - `python -m unittest discover -s scripts/role_pack -p "test_*.py" -v`：**9/9 PASS**；`validate_character_pack.py` **3/3** 仓库模板 PASS。
  - **真实流萤 MMD 资产实测**：基于用户本地 `file/流萤/星穹铁道—流萤_...zip`（`流萤3.0.pmx`，28,407 顶点 / 750 骨骼 / 66 表情形态 / 实测身高 1.650 m），经 `package_mmd_pack.py` 生成外部完整包（含 `model/firefly.pmx` + 8 张贴图 PNG + `assets/avatar.png`），`validate_character_pack.py --strict-assets` **0 errors PASS**，21 核心骨骼缺失 **0 个**。
  - Node 注册表与 C# `CharacterPackLoader.ImportPackFromDirectory` 均实测通过：外部目录全量资产复制 + SHA-256 复验 + 损坏 PMX/GLB 拦截 + 覆盖失败（`simulateFailAfterBackup`）原子回滚保留原有效包。

### 3.2 Bridge 集成验收
- **结论：通过（JSON + SQLite 双模 + 脱离源码仓便携环境，零污染生产记忆）**
  - `node --check`：`openclaw_bridge.js`、`phase2-authority.mjs`、`bridge-storage.mjs`、`character-pack-registry.mjs`、`frontend/app.js` 全部语法通过。
  - `scripts/test/bridge_storage.cjs`：**7/7 PASS**（BOM 导入、崩溃投影修复、重启回合/任务脱敏、60/20 上限、Profile 身份锁、`bridge_memory_copy.mjs` 迁移回滚、双角色互不串台）。
  - `scripts/test/bridge_phase2.cjs`：PASS（鉴权、500B 世界状态、隐私撤回、审批审计、记忆 CAS）。
  - `scripts/test/bridge_approval_recovery.cjs`：PASS（审批失败保留重试与并发 409 锁）。
  - `scripts/test/role_pack_firefly_e2e.cjs`：**JSON 模式 + SQLite 模式双通过**：覆盖外部多资产目录导入与失败回滚、符玄旧记忆兼容、切换取消在途回合与审批、旧角色滞后写回 `409`、快速 `A→B→A` 后旧 `characterEpoch` 写回 `409`、隔离便携目录脱离源码仓启动发现模板、SQLite 退出重启恢复、`bridge_memory_copy.mjs rollback`。
  - 真实流萤 PMX 包经 HTTP `POST /v1/characters/import` + `POST /v1/characters/select` + `GET /v1/characters/firefly/avatar`（SQLite 模式）全链路通过。

### 3.3 Unity 实机 / 编译验收状态
- **C# 离线编译与核心单测：通过**
  - Roslyn `csc.exe` 链接 Tuanjie 真实托管 DLL（`UnityEngine*.dll`、`Live2D.Cubism.dll`、`Newtonsoft.Json.dll` 等）编译 `Assets/Scripts/**/*.cs`：**249 个脚本 0 编译错误**。
  - Tuanjie Mono 运行 `RolePackP0SelfTest.exe`：**PASS**（覆盖 C# `CharacterPackLoader.ImportPackFromDirectory` 全量资产与回滚、`SyncFromBridge`、`CharacterCardLoader` 提示词隔离、`BridgeMemorySync` 快速 `A→B→A` 过期 `epoch` 响应丢弃、真实流萤 PMX 探测 `Loaded`、`MotionFoundationRouter` 风格条件绑定）。
- **本轮仍未验收**
  1. 正式 Windows Player 重打及原生键鼠联调。
  2. **桌面端 3D 流萤实机网格渲染与 WebView2 实机交互截图**：虽已完成 `流萤3.0.pmx` 二进制解析、`boneAliases` 与 `BlendShape` 槽位映射，但 PMX 运行时网格加载插件/Prefab 转化及实机切换画面尚未在完整 `DesktopPet.exe` 窗口内截图录屏；若以 `.vrm` 路线交付仍需在 `Packages/manifest.json` 引入 `com.vrmc.univrm`。
  3. **真实安装包生成与目标机静默安装**：`installer/build-portable.ps1`、`installer/build-installer.ps1` 与 `installer/verify-acceptance.cjs` 的文件清单已更新并核对，但尚未产出完整安装包的 `DesktopPet-Setup.exe` 实机安装验收。

## 4. 注意事项

- 严禁向 Git 仓库提交任何第三方 `.vrm`/`.fbx`/`.pmx`/贴图/音频文件或 `ChatConfig.cs`/真实密钥；
- 外置角色包 `persona` 仅影响对话风格，**严禁**覆盖 62 工具审批护栏与安全边界；
- 除 `fuxuan` 外一律禁止读取旧根目录 `pet_memory.json`，杜绝跨角色记忆串台；SQLite 模式下必须显式提供 `FU_XUAN_PROFILE_ID` 与 `FU_XUAN_CHARACTER_ID`。
