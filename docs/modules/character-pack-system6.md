# 系统 6：外置角色包与多角色运行时（含系统 2/3 解耦与流萤闭环）

## 1. 作用

落地春节北极星 **系统 6（平台瘦身与多角色生态）** 及 **系统 2（前端）/ 系统 3（人格与分角色记忆）** 的多角色运行时解耦：
- 新增角色原则上只需提供外置 `Characters/<packId>/character.json` 与本地合规模型，无需改动核心程序；
- 角色切换原子隔离会话、在途异步请求、工具审批、后台任务与分角色 SQLite 长期记忆，同时 100% 兼容原符玄数据；
- 预留 3D 模型加载、骨架/比例/表情/物理适配与动作基模风格条件接口，与 Codex 的 G3.1/L2 训练线完全解耦。

## 2. 架构与交付清单（`feat/spring-role-pack-s6`）

### 第一优先级：多角色运行时
| 模块 | 路径 | 职责 |
|---|---|---|
| 清单契约 | [`schemas/character-pack.v1.json`](../../schemas/character-pack.v1.json) | Draft 2020-12 角色包 Schema（21 骨骼、视觉安全范围、4 层人格、记忆隔离） |
| 通用加载器 | [`code/desktop_unity/Assets/Scripts/RolePack/CharacterPackModels.cs`](../../code/desktop_unity/Assets/Scripts/RolePack/CharacterPackModels.cs)<br>[`code/desktop_unity/Assets/Scripts/RolePack/CharacterPackLoader.cs`](../../code/desktop_unity/Assets/Scripts/RolePack/CharacterPackLoader.cs) | 角色包发现（`Characters/` 优先于模板）、契约与 SHA-256 校验、代际递增切换、持久化恢复与失败自动回退至内置 `fuxuan` |
| 通用人格卡 | [`code/desktop_unity/Assets/Scripts/RolePack/CharacterCardLoader.cs`](../../code/desktop_unity/Assets/Scripts/RolePack/CharacterCardLoader.cs)<br>[`code/desktop_unity/Assets/Scripts/LocalRoleplayPromptBuilder.cs`](../../code/desktop_unity/Assets/Scripts/LocalRoleplayPromptBuilder.cs) | 解除 `LocalRoleplayPromptBuilder` 对 `FuXuanCharacterCard` 的硬编码，按激活角色动态编译 4 层提示词、意图示例与 Lorebook |
| 分角色记忆与切换隔离（Unity） | [`code/desktop_unity/Assets/Scripts/DataPathConfig.cs`](../../code/desktop_unity/Assets/Scripts/DataPathConfig.cs)<br>[`code/desktop_unity/Assets/Scripts/PetMemory.cs`](../../code/desktop_unity/Assets/Scripts/PetMemory.cs)<br>[`code/desktop_unity/Assets/Scripts/ChatManager.cs`](../../code/desktop_unity/Assets/Scripts/ChatManager.cs) | `DataPathConfig.ResolveCharacterDataFile` 按 `characters/<packId>/` 隔离（仅 `fuxuan` 兼容读取旧根目录）；`PetMemory.ReloadForCharacter` + `IsWritebackCurrent` 防串台；`ChatManager.ResetSessionForCharacterSwitch` 作废在途请求与队列 |
| Bridge SQLite 分角色存储 | [`code/desktop_unity/character-pack-store.mjs`](../../code/desktop_unity/character-pack-store.mjs)<br>[`code/desktop_unity/phase2-authority.mjs`](../../code/desktop_unity/phase2-authority.mjs)<br>[`code/desktop_unity/openclaw_bridge.js`](../../code/desktop_unity/openclaw_bridge.js) | 基于 Node 24 内置 `node:sqlite`（`role_store.sqlite`）持久化 `active_character_id`、分角色 CAS 记忆与分角色会话；新增鉴权端点 `GET /v1/characters`、`POST /v1/characters/select`、`POST /v1/characters/import`、`GET /v1/characters/:packId/avatar`；切角色自动取消在途回合/审批/任务，旧角色延迟写回返回 `409` |
| 前端多角色同步 | [`frontend/index.html`](../../frontend/index.html)<br>[`frontend/app.js`](../../frontend/app.js)<br>[`frontend/styles/app.css`](../../frontend/styles/app.css) | 顶栏角色切换胶囊 + 偏好设置角色包卡片；切换后及 SSE 推送时自动同步名称、徽章、头像（无资产角色自动生成主题色 SVG 徽标）、主色、气泡称谓、空态文案与分角色记忆列表 |

### 第二优先级：3D 角色接入准备（零修改训练代码）
| 模块 | 路径 | 职责 |
|---|---|---|
| 外置模型加载器 | [`code/desktop_unity/Assets/Scripts/Model3D/RoleAdapter/IExternalCharacterModelLoader.cs`](../../code/desktop_unity/Assets/Scripts/Model3D/RoleAdapter/IExternalCharacterModelLoader.cs) | 可插拔模型加载注册表（`VrmModelLoaderAdapter` 内置离线 GLB/VRM 魔数头校验 + `com.vrmc.univrm` 插件位；`HumanoidPrefabLoaderAdapter` 兼容现有 FBX/PMX 预制体） |
| 骨架/比例/表情/物理适配 | [`code/desktop_unity/Assets/Scripts/Model3D/RoleAdapter/CharacterRigAdapter.cs`](../../code/desktop_unity/Assets/Scripts/Model3D/RoleAdapter/CharacterRigAdapter.cs) | 21 骨骼完整性检查、身高比例归一化（基准 `1.48 m`）、足底偏移、视觉安全限幅、表情槽位映射与外置 `physics_spec.json` 路径解析 |
| 动作基模风格接口 | [`code/desktop_unity/Assets/Scripts/Model3D/RoleAdapter/IMotionFoundationAdapter.cs`](../../code/desktop_unity/Assets/Scripts/Model3D/RoleAdapter/IMotionFoundationAdapter.cs) | `MotionStyleCondition`（Froude 步频缩放等形态/风格条件）与 `MotionFoundationRouter`，与 Codex 的 G3.1/L2 训练线完全解耦 |

### 第三优先级：流萤交付闭环与验证边界
- **模板与离线校验**：[`characters/templates/firefly/character.json`](../../characters/templates/firefly/character.json)、[`scripts/role_pack/validate_character_pack.py`](../../scripts/role_pack/validate_character_pack.py)、[`scripts/role_pack/test_validate_character_pack.py`](../../scripts/role_pack/test_validate_character_pack.py)
- **端到端闭环脚本**：[`scripts/test/role_pack_firefly_e2e.cjs`](../../scripts/test/role_pack_firefly_e2e.cjs)（使用隔离临时 `FU_XUAN_DATA` 与合法合成 GLB/VRM 测试夹具）

## 3. 已验证 vs 未验收边界

- **已实测通过（纯离线 / 隔离数据目录，零污染生产记忆）**：
  1. 离线 Python 契约校验（3/3 模板）与 8 项单元测试；
  2. Roslyn `csc.exe` 编译 6 个新增 C# 文件零告警并跑通全套多角色加载/切换/回退/重启恢复/GLB 头校验/动作路由断言；
  3. Node Bridge 语法检查、既有 `bridge_phase2.cjs` 回归通过、`role_pack_firefly_e2e.cjs` 流萤全链路闭环（导入 → `--strict-assets` SHA-256 → 符玄旧数据兼容 → 切流萤原子打断在途回合与审批 → 旧角色记忆写回 `409` 拦截 → 流萤对话与独立 SQLite 记忆 → 反复互切零串台 → 退出重启自动恢复流萤与记忆）通过；
  4. `frontend/app.js` 语法检查通过。
- **明确标记未验收项（待后续具备条件后补验）**：
  1. **Unity Editor 全量编译与 `build.ps1 -RunTests`**：本分支在独立 worktree 中推进，未触碰主仓 `main` 与生产 `Build/DesktopPet.exe`，合入主线前需在带 `Library/` 的主工程运行 `.\build.ps1 -RunTests`；
  2. **真实流萤 VRM 模型的 3D 实机渲染与上桌录屏**：当前 `Packages/manifest.json` 尚未引入 `com.vrmc.univrm`，且仓库严禁入库第三方模型资产；待引入 UniVRM 并由用户本地放入合规流萤 `.vrm` 后，补验 3D 蒙皮、表情 BlendShape 与 SpringBone 实机画面；
  3. **WebView2 真实窗口点击切角色视觉截图**：本次仅验证前端脚本语法与 Bridge HTTP/SQLite 闭环，原生 WebView2 实机交互截图待合并后与桌面端一并验收。

## 4. 注意事项

- 严禁向仓库提交任何第三方 `.vrm`/`.fbx`/`.pmx`/贴图/音频文件；
- 外置角色包 `persona` 仅影响对话风格，**严禁**覆盖 62 工具审批护栏与安全边界；
- 除 `fuxuan` 外一律禁止读取旧根目录 `pet_memory.json`，杜绝跨角色记忆串台。
