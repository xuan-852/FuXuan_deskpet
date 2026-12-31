# 桥接通信 — C# ↔ Node.js ↔ Python 三层链路

> **文档作用**: 本模块文档描述桌宠「通信桥接」子系统的**代码真相**——Unity C#（`OpenClawBridge.cs`）↔ Node.js 桥接服务器（`openclaw_bridge.js`，:19876）↔ OpenClaw Gateway（WebSocket :18789）↔ Python 脚本（办公/LaTeX 生成）的完整链路、端点契约、鉴权方式、超时与健壮性机制。**改任何端点/工具/通信相关代码前必读**。
> **基本架构**: `OpenClawBridge.cs`（静态类，UnityWebRequest HTTP JSON）→ `openclaw_bridge.js`（Node http server，鉴权 `x-bridge-token`，请求 per-session 锁，任务心跳）→ ①WebSocket→OpenClaw Gateway（:18789，GATEWAY_TOKEN 自动从 openclaw.json 读取）②异步 `execFile`→Python/LaTex 子进程（临时 JSON 传参）。端点：`/health`/`/search`（GET）/`/task` 系列（POST+轮询+审批）/`/compile_latex`（POST）/`/generate_office`（POST）。端口 19876，PM2 管理（进程名 `openclaw-bridge`）。
> **开发历史迭代**: run#7 修复并发响应错位（请求串行锁）；8/5 认证失败（GATEWAY_TOKEN 自动轮换读取）；8/7 BOM 导致 JSON.parse 失败（strip BOM）；任务不可重试错误分类（烧 token 元凶修复）；2026-08-12 Phase A 新增 `/generate_office` 端点（Python 办公生成器链路）；2026-08-12 Phase B 任务可视化：实时事件订阅（tool/item/approval）→ steps 收集去重 + `GET /task/{id}` 返回 `steps`/`pendingApproval` + `POST /task/{id}/approve` 审批回执；2026-08-12 Phase C 并行化（per-session 锁）+ exec 审批打通（`exec.approval.resolve`）。
> **编写注意事项**: ①新端点必须鉴权（x-bridge-token）+ 放 404 前 + 更新 404 文案；②返回统一 `{success:bool,...}` 或 `{success:false,error:"..."}`；③PM2 进程勿手动 kill/start，改桥接后 `pm2 restart openclaw-bridge --update-env`；④PS 5.1 写 JSON 带 BOM，Python 读文件用 `utf-8-sig`；⑤JS 2 空格缩进，请求体必须 `Buffer.concat` 收集（body += chunk 会截断中文）；⑥密钥不入库，日志禁含 Token。

## R46 日用项目入口（2027-01-01）

日用配置通过 `ui.projects46` 让 `RightPanel.WebChat.cs` 在创建 WebView 时向该子进程传入 `FX_R45_PROJECTS=1`。按 F2 后在「任务进度」查看项目与委托。工作委托须经宿主确认，确认后可能调用已配置的网关、模型和工具。日用普通聊天继续使用本地模式。

部署时，版本目录内的 `Bridge/` 须包含对应的前端、角色模板、Node 依赖入口和 `code/desktop_unity/reading/starmaking/task-lamp.cjs`。漏掉任务灯会导致启动失败。当前 PM2 实例的 `openclaw-bridge` 已指向 R46。认证会话返回 `unityReady=true` 与 `projectDelegation=1`，本机提供的前端脚本与安装包一致。重启电脑后的服务恢复尚未验证，PM2 保存路径仍为旧脚本。勿为切换单个服务保存整台机器的 PM2 状态。

[验证范围](../evidence/r46-integrated.md) 包含模拟网关与实际会话检查。没有向真实项目提交工作。项目隔离范围沿用下节说明。

## R45 项目委托（2027-01-01 隔离验证）

WebView 宿主读取 `FX_R45_PROJECTS=1` 后，原有「任务进度」面板提供项目切换和「交给符玄」。须同时使用新版宿主、前端与 Bridge。项目标识允许 1 至 64 个 ASCII 字母、数字、点、下划线和短横线，首位限字母或数字。委托正文限单行 600 个 UTF-16 代码单元。宿主确认框显示项目和原文，默认取消。确认后宿主携带鉴权向既有 `POST /task` 发送 `task` 和 `delegation`。网页无法直接取得令牌。此开关控制宿主入口，Bridge 仍以鉴权和会话状态为准。

- `delegation` 包含 `projectId`、`origin=webview`、`instanceId`、`epoch`、`requestId`。Bridge 在等待网关前校验并登记 UUID v4，连接完成时复核 epoch。旧实例、过期请求和同一 epoch 重复提交返回 409。回包丢失时前端提示查询进度，不自动重投。
- 任务列表、审批、详情和取消均按 `?projectId=...` 取当前项目。无项目的旧请求仅访问原任务。切项目时清除旧界面并丢弃迟到结果。项目任务审批绑定当前审批 ID，只允许单次决定。网关事件缺少可归属会话时禁止猜测项目归属。
- 新聊天和普通停止保留已受理的后台项目委托。显式取消、全局紧急停止和隐私限制仍生效。项目记录保存在 Bridge 进程内，重启后不恢复。项目名只区分任务归属，文件权限与工作目录仍由执行端决定，普通聊天也未按项目持久化。

隔离 Node 套件通过 37 项，含本地 HTTP、模拟网关和模拟页面事件。WebView 宿主已编译并打包。尚未在真实账户下点击确认、执行外部工具或验证跨重启恢复。

## 本机日用桥接启动（2026-12-21）

仓库根目录沿用 CommonJS。Unity 子目录的 `package.json` 单独声明 ES 模块，供 `openclaw_bridge.js` 使用 `import.meta.url`。删除该声明会导致本机 Node 在连接网关前直接报语法错误。用 `node --check code/desktop_unity/openclaw_bridge.js` 复核。切换本机日用数据目录时先创建该账户的可写目录，确保 PM2 应用与日用 Player 指向同一目录。只更新 `openclaw-bridge` 的环境并定向重启，不改其他应用。

本机实测健康接口的 connected 和 openclaw_ready 均为真，已鉴权的 GET /v1/session 返回 200。网关就绪不能代替 Unity 心跳或本地模型实际回答的验证。不把鉴权值、用户会话或环境转储写入说明。

## `/v1/runtime` 心跳回包 `taskWorld` 只读投影（2026-12-26 已验证）

`POST /v1/runtime`（Unity 每 0.18s 心跳）回包在原有 `profile`、`turn`、`approvals` 基础上新增可选字段 `taskWorld`：由 `code/desktop_unity/task-world-projection.mjs` 的 `createTaskWorldProjector({ now })` 生成，并实际调用 `reading/starmaking/task-lamp.cjs` 的 `projectTaskLamp`（原先未被主程序调用的孤儿模块已接入）。旧客户端忽略未知字段不破坏兼容，`bridge_phase2.cjs`、`bridge_approval_recovery.cjs`、`bridge_storage.cjs` 回归通过。

- 字段白名单（15 个视觉标量/ID）：`state`（`idle/queued/running/awaiting-approval/done/failed/cancelled/unknown`）、`taskId`、`approvalId`、`origin`（`task`/`native`/null）、`tone`、`level`、`pulse`、`alpha`、`residue`、`awaitingApproval`、`failed`、`success`、`stale`。
- **隐私铁则**：该字段严禁携带命令、`task` 正文、审批 `description` 或 `error` 报错文本；终态余晖 TTL（failed 45s / done 12s / cancelled 5s）由投影器记录首次进入终态时间计算，不会随轮询重置。
- **打包依赖**：凡把 Bridge 模块拷贝到独立 `bridge` 目录的脚本/安装器，必须同时拷贝 `task-world-projection.mjs` 与 `task-lamp.cjs`（模块兼容 `reading/starmaking/task-lamp.cjs` 相对路径与平铺 `task-lamp.cjs` 两种布局）。相关测试暂存清单与 `installer/build-portable.ps1` 已同步。下游消费见 [`trinity-continuum.md`](trinity-continuum.md)。

---

## 一、文档作用

- **服务对象**: 开发者 + AI 编码代理。任何涉及桥接端点新增/修改、Unity 侧调用方法、Python 脚本接入、鉴权配置、超时调整的改动。
- **回答的问题**:
  - 通信链路长什么样？每个环节用什么协议？
  - 有哪些端点？各自参数/鉴权/超时是什么？
  - Token 怎么配置的？轮换机制是什么？
  - 任务系统（/task）怎么工作？心跳/熔断怎么做的？
- **关联文档**: `development-standards.md` 二章（组件通信规范，唯一权威）｜`modules/tool-engine.md`（依赖桥接的工具）｜`modules/office-tools.md`（办公生成链路）｜`code-truth-architecture.md` 6.3（OpenClawBridge 真相）

## 二、基本架构

### 2.1 通信链路总览

```
C# (OpenClawBridge.cs) --HTTP JSON, x-bridge-token--> openclaw_bridge.js (:19876)
                                                        |--WebSocket--> OpenClaw Gateway (:18789, GATEWAY_TOKEN)
                                                        |--execFile（异步）临时JSON--> Python scripts (scripts/office/ 等)
```

### 2.2 鉴权与配置

| 项 | 值 | 说明 |
|----|-----|------|
| `BRIDGE_PORT` | 19876 | env `BRIDGE_PORT`，默认 19876 |
| `BRIDGE_TOKEN` | 仅 env `BRIDGE_TOKEN` | Unity 必须带 `x-bridge-token` 头；不再回退到 Gateway Token |
| `GATEWAY_TOKEN` | env `GATEWAY_TOKEN` || 自动从 `~/.openclaw/openclaw.json` 读取（strip BOM） | 跟随 gateway token 轮换，避免 8/5 认证失败 |
| `GATEWAY_URL` | `ws://127.0.0.1:18789` | OpenClaw Gateway WebSocket |
| `SESSION_KEY` | `agent:main:main` | Gateway 会话键 |
| `CHAT_TIMEOUT_MS` | 180000 | 默认聊天超时 |

> C# 侧 `BridgeToken` 只读环境变量 `BRIDGE_TOKEN`，**无内置默认值**（历史内置 Token 已泄漏轮换），缺失时返回空串并告警禁用桥接。

### 2.3 端点契约（代码真相）

| 端点 | 方法 | 鉴权 | 参数 | 响应 | 超时 |
|------|------|------|------|------|------|
| `/health` | GET | 免鉴权（仅本机诊断） | — | `{status: ok/error, connected, error}` | 3s |
| `/search` | GET | ✅ | `?q=` | `{success, query, response, elapsed_ms}` | 180s |
| `/task` | POST | ✅ | `{task, mode?, timeoutMs?, maxSteps?}` | `{success, task_id, status}` | 立即返回 |
| `/task/{id}` | GET | ✅ | — | `{success, task_id, status, result?, error?, fatal?, lastActivityAt?, steps?, pendingApproval?}` | 轮询 |
| `/task/{id}/cancel` | POST | ✅ | — | `{success, task_id, status: cancelled}` | — |
| `/task/{id}/approve` | POST | ✅ | `{decision: allow-once/allow-always/deny}` | `{success, task_id, decision, status}` | — |
| `/compile_latex` | POST | ✅ | `{source?, output_path?, compiler?, title?, pin_to_desktop?, description?}` | `{success, pdf_path?, tex_path?, error?}` | C# 1800s |
| `/generate_office` | POST | ✅ | `{type: ppt/docx/xlsx, description, title?, theme?}` | `{success, path?, title?, folder_path?, error?}` | C# 300s |
| `/extract_pdf` | POST | ✅ | `{path, max_chars?}` | `{success, text?, pages?, chars?, is_scanned?, error?}` | C# 180s |

> `/health` 为本机免鉴权诊断端点；其他端点在路径分发前校验 `x-bridge-token`。Bridge Token 与 Gateway Token 必须分离。
> ⚠️ `steps` 字段：工具调用轨迹数组 `[{tool, summary, ts}]`，桥接层实时事件（`stream: "tool"` phase start/result）按 `toolCallId` 去重收集，上限 `MAX_TASK_STEPS=200`。
> ⚠️ `pendingApproval` 字段：`{kind, id, slug, command, cwd, host, createdAtMs, expiresAtMs}`，`kind` ∈ `exec`（exec.approval.requested 独立事件）/ `plugin`（agent 事件 approval 流）；来自 Gateway `stream: "approval"` 事件（phase requested/resolved）与 `exec.approval.requested` 独立事件；任务完成/取消后自动清空。审批回执未被 Gateway 确认时保持原对象，便于重试。
> ⚠️ 失败统一返回 `{success:false, error:"..."}`；404 兜底文案：`{error: 'Not found. Use /search?q=, /compile_latex, /generate_office, /extract_pdf, /task[...], or /health'}`。

### 2.4 健壮性机制（openclaw_bridge.js）

| 机制 | 说明 |
|------|------|
| **请求锁** `requestChains`（per-session） | run#7 曾因并发请求互相覆盖 waiter 发生响应错位，当时用全局 `requestChain` 串行；2026-08-12 升级为 per-sessionKey 锁 Map：同一 sessionKey 串行、不同 sessionKey 并行（任务用独立 sessionKey `agent:main:task-<id>`，多任务实测并行启动差 88ms）；`sendChatAndWait(query, timeoutMs, onActivity, sessionKey)` 按 sessionKey 取/放锁 |
| **任务心跳** `lastActivityAt` | 任何 chat 中间事件（工具调用/增量输出/进度汇报）都算 agent 活跃；桌宠轮询「有进展就重置，连续无进展才熔断」 |
| **不可重试错误分类** `classifyTaskError` | 连接类/超时类/元数据异常 → `fatal: true`；C# 侧见 `FATAL_PREFIX = "❌ [不可重试]"`，LLM 不再换说法反复重调（烧 token 元凶） |
| **Token 隔离** | Bridge 仅读取 `BRIDGE_TOKEN`；Gateway 仅使用 `GATEWAY_TOKEN` 或配置文件中的 `gateway.auth.token`，两者不互相回退 |
| **请求体/任务限额** | 普通 POST 请求体上限 256 KiB；任务文本上限 60,000 字符；同时运行/排队任务最多 4 个；`maxSteps` 上限 200 |
| **文件边界** | `/extract_pdf` 只接受绝对路径，并拒绝系统目录、重解析点和符号链接路径 |
| **GATEWAY_TOKEN 自动轮换** | 优先 env，否则读 openclaw.json（strip BOM 防 JSON.parse 失败） |
| **BOM 防护** | PowerShell Set-Content 写 BOM → `.replace(/^\uFEFF/, '')`（8/7 复现根因） |
| **任务预算** | `buildTaskPrompt` 步骤预算（maxSteps 默认 20）+ 长任务心跳汇报规则 |
| **CORS 关闭** | 不设 CORS 头——浏览器跨域读不到，Unity 原生客户端不受影响 |
| **生成子进程不阻塞 HTTP** | 办公生成、PDF 提取和 LaTeX 编译使用 `execFile` 的 Promise 版本；超时、错误和临时输入清理在 `finally` 中处理，健康检查与任务轮询不再被同步进程调用卡住。2026-09-06 已做语法与编译验证；受控慢任务下的响应时延仍应在独立桥接进程中测量。 |
| **实时事件订阅** | Gateway WS `evt.event === 'agent'` → 按 `payload.stream` 分支：`"tool"`（phase:start/result, name, toolCallId, args, meta）、`"item"`（phase:start/end/update, itemId, kind, title, toolCallId）、`"approval"`（phase:requested/resolved, approvalId, approvalSlug, command, host, title）；`tool.call` 是轨迹导出事件名，实时不推送 |
| **steps 去重** | `seenToolCalls` Set 按 `toolCallId` 去重——同一工具调用 start+result 只记一条，避免重复步骤 |
| **审批回执** | `POST /task/{id}/approve` 校验 decision ∈ {allow-once, allow-always, deny} 后按 `pendingApproval.kind` 选决议 API：`kind='exec'` → `exec.approval.resolve`（RPC，`chatClient.client.request`），失败回退 plugin 通道；`kind='plugin'` → `resolvePluginApproval`（=`plugin.approval.resolve`），失败回退 exec 通道。任一通道确认成功才清除审批；两个通道均失败返回 HTTP 500 并保留原 `pendingApproval` 供重试。同一审批已有回执在途时返回 HTTP 409，不重复调用 Gateway。Unity 在回执失败时恢复相同审批弹窗，成功后清理本地审批快照。⚠️ 2026-08-12 E2E 实测教训：exec 审批必须走 `exec.approval.resolve`，`plugin.approval.resolve` 不认识 exec 审批 id（报 `unknown or expired approval id`）；触发条件：openclaw.json `tools.exec.mode = "ask"` + security allowlist（**2026-08-12 已配置生效**） |
| **取消任务防崩溃** `cancelTask()` | ⚠️ 2026-08-13 修复：原实现直接 `w.reject(new Error('Task cancelled'))`，若 `sendChatAndWait` 尚未 `await responsePromise`（还停在 `chatClient.client.request` 内），reject 先于 catch 注册 → Node v15+ unhandled rejection 默认崩溃 → PM2 重启 14+ 次（search_web 失败叠加根因）。修复：`setImmediate(() => w.reject(...))` 延迟到当前微任务/宏任务栈跑完后再 reject，确保 catch 已挂上 |
| **断线自动重连** | ⚠️ 2026-08-13 新增：原 `onDisconnected` 只置 `connected=false`，无自动重连（仅靠 PM2 兜底）。修复：`reconnecting` 标志防重连风暴 + 断线后 1s 重连，失败 5s 后再试；waiter reject 同样 `setImmediate` 包装防 unhandled rejection |

> **LaTeX 安全边界（2026-08-25）**：`/compile_latex` 请求体上限 2 MiB；编译器仅允许 `xelatex`/`pdflatex`/`lualatex`；自定义 `output_path` 必须位于配置的数据根目录 `DataPathConfig.DocumentsDir`（默认 `%LOCALAPPDATA%\FuXuan\DesktopPetData\Documents`），阻止模型参数越权写文件；AI 生成源码的外部引用检查不允许通过 `..` 越出编译目录。

### 2.5 C# 侧方法（OpenClawBridge.cs，静态类）

| 方法 | 端点 | 超时 | 返回 |
|------|------|------|------|
| `SearchWebAsync(query, 180)` | `/search` | 180s | 文本结果或 ❌ 消息 |
| `CheckHealthAsync()` | `/health` | 3s | bool |
| `CompileLatexAsync(source, outputPath, compiler, title, pinToDesktop, description)` | `/compile_latex` | 1800s | JSON 文本 |
| `GenerateOfficeAsync(type, description, title, theme)` | `/generate_office` | 300s | 完整 raw JSON |
| `ExtractPdfTextAsync(pdfPath, maxChars=500000)` | `/extract_pdf` | 180s | JSON 文本（含 text/pages/chars；扫描版带 is_scanned:true） |
| `ExecuteTaskAndWaitAsync(task, mode, maxSteps)` | `/task` 提交+轮询 | 心跳熔断 | 任务结果文本；每轮轮询调 `RefreshTaskProgress` 更新进度状态 |
| `RefreshTaskProgress(obj)` | `/task/{id}` 轮询解析 | — | 解析 `steps` JArray → `ActiveStepCount`/`ActiveStepLabel`（`第n步: tool summary`，summary 去换行截 48 字符）；解析 `pendingApproval` → `PendingApproval`（id 变化才刷新） |
| `ApproveTaskAsync(taskId, decision)` | `/task/{id}/approve` | — | 校验 decision ∈ 三值后 POST；设置 `LastApprovalOk`/`LastError` |
| `RequestTaskCancellation()` | 本地任务状态 | — | 非阻塞设置取消请求；`ExecuteTaskAndWaitAsync` 在提交后/每轮轮询前检查，并向桥接端发送取消 |
| `CancelTaskAsync(taskId)` | `/task/{id}/cancel` | 10s | HTTP 成功后仍校验响应 `success`，失败响应写入 `LastError` |
| 任务系列（IsBusy/LastTaskId/LastTaskWasFatal/HasActiveTask/ActiveTaskId/ActiveStepCount/ActiveStepLabel/LastTaskStepCount/PendingApproval/LastApprovalOk） | `/task` | — | 轮询状态 + 实时进度 + 审批回执（后台 Task.Run 线程写，主线程 OnGUI 只读的原子字段） |

`OpenClawBridge` 的公共错误边界由 `GetResponseError()` 和 `ErrorJson()` 统一处理：HTTP 失败优先读取 Node 返回的 `error` 字段；需要返回 JSON 的路径统一使用 Newtonsoft.Json 序列化，避免错误文本中的引号、换行或中文破坏 JSON 契约。该边界覆盖搜索、健康检查、LaTeX、办公、PDF、任务轮询/取消/审批等调用。

所有 C# 桥接请求还经过 `ConfigureRequest()` 设置 `x-bridge-token`、按需设置 JSON `Content-Type`/`Accept` 和端点专属 timeout；端点实现只保留业务 payload 与 timeout 选择，新增调用不得再散落设置鉴权头。

任务取消与终态边界：`DesktopPet.BeginShutdown()` 先调用 `RequestTaskCancellation()`，让 C# 轮询循环在下一次网络操作前主动收敛，再异步调用 `/task/{id}/cancel`；取消端点只有在响应体 `success=true` 时才报告成功。轮询失败若属于 timeout/connection/network 等错误，会设置 `LastTaskWasFatal`，避免上层把不可重试的桥接故障当成普通任务失败反复消耗云端调用。

## 三、开发历史迭代

| 日期 | 变更 |
|------|------|
| run#7 | 修复并发响应错位：请求串行锁 `requestChain`（Gateway 事件无法按 runId 匹配 waiter） |
| 8/5 | GATEWAY_TOKEN 认证失败：改为自动从 openclaw.json 读取（跟随轮换），strip BOM |
| 8/7 | BOM 导致 JSON.parse 失败（PowerShell Set-Content）→ `.replace(/^\uFEFF/, '')` |
| — | 任务不可重试错误分类（fatal）+ C# 侧 FATAL_PREFIX，修复 LLM 反复重调烧 token |
| 2026-08-12 | **Phase A 办公工具链**：新增 `/generate_office` 端点 + `GenerateOfficeAsync` + 三 Python 生成器（ppt/docx/xlsx） |
| 2026-08-12 | **Phase B 任务可视化（OpenClaw 类智能体入口）**：实时事件订阅（tool/item/approval）→ steps 去重收集（seenToolCalls）→ `GET /task/{id}` 返回 `steps`/`pendingApproval` → `POST /task/{id}/approve` 审批回执（decision ∈ allow-once/allow-always/deny）→ C# 侧 `OpenClawBridge` 新增 ActiveStepCount/ActiveStepLabel/ActiveTaskId/PendingApproval/LastApprovalOk 等静态原子属性 + `RefreshTaskProgress`/`ApproveTaskAsync` → 实测 steps=2 干净输出（echo step1/step2） |
| 2026-08-12 | **并行化 + exec 审批打通**：全局 `requestChain` → per-session `requestChains`（同 sessionKey 串行、跨 sessionKey 并行，多任务实测差 88ms；任务独立 sessionKey `agent:main:task-<id>`）→ `pendingApproval` 加 `kind` 标记（exec/plugin）→ 审批决议按 kind 选 API（exec→`exec.approval.resolve` / plugin→`plugin.approval.resolve`）→ 配置 `tools.exec.mode=ask` → E2E 实测：提交 hostname 任务 → pendingApproval(kind=exec) 到达 bridge → approve 回执 success:true → 任务 done 且返回 hostname 输出（此前回执失败 `unknown or expired approval id`，根因：exec 审批误用 plugin.approval.resolve） |
| 2026-08-15 | **PDF 文本提取端点**：新增 `/extract_pdf`（POST，`{path, max_chars?}`）+ `ExtractPdfTextAsync` + Python 脚本 `scripts/knowledge/pdf_extract.py`（双引擎：PyMuPDF 优先——中文内嵌子集字体 CMap 解码最佳；pypdf 兜底）。供「藏书阁」knowledge_index 索引 PDF。实测：控制理论.pdf 159 页 17.2 万字符提取成功，中文完整。扫描版 PDF（无文本层）返回 `is_scanned:true` |
| 2026-08-17 | **修复 `/task` 首次连接无响应**：Gateway 未连接时，旧实现只等待 `connect_()` 的失败回调，连接成功后未继续创建任务或发送 `task_id`，导致 C# 提交请求超时；改为 `await connect_()`，成功后继续入队，失败仍返回 503。 |
| 2026-08-25 | **PDF/本地模型保护**：本地高置信度工具规则前置；文档与 OpenClaw 任务回填用户原始需求；`/compile_latex` 增加请求体、编译器、输出目录和外部引用越界保护。 |
| 2026-08-26 | **C# 桥接错误契约收敛**：统一透传 Node 结构化错误并用 JSON 序列化生成失败响应；新增本地测试覆盖引号、换行、中文和 `is_scanned` 标志，避免错误响应非法化。 |
| 2026-08-27 | **任务取消与错误分类收敛**：退出流程新增非阻塞取消请求；取消接口校验响应 `success`；轮询网络错误正确标记 `LastTaskWasFatal`；新增网络错误分类测试。 |
| 2026-08-27 | **C# 请求入口收敛**：搜索、健康、LaTeX、办公、PDF、任务和审批请求统一经 `ConfigureRequest()` 配置鉴权与请求头；各端点 timeout 数值保持不变，完整构建和隔离冒烟通过。 |

### 2026-08-30 安全加固

- 服务启动先监听 HTTP，再异步连接 Gateway；Gateway 连接慢或失败时 `/health` 仍可返回状态。
- 普通 POST 请求体上限 256 KiB，任务文本上限 60,000 字符，同时运行/排队任务最多 4 个，`maxSteps` 上限 200；请求头/请求体读取也有超时。
- `/extract_pdf` 只接受绝对 `.pdf` 路径，并拒绝系统目录、重解析点和符号链接路径。
- 隔离负向验证：未带 Bridge Token 的 `/search` 返回 401，超大 `/task` 请求返回 413，Gateway 不可用时 `/health` 返回 503。

## 四、编写注意事项

1. **新增端点标准流程**：Python 脚本 → 桥接端点（**curl 验证**）→ OpenClawBridge.cs 方法 → ToolEngine 工具类 → `build.ps1 -Quick` → 测试 → 更新文档 → 提交（development-standards.md 第九章）
2. **新端点三必须**：必须鉴权（x-bridge-token）+ 必须放在 404 兜底**之前** + 必须更新 404 文案（当前 404 文案遗漏 /generate_office）
3. **统一返回契约**：成功 `{success:true, ...}`；失败 `{success:false, error:"..."}`；不要返回裸文本（除 /search 的 response 字段）
4. **PM2 铁律**：进程勿手动 kill/start（EADDRINUSE）；改桥接后 `pm2 restart openclaw-bridge --update-env`
5. **请求体收集**：Node 端必须 `Buffer.concat` 收集 body（`body += chunk` 会按 TCP 块截断中文）
6. **BOM 坑**：PS 5.1 `Out-File -Encoding utf8` 写 BOM → Python 读 JSON 用 `utf-8-sig`；JS 读配置 strip BOM
7. **Token 安全**：Bridge/Gateway 使用独立 Token；Bridge 缺少 `BRIDGE_TOKEN` 时拒绝业务请求；日志/输出禁含 Token，不得添加内置默认 Token
8. **验证命令**：`node --check code/desktop_unity/openclaw_bridge.js`（JS 语法）；`curl http://127.0.0.1:19876/health`（健康检查）
9. **超时选择**：search 180s / compile_latex 1800s（分块生成 10-20 分钟）/ generate_office 300s（AI 组织 + 本地渲染 10-60s）/ extract_pdf 180s（大 PDF 提取可能超 60s）；新端点按实际耗时给足余量
## 2026-08-30 安装包桥接实现状态

- 桥接启动现在允许 OpenClaw 动态导入失败后继续提供 `/health`，返回 `503` 和结构化错误，避免服务静默退出。
- `/health` 为免鉴权诊断端点；其他端点仍必须携带 `x-bridge-token`。
- `OPENCLAW_NODE_MODULES` 支持包根目录和 `node_modules` 父目录；LaTeX 默认输出跟随 `FU_XUAN_DATA/Documents`，不再固定到 D 盘。
- 安装包服务 wrapper 固定使用内置 Node.js 与 OpenClaw 包根目录，不回退到机器 PATH；安装/升级会校验服务启动与健康状态，并拒绝 Bridge/Gateway 令牌复用；C# 首次启动可读取用户级环境变量。
- 本轮验证：`node --check`、full-access `build.ps1 -Quick`、便携目录重打包、隔离端口 `/health` 和 Inno 编译/静默安装卸载均通过。

## Phase 2A 三端权威

- `/v1/world-state` 覆写内存快照，校验 v1 结构和 500 UTF-8 字节上限。快照五秒失效。Unity 仅在本地许可开启后发布，撤回通过 P0 控制清空在途发布和桥接读面。原始图像及本地 OCR 内容保留在采集端。
- `/v1/control` 对抓取、急停、隐私撤回和用户显式交互递增 Epoch。单次提交中撤销旧轮、废弃挂起审批并停止当前任务，Gateway 取消与 Unity 收束各自在已有线路执行。旧 Epoch 的回复和决定不能重新取得控制。
- `/v1/session` 与 `/v1/events` 由 Bridge 保持有界会话和流式视图。唯一有效的 `/v1/runtime` Unity 租约复用现有用户对话执行器。快照、回眸和抓取沿用本地快路径，HTTP 同步由独立协程完成。
- `/v1/memory` 提供长期条目的查看、编辑和删除。带版本的写入由 Bridge 提交。并发时保留服务端更新或删除以及 Unity 新增的不同 ID。配置了桥接的 Unity 在服务暂离期间保留待写改动于运行内存。审批审计记录 ID、Epoch、工具名和决议。
- `node scripts/test/bridge_phase2.cjs` 使用隔离端口和合成输入覆盖认证、超限、撤权、过期、跨端打断、记忆版本和审批状态。

## Phase 2B WebView2

- `frontend/launch_app.ps1` 启动原生 WebView2 宿主，开发机缺少程序时由 Visual Studio MSBuild 构建。宿主只允许加载本机 `/app/`，并为明确列出的业务路由加鉴权头。Bridge 和宿主的本机通信绕开 Windows 系统代理，前端代码只读取业务数据。[WebView2 请求拦截文档](https://learn.microsoft.com/en-us/microsoft-edge/webview2/how-to/webresourcerequested)
- Web 前端从流式会话更新消息，调用同一个停止入口，复用现有 Gateway 任务状态和审批回执，并通过带版本的接口编辑长期记忆。被拒绝的在途任务结束，口型与气泡随跨端打断收束。
- `node scripts/test/bridge_phase2_desktop.cjs <Player.exe> <宿主或Edge.exe> <验收目录> [--edge]` 使用本机隔离账号数据和合成 Gateway 验证对话回包、打断、任务审批和记忆更新。Edge 模式用于核验页面及实际 Windows Player 闭环。原生宿主按下节区分开发目录与独立发布包。

### 2026-12-13 原生三端回归

2026-12-18 存储异常回归。当本地 pet_memory.json 无法解析时，读取和带版本写回均返回 503，保留原文件，不把内容片段发送到客户端。修复文件后可重新读取。请求体本身损坏仍按 400 处理。

2026-12-18 复测。空闲掉线回归在原主线等待超时，复用 24277602 后通过。21:01:32 隔离 Player 与 21:01:31 WebView2 本地宿主在随机端口、合成推理下完成两轮回归。21:03:41 的第二轮还验证了修改后的单条长期记忆在 Bridge 重启后保留且没有重复。未改生产服务。

- Bridge 在空闲 Unity 租约到期时向 SSE 订阅者发布一次离线状态。重新收到心跳后恢复在线。隔离测试 `node scripts/test/bridge_phase2.cjs` 覆盖无活动对话的在线、离线、再上线。
- 在已按项目规范创建的 scratch 任务目录中选择三个尚不存在的子目录。将 `TEMP`、`TMP` 设到该任务目录。以下命令从仓库根运行，`$run` 指向任务目录绝对路径。脚本使用隔离数据、随机端口、合成推理与 Gateway。仅在用户明确允许截图时传入 `--capture-views`。

```powershell
.\frontend\launch_app.ps1 -StageDirectory "$run\native" -StageOnly
$hostExe = "$run\native\FuXuan.WebView.exe"
node scripts/test/bridge_phase2_desktop.cjs Build/DesktopPet.exe $hostExe "$run\probe" --native-probe
node scripts/test/bridge_phase2_desktop.cjs Build/DesktopPet.exe $hostExe "$run\desktop"
```

- 12 月 13 日 03:32:58 实测原生 WebView2 发布包与 Windows `Build/DesktopPet.exe`（文件时间 12 月 7 日 01:45:55，隔离数据）通过对话、打断、审批拒绝、记忆编辑、关窗重开、重启 Bridge、保留草稿且不重发、重新发起对话、空闲 Unity 离线和 Bridge 缺席时原生回退。03:33 单独验证未开调试端口时 SSE 返回 200。测试宿主 SHA256 为 `9987287b3d6466d820c4f0d010aa3b27ae5c4adf3f077cfd3c64a6cc5f0bb71b`。
- 开发目录 `frontend/host/bin/Release` 直接启动仍出现 `0x8000FFFF`，同一二进制在 E 盘隔离发布目录通过。未确定具体权限或路径原因，未切换日用入口。未对在用 PM2 服务、真实模型回复或生产记忆做验收。

## 2026-12-13 后端 P0 审计与隔离验收

### 状态归属及重启行为

| 状态 | 原有路径 | SQLite 试用模式 |
|---|---|---|
| 会话 | `phase2-authority.mjs` 内存数组最多 60 轮，进程退出后丢失 | 显式开启历史后只恢复最近 60 个已完成且从未标敏感的问答。新进程使用新的 instanceId 和控制状态 |
| 任务 | `openclaw_bridge.js` 的 taskStore 负责实时执行 | 开启历史后仅记录编号、时间与状态。历史卡片由 `GET /v1/tasks` 合并，最多展示 20 条。实时 `/task/{id}` 保持当前进程语义 |
| 审批与控制 | 实时审批、租约、ControlEpoch、任务等待者 | 均不复用。原有审批审计仍独立记录，历史卡片不能调用旧审批 |
| 长期记忆 | Unity 启动读取 pet_memory.json，连接模式下 Bridge 负责版本化更改 | `bridge-storage.mjs` 管理单写 SQLite 与兼容 JSON，接口继续使用 SHA-256 revision 和冲突 409 |
| 桌面感知 | 单份内存快照，500 UTF-8 字节上限、5 秒失效 | 不写入 SQLite。热路径继续使用内存 |

### 配置

默认仍为 JSON。试用时只对隔离 Bridge 进程设置以下环境变量，Unity 同时指向同一专属数据根。每个用户和角色组合使用独立目录。

- `FU_XUAN_STORAGE=sqlite`，`FU_XUAN_DATA` 为已存在的绝对目录。SQLite 模式不搜索旧目录。
- `FU_XUAN_PROFILE_ID` 和 `FU_XUAN_CHARACTER_ID` 使用 1～64 位小写英文字母、数字、下划线或连字符。首次打开绑定组合摘要，身份不匹配、旧版配置误入数据库目录、第二个进程争用同库均会拒绝启动。目录是隔离单位，摘要仅防止误配，无法代替系统账号权限或加密。
- `FU_XUAN_HISTORY=1` 单独开启问答和任务状态的持久化。未开启时不载入、也不追加这两类历史，已存历史仍保留。此开关不关闭其他记忆和日志。敏感标识来自运行端，两端未标注的文本没有额外脱敏保证。数据库和 JSON 均为本地明文。

### 可复现验证

在配置了 MANIFEST.json 的 scratch 目录内设置 TEMP、TMP 和独立数据目录。使用随包 Node 运行 `scripts/test/bridge_storage.cjs`（`--test`）、`scripts/test/bridge_phase2.cjs` 与 `scripts/test/bridge_approval_recovery.cjs`。后两项分别在 JSON 与 SQLite 环境下执行。原生三端使用上节的独立发布包命令，追加 `--sqlite`，并给每次运行独立验收目录。

角色切换由 [S6 多角色运行时](character-pack-system6.md) 管理。读取 `/v1/memory` 或 `/v1/runtime/memory` 后，写回需带原响应的角色 ID、角色代次与版本。首次切换后缺少身份字段及过期写回均返回 409。资产目录与持久化数据目录分离。

2026-12-19 00:23:02–00:23:35 第 8B 单集成复验。随包签名 Node 22.22.3 通过语法检查、8 组存储测试及 JSON、SQLite 两种模式的 Phase 2 和审批恢复回归。传入错误 JSON 返回 400，运行时本地记忆文件损坏时读写均返回 503 且原文件不变。启动前破坏 SQLite 元数据会阻止启动，数据库原记录和 JSON 镜像均保留。此次未切换生产存储，未复跑 WebView2。

2026-12-13 本机签名有效的随包 Node 22.22.3（内置 SQLite 3.51.3，node:sqlite 提示实验性）通过 7 组存储测试和两模式通信、审批回归。两套独立数据目录的角色实例并行写入并反序重开后，长期条目和问答各自隔离。系统 Node 24.16.0 也通过 7 组存储测试。原生 WebView2 独立发布包（03:44:34 构建）与 Build/DesktopPet.exe（12 月 7 日 01:45:55）在隔离目录使用合成 Gateway 与推理，SQLite 03:51:09、JSON 03:51:33 分别通过。待审批时强制重启 Bridge，SQLite 模式显示任务结果未知、旧审批消失，恢复已完成对话并可发起新对话。两种模式均保留草稿、不会自动重发。

安装脚本已加入存储模块，已做脚本解析与依赖清单检查。完整安装器、用户真实数据迁移、日用 PM2 服务及生产 Unity 的记忆写回未验收。测试模式下 Unity 不会启动生产 BridgeMemorySync。
