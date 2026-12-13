# 系统 6：外置角色包与多角色交付准备（含流萤无资产模板）

## 1. 作用

落地春节北极星 **系统 6（平台瘦身与多角色生态）** 的底层契约与离线验收工具：
- 将角色身份、四层人格卡、视觉/表情槽位、21 骨骼 Humanoid 骨架声明与分角色记忆命名空间解耦至外置 `Characters/<packId>/character.json`；
- 在仓库内只保留**无资产模板**（零第三方 3D 模型/贴图/音频入库），为后续“流萤（Firefly）”及其他角色本地投放即用提供确定性校验与安全护栏。

## 2. 架构与交付物

| 路径 | 角色 | 说明 |
|---|---|---|
| [`schemas/character-pack.v1.json`](../../schemas/character-pack.v1.json) | 清单契约（Draft 2020-12） | 定义 `packId`、版权来源声明、21 骨骼标准、对齐 `FuXuanVisualProfile` 的视觉安全范围、4 层人格与分角色记忆隔离规则 |
| [`characters/templates/character.template.json`](../../characters/templates/character.template.json) | 通用无资产模板 | 新角色空白起点（`assetlessTemplate: true`） |
| [`characters/templates/fuxuan/character.json`](../../characters/templates/fuxuan/character.json) | 符玄参考清单 | 对齐现行 `FuXuanCharacterCard` 与 `FuXuanVisualProfile`，显式允许仅 `fuxuan` 迁移旧根目录记忆 |
| [`characters/templates/firefly/character.json`](../../characters/templates/firefly/character.json) | 流萤交付准备模板 | 完整 4 层流萤人格卡、青金主题色、VRM 表情槽位与独立记忆命名空间 `characters/firefly/`（无任何模型二进制） |
| [`scripts/role_pack/validate_character_pack.py`](../../scripts/role_pack/validate_character_pack.py) | 离线校验器 | 纯 Python 标准库（零 GPU / 零 Unity），检查契约字段、路径穿越、密钥泄露、分角色隔离及 `--strict-assets` 资产哈希/体积 |
| [`scripts/role_pack/test_validate_character_pack.py`](../../scripts/role_pack/test_validate_character_pack.py) | 离线单元测试 | 覆盖模板校验、填充模型 SHA-256 校验、路径穿越拦截、跨角色记忆污染拦截、骨骼缺失与密钥泄露拦截 |

### 验证命令（纯离线，无需 Unity / GPU）

```powershell
python scripts/role_pack/validate_character_pack.py characters/templates
python -m unittest discover -s scripts/role_pack -p "test_*.py" -v
```

当用户将合法取得的本地流萤模型放入外置目录 `Characters/firefly/model/firefly.vrm`，填写 `sha256` 并将 `assetlessTemplate` 置为 `false` 后，执行：

```powershell
python scripts/role_pack/validate_character_pack.py --strict-assets <外置目录>/Characters/firefly/character.json
```

## 3. 系统 2 至 5 尚需配合项（流萤端到端交付缺口清单）

本分支仅完成系统 6 契约、模板与离线校验，端到端切角色运行仍需以下跨系统配合（明确边界，未在本分支修改主线运行时代码）：

| 协同系统 | 尚需配合项 | 涉及现有模块 | 优先级 |
|---|---|---|---|
| **系统 2（前端与视觉）** | 1. WebView2 前端读入当前激活 `character.json` 的 `visual.theme`（`accentHex` / `secondaryHex` / `avatarPath` / `bubbleBadgeText` / `displayName`），解除 `frontend/app.js` 中“符玄/太卜司”硬编码文案与头像；<br>2. 前端设置页增加角色包切换列表与状态回显（通过桥接端点同步当前 `packId`）。 | `frontend/app.js`、`frontend/index.html`、`code/desktop_unity/openclaw_bridge.js` | **P0** |
| **系统 3（人格与分角色记忆）** | 1. `DataPathConfig` 新增 `ActiveCharacterId` 与 `ActiveCharacterDataRoot`（`Path.Combine(DataRoot, "characters", packId)`），并在 `PetMemory` / `PersonalityManager` / `MotionMemoryManager` / `BridgeMemorySync` 中按角色隔离读写，**仅对 `fuxuan` 兼容迁移旧根目录数据**；<br>2. 将 `FuXuanCharacterCard` 抽象为通用 `CharacterCardLoader`，直接从 `character.json` 的 `persona` 4 层字段编译提示词，不再硬编码符玄提示词。 | `DataPathConfig.cs`、`PetMemory.cs`、`PersonalityManager.cs`、`FuXuanCharacterCard.cs`、`LocalRoleplayPromptBuilder.cs`、`BridgeMemorySync.cs` | **P0** |
| **系统 4（桌面感知与管家）** | 1. 感知提醒、工作复盘与气泡通知文案从当前激活角色卡获取称呼（`selfPronoun` / `userAddress`）与口吻风格，避免流萤模式下弹出“本座”或“太卜司”文案；<br>2. 感知白名单与隐私开关保持全局或按用户配置共享，但不把角色特定日记写入共享层。 | `DesktopPet.cs`、通知/气泡生成与 `IdleChatGenerator` | **P1** |
| **系统 5（电脑操作与多代理协作）** | 1. 工具调用结果汇报与多代理任务进度卡文案解耦角色称谓；<br>2. 严格保留 62 工具审批护栏与安全边界，禁止外置 `character.json` 通过 `persona` 覆盖系统审批规则或注入危险工具免审批指令。 | `ToolEngine/`、`ChatManager.cs`、`openclaw_bridge.js` | **P1** |
| **系统 1/6（运行时 VRM 导入桥接）** | 运行时接入 UniVRM（或预导入 Humanoid Prefab）加载 `model.relativePath`，按 `expressions.slots` 绑定 `FuXuanExpressionController`，按 `heightMeters / soleLiftMeters` 归一化脚底与动作小脑输入。 | `Model3DRenderer.cs`、`FuXuanExpressionController.cs`、`FuXuanVisualProfile.cs` | **P0（上桌必经）** |

## 4. 注意事项

- **版权红线**：仓库内严禁提交任何第三方角色模型（`.vrm`/`.fbx`/`.pmx`）、贴图或音频；`license.noEmbeddedThirdPartyModel` 必须恒为 `true`。
- **路径与记忆隔离红线**：`character.json` 内所有路径必须为包内相对路径（禁 `..` / 盘符 / 逃逸符号链接）；除 `fuxuan` 外一律禁止读取旧根目录记忆，防跨角色记忆串台。
