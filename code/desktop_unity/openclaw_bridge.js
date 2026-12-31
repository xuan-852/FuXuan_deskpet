/**
 * OpenClaw Bridge Server
 *
 * Connects to the OpenClaw Gateway via WebSocket and exposes
 * a simple HTTP API for C# Unity to call for web research.
 *
 * Gateway event protocol:
 *   chat.send RPC -> { runId, status: "started" }
 *   Events via onEvent:
 *     chat { sessionKey, deltaText, ... }          - intermediate deltas
 *     chat { sessionKey, stopReason, message, ... } - final response
 *   （订阅 sessions.subscribe 后额外推送）
 *     tool.call { threadId, turnId, toolCallId, name, arguments } - 工具调用进度
 *     exec.approval.requested { id, request, createdAtMs, expiresAtMs } - 敏感命令审批
 */

// ─── OpenClaw 库动态解析（阶段0 移植改造：不再硬编码 D:/openclaw 与构建哈希文件名，换机/升级不再断）───
function resolveOpenClawGatewayEntry() {
    const candidates = [];
    if (process.env.OPENCLAW_NODE_MODULES) {
        candidates.push(process.env.OPENCLAW_NODE_MODULES);
        candidates.push(join(process.env.OPENCLAW_NODE_MODULES, 'openclaw'));
    }
    candidates.push(join(dirname(fileURLToPath(import.meta.url)), 'node_modules', 'openclaw'));
    try {
        const npmRoot = execSync('npm root -g', { encoding: 'utf8', windowsHide: true }).trim();
        if (npmRoot) candidates.push(join(npmRoot, 'openclaw'));
    } catch { /* npm 不可用则跳过全局探测 */ }
    for (const base of candidates) {
        const dist = join(base, 'dist');
        try {
            if (!existsSync(dist)) continue;
            const entry = readdirSync(dist).find(f => /^gateway-chat-.*\.js$/.test(f));
            if (entry) return pathToFileURL(join(dist, entry)).href;
        } catch { /* 目录不可读则尝试下一个候选 */ }
    }
    throw new Error('[Bridge] 无法定位 openclaw dist/gateway-chat-*.js：请设置 OPENCLAW_NODE_MODULES 或全局安装 openclaw（npm i -g openclaw）');
}
import { createServer } from 'node:http';
import { randomUUID, timingSafeEqual } from 'node:crypto';
import { execSync, execFile } from 'node:child_process';
import { writeFileSync, unlinkSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, copyFileSync, readdirSync, lstatSync } from 'node:fs';
import { dirname, basename, extname, join, resolve, relative, isAbsolute } from 'node:path';
import { tmpdir } from 'node:os';
import { pathToFileURL, fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { createAuthority, matchesTaskApproval } from './phase2-authority.mjs';

const execFileAsync = promisify(execFile);

let GatewayChatClient = null;
let openClawResolveError = null;
try {
    ({ GatewayChatClient } = await import(resolveOpenClawGatewayEntry()));
} catch (err) {
    openClawResolveError = err.message;
    console.error(`[Bridge] OpenClaw package initialization failed: ${err.message}`);
}

// ─── Configuration ───────────────────────────────────────────────────────────
const GATEWAY_URL     = process.env.GATEWAY_URL     || 'ws://127.0.0.1:18789';
// 🔒 Gateway Token：优先从环境变量读取；否则自动从 OpenClaw 配置文件读取。
//   两处都拿不到时拒绝连接，绝不回退到 Bridge Token 或内置默认值。
const GATEWAY_TOKEN   = process.env.GATEWAY_TOKEN || (() => {
    const cfgPath = process.env.OPENCLAW_CONFIG
        || join(process.env.USERPROFILE || process.env.HOME || '', '.openclaw', 'openclaw.json');
    try {
        if (existsSync(cfgPath)) {
            // strip UTF-8 BOM（PowerShell Set-Content 会写入 BOM，导致 JSON.parse 失败 → 8/7 复现根因）
            const raw = readFileSync(cfgPath, 'utf-8').replace(/^\uFEFF/, '');
            const cfg = JSON.parse(raw);
            const t = cfg?.gateway?.auth?.token;
            if (t && typeof t === 'string' && t.length >= 16) {
                console.log(`[Bridge] GATEWAY_TOKEN 已从 ${cfgPath} 自动读取（跟随 Gateway 轮换）`);
                return t;
            }
            console.warn(`[Bridge] ⚠️ ${cfgPath} 中未找到有效的 gateway.auth.token`);
        }
    } catch (e) {
        console.warn(`[Bridge] ⚠️ 读取 ${cfgPath} 失败: ${e.message}`);
    }
    console.error('[Bridge] GATEWAY_TOKEN 未配置且无法从配置文件读取，拒绝连接 Gateway。');
    return '';
})();
// 🔒 Bridge HTTP 鉴权 Token：Unity 客户端必须携带 x-bridge-token 头（与 GATEWAY_TOKEN 独立，可单独配置）
const BRIDGE_TOKEN    = process.env.BRIDGE_TOKEN   || '';
const BRIDGE_PORT     = parseInt(process.env.BRIDGE_PORT || '19876', 10);
const SESSION_KEY     = process.env.SESSION_KEY     || 'agent:main:main';
const CHAT_TIMEOUT_MS = parseInt(process.env.CHAT_TIMEOUT_MS || '180000', 10);
const DEFAULT_DATA_ROOT = process.env.FU_XUAN_DATA
    || join(process.env.LOCALAPPDATA || process.env.TEMP || '.', 'FuXuan', 'DesktopPetData');
function resolveAuthorityDataRoot() {
    // Match the Unity DataPathConfig precedence, including installations that
    // still keep user data in the original Windows directories.
    const configured = process.env.FU_XUAN_DATA?.trim().replace(/^"|"$/g, '');
    const previous = process.platform === 'win32' ? ['C:/DesktopPetData', 'D:/DesktopPetData'] : [];
    const existing = [configured, ...previous].find(dir => {
        try { return dir && lstatSync(dir).isDirectory(); }
        catch { return false; }
    });
    return existing || configured || DEFAULT_DATA_ROOT;
}
const bridgeDirectory = dirname(fileURLToPath(import.meta.url));
const frontendDirectory = [resolve(bridgeDirectory, '../../frontend'), resolve(bridgeDirectory, '../frontend')]
    .find(root => existsSync(join(root, 'index.html')));
const LATEX_DOCUMENTS_ROOT = resolve(process.env.LATEX_DOCUMENTS_ROOT || join(DEFAULT_DATA_ROOT, 'Documents'));
const MAX_COMPILE_BODY_BYTES = 2 * 1024 * 1024;
const MAX_REQUEST_BODY_BYTES = 256 * 1024;
const ALLOWED_LATEX_COMPILERS = new Set(['xelatex', 'pdflatex', 'lualatex']);

function sanitizeLogText(value, maxChars = 100) {
    const redacted = String(value ?? '').replace(
        /((?:["']?)(?:token|password|passwd|secret|api[_-]?key|authorization)(?:["']?\s*[:=]\s*))(["'][^"']*["']|[^,;\s}]+)/gi,
        '$1[REDACTED]'
    );
    return redacted.length > maxChars ? `${redacted.slice(0, maxChars)}...` : redacted;
}

// ─── State ───────────────────────────────────────────────────────────────────
let chatClient   = null;
let connected    = false;
let connectError = null;
let reconnecting = false; // ★ 断线自动重连标志（防重连风暴）

// Per-session waiters: Map<sessionKey, { resolve, reject, timeout }>
const waiters = new Map();

// ★ 并行化：per-session 请求链（Map<sessionKey, Promise>）。
//   同一 sessionKey 内串行（Gateway 事件按 sessionKey 匹配 waiter，同会话并发会互相覆盖导致响应错位，
//   如 run#7 模块2 混入元数据、模块6 丢失）；不同 sessionKey 之间完全并行（Gateway 真并行已实测：
//   两个任务 sessionKey 的 lifecycle start 时间戳仅差 88ms）。
//   任务（/task）使用独立 sessionKey `agent:main:task-<id>`，与主会话 /search 互不阻塞。
const requestChains = new Map();

// ─── Gateway Connection ──────────────────────────────────────────────────────
let connecting;
function connect_() {
    if (connected) return Promise.resolve();
    if (!connecting) connecting = openGateway().finally(() => { connecting = null; });
    return connecting;
}

function stopGateway(client) {
    try { Promise.resolve(client?.stop?.()).catch(() => {}); }
    catch { /* The transport may already have closed. */ }
}

async function openGateway() {
    // Bound the whole handshake, including a stuck ready/subscribe call. No
    // task may be enqueued by a late constructor after callers saw a timeout.
    let candidate, timer, rejectHandshake;
    let retired = false;
    const timeout = new Error('Gateway connection timeout');
    const lost = new Promise((_, reject) => {
        rejectHandshake = reject;
        timer = setTimeout(() => reject(timeout), 12_000);
    });
    try {
        if (!GATEWAY_TOKEN) {
            throw new Error('GATEWAY_TOKEN 未配置，已拒绝连接 Gateway');
        }
        if (!GatewayChatClient) {
            throw new Error(`OpenClaw package unavailable: ${openClawResolveError || 'GatewayChatClient export missing'}`);
        }
        const opened = GatewayChatClient.connect({
            url: GATEWAY_URL,
            token: GATEWAY_TOKEN,
        });
        const client = await Promise.race([Promise.resolve(opened).then(value => {
            if (retired) stopGateway(value);
            return value;
        }), lost]);
        candidate = chatClient = client;
        client.onEvent = event => {
            if (client === chatClient) handleGatewayEvent(event);
        };

        client.onDisconnected = (reason) => {
            if (client !== chatClient) return;
            chatClient = null;
            rejectHandshake(new Error('Gateway disconnected during startup'));
            stopGateway(client);
            console.error(`[Bridge] Disconnected: ${reason}`);
            connected = false;
            for (const [, w] of waiters) {
                clearTimeout(w.timeout);
                // ★ 同 cancelTask：延迟 reject，避免 sendChatAndWait 尚未 await 时
                //   触发 unhandled rejection 导致进程崩溃（PM2 重启风暴根因）
                setImmediate(() => w.reject(new Error(`Gateway disconnected: ${reason}`)));
            }
            waiters.clear();
            // ★ 断线自动重连：tick timeout / 网络抖动后无需等 PM2 重启，
            //   1 秒后自动尝试重连（connect_ 幂等，重复调用安全）
            if (!reconnecting) {
                reconnecting = true;
                setTimeout(async () => {
                    try {
                        await connect_();
                        console.log('[Bridge] Auto-reconnected after disconnect');
                    } catch (e) {
                        console.error(`[Bridge] Reconnect attempt failed: ${e.message}，将在 5s 后重试`);
                        setTimeout(() => { reconnecting = false; connect_().catch(() => { /* 交给 PM2 */ }); }, 5000);
                        return;
                    }
                    reconnecting = false;
                }, 1000);
            }
        };

        client.start();
        await Promise.race([client.waitForReady(), lost]);
        if (client !== chatClient) throw new Error('Gateway disconnected during startup');
        // ★ 订阅会话事件：接收 tool.call（工具调用进度）与 exec.approval.requested（敏感命令审批）。
        //   不订阅则 Gateway 不推送这两类事件，任务进度与审批将永远不可见。
        //   失败不致命（降级为仅心跳/无进度），重连时会再次尝试订阅。
        try {
            await Promise.race([client.subscribeSessionEvents(), lost]);
            console.log('[Bridge] Subscribed to session events (tool.call / exec.approval.requested)');
        } catch (subErr) {
            if (client !== chatClient || subErr === timeout) throw subErr;
            console.warn(`[Bridge] subscribeSessionEvents failed: ${subErr.message}`);
        }
        if (client !== chatClient) throw new Error('Gateway disconnected during startup');
        connected = true;
        connectError = null;
        console.log(`[Bridge] Connected to Gateway at ${GATEWAY_URL}`);
    } catch (err) {
        retired = true;
        if (candidate && chatClient === candidate) {
            chatClient = null;
            stopGateway(candidate);
        }
        connected = false;
        connectError = err.message;
        console.error(`[Bridge] Connection failed: ${err.message}`);
        throw err;
    } finally {
        clearTimeout(timer);
    }
}

// ─── Event Handler ───────────────────────────────────────────────────────────
function handleGatewayEvent(evt) {
    if (evt.event === 'chat') {
        const p = evt.payload || {};
        const sk = p.sessionKey;
        if (!sk || !waiters.has(sk)) return;

        const w = waiters.get(sk);

        // ★ 心跳：任何 chat 中间事件（工具调用/增量输出/进度汇报）都算 agent 活跃。
        //   任务侧据此刷新 lastActivityAt → 桌宠心跳轮询「有进展就重置，连续无进展才熔断」。
        if (w.onActivity) w.onActivity(p);

        if (p.stopReason) {
            // Final chat event — message.content has the full reply
            clearTimeout(w.timeout);
            waiters.delete(sk);
            const msg = p.message || {};
            let content = null;
            if (typeof msg === 'string') {
                content = msg;
            } else if (Array.isArray(msg.content)) {
                // ★ Gateway final 事件的 message.content 是数组
                //   [{type:'text', text:'...'}]，需展开为纯文本字符串
                content = msg.content
                    .map(x => typeof x === 'string' ? x : (x.text || x.content || ''))
                    .filter(Boolean).join('\n');
            } else if (msg.content) {
                content = msg.content;
            } else if (Array.isArray(msg.parts) && msg.parts.length > 0) {
                content = msg.parts
                    .map(x => typeof x === 'string' ? x : (x.text || x.content || ''))
                    .filter(Boolean).join('\n');
            } else if (typeof msg.text === 'string') {
                content = msg.text;
            } else if (p.deltaText) {
                content = p.deltaText;
            }
            if (content) {
                w.resolve(content);
            } else {
                // ★ 健壮化：final 事件拿不到正文时不再把元数据 JSON 当内容
                //   （此前兜底 resolve(JSON.stringify(p)) 会把 {runId, stopReason...}
                //    写进 .tex，run#7 模块2 的 140 chars 即由此混入）
                w.reject(new Error('Gateway final event missing message content'));
            }
        }
        return;
    }

    // ★ 实时工具进度与审批：Gateway 实时推送到 agent 事件的 payload.stream 下
    //   （tool.call / exec.approval.requested 是轨迹导出/独立事件，实时并不推送——
    //     实测确认实时事件为 agent.stream=tool|item|approval）
    if (evt.event === 'agent') {
        const p = evt.payload || {};
        const stream = p.stream;
        const d = p.data || {};
        // ★ 并行化：agent 事件带 sessionKey，精确路由到对应任务 entry；
        // Anonymous events may fall back only in a legacy, single-task process.
        const entry = p.sessionKey ? getTaskBySessionKey(p.sessionKey) : getActiveTask();

        if (stream === 'tool' || stream === 'item') {
            // 工具调用进度：tool → {phase:'start'|'result', name, toolCallId, args}
            //             item → {phase:'start'|'end'|'update', kind, name, title, meta, toolCallId}
            // 注意：同一 toolCallId 会同时收到 tool.start 与 item.start，需按 toolCallId 去重
            if (entry && entry.status === 'running' && d.phase === 'start' && (d.name || d.title)) {
                const callId = d.toolCallId || null;
                if (callId && entry.seenToolCalls && entry.seenToolCalls.has(callId)) return; // 去重
                const name = d.name || d.title || 'tool';
                // 摘要优先级：args（tool.start 带）> meta（item 带）> title
                let summary = summarizeArgs(d.args);
                if (!summary && d.meta) summary = String(d.meta).substring(0, 80);
                if (!summary && d.title && d.title !== name) summary = String(d.title).substring(0, 80);
                entry.steps.push({ tool: name, summary, ts: Date.now() });
                if (entry.steps.length > MAX_TASK_STEPS) entry.steps = entry.steps.slice(-MAX_TASK_STEPS);
                if (callId) entry.seenToolCalls.add(callId);
                entry.lastActivityAt = Date.now(); // 心跳：工具调用也算 agent 活跃
            }
            return;
        }

        if (stream === 'approval') {
            // 审批请求：approval → {phase:'requested'|'resolved', approvalId, approvalSlug, command, host, status, title}
            // ★ 这是 agent 事件流里的审批（插件/通用审批）→ 决议走 plugin.approval.resolve
            if (entry && entry.status === 'running' && !entry.pendingApproval && d.phase === 'requested' && d.approvalId) {
                entry.pendingApproval = {
                    kind: 'plugin',
                    id: d.approvalId,
                    slug: d.approvalSlug || null,
                    command: d.command || d.title || '',
                    cwd: null,
                    host: d.host || null,
                    createdAtMs: Date.now(),
                    expiresAtMs: 0,
                };
                entry.lastActivityAt = Date.now();
            }
            return;
        }
        return; // 其余 agent 流（lifecycle/command_output/patch/心跳等）不处理
    }

    // ★ 独立审批事件（exec 审批）：exec-approval 模块直接推送
    //   payload 结构: {id: approvalId, request: {command, commandPreview, host, cwd, sessionKey, ...}}
    //   ★ 决议必须走 exec.approval.resolve（plugin.approval.resolve 不认识 exec 审批 id！
    //     2026-08-12 E2E 实测：resolvePluginApproval 报 'unknown or expired approval id'）
    if (evt.event === 'exec.approval.requested') {
        const p = evt.payload || {};
        const entry = p.request?.sessionKey ? getTaskBySessionKey(p.request.sessionKey) : getActiveTask();
        if (entry && entry.status === 'running' && !entry.pendingApproval) {
            const req = p.request || {};
            const command = req.command
                || (Array.isArray(req.commandArgv) ? req.commandArgv.join(' ') : '')
                || JSON.stringify(req).substring(0, 200);
            entry.pendingApproval = {
                kind: 'exec',
                id: p.id,
                command,
                cwd: req.cwd || null,
                host: req.host || null,
                createdAtMs: p.createdAtMs || Date.now(),
                expiresAtMs: p.expiresAtMs || 0,
            };
            entry.lastActivityAt = Date.now();
        }
        return;
    }
}

// ─── Send Chat and Wait ──────────────────────────────────────────────────────
// ★ 并行化：支持传入 sessionKey。同一 sessionKey 内串行，不同 sessionKey 并行。
//   默认用主会话 SESSION_KEY（/search、/compile_latex、/generate_office 等单次请求）；
//   任务（/task）传入独立 sessionKey `agent:main:task-<id>` 实现多任务并行。
async function sendChatAndWait(query, timeoutMs = CHAT_TIMEOUT_MS, onActivity, sessionKey = SESSION_KEY) {
    if (!chatClient || !connected) {
        throw new Error('Gateway not connected');
    }

    const runId = randomUUID();

    // per-session 串行化：同一 sessionKey 内排队，跨 sessionKey 并行
    const prev = requestChains.get(sessionKey) || Promise.resolve();
    let release;
    requestChains.set(sessionKey, new Promise((r) => { release = r; }));
    await prev.catch(() => { /* 忽略前序请求的失败 */ });

    try {
        const responsePromise = new Promise((resolve, reject) => {
            const timeout = setTimeout(() => {
                waiters.delete(sessionKey);
                reject(new Error('Response timeout'));
            }, timeoutMs);

            waiters.set(sessionKey, { resolve, reject, timeout, onActivity, runId });
        });
        // Cancellation can arrive while the Gateway is still acknowledging chat.send.
        responsePromise.catch(() => {});

        try {
            const sent = chatClient.client.request('chat.send', {
                sessionKey: sessionKey,
                message: query,
                timeoutMs: timeoutMs,
                idempotencyKey: runId,
            });
            await Promise.race([sent, responsePromise]);
            const raw = await responsePromise;
            // ★ 健壮化：先规范化再校验——Gateway 可能返回字符串或
            //   [{type:'text',text:'...'}] 数组（cleanLatexFence 统一转纯文本），
            //   若规范化后仍是元数据 JSON 特征（{runId, stopReason...}）则视为失败
            const content = cleanLatexFence(raw);
            if (/"(runId|stopReason|sessionKey|agentId|state)"\s*:/.test(content)) {
                throw new Error('Response is gateway metadata, not content');
            }
            return content;
        } catch (err) {
            if (waiters.has(sessionKey)) {
                const w = waiters.get(sessionKey);
                clearTimeout(w.timeout);
                waiters.delete(sessionKey);
            }
            throw err;
        }
    } finally {
        release();
    }
}

// ─── 通用任务外包（后台执行，供 /task 端点使用）───────────────────────────
// taskStore: Map<taskId, { id, status, mode, task, result, error, createdAt, steps, pendingApproval }>
// status: queued → running → done | error | cancelled
// Each background task has its own session. The main search session is independent.
const taskStore = new Map();

// ★ 步骤轨迹上限：超出截断最旧步骤，防止高频 tool.call 导致内存膨胀
const MAX_TASK_STEPS = 200;
const MAX_ACTIVE_TASKS = 4;
const MAX_TASK_TEXT_CHARS = 60000;

let projectDelegated = false;
function getActiveTask() {
    // Even after a project is cancelled, delayed events can arrive without an
    // owner. Never attach them to a surviving legacy task by elimination.
    if (projectDelegated) return null;
    const running = [...taskStore.values()].filter(entry => entry.status === 'running');
    return running.length === 1 && !running[0].projectId ? running[0] : null;
}

// ★ 并行化：按 sessionKey 精确路由到对应任务 entry。
//   agent 事件（tool/item/approval 流）实测都带 payload.sessionKey，
//   可直接映射到任务自己的 sessionKey，替代 getActiveTask() 的全局关联。
function getTaskBySessionKey(sk) {
    if (!sk) return null;
    for (const entry of taskStore.values()) {
        if (entry.sessionKey === sk) return entry;
    }
    return null;
}

// ★ 工具参数 → 短摘要（进度显示用，避免长 JSON 刷屏）
function summarizeArgs(args) {
    if (args == null) return '';
    try {
        if (typeof args === 'string') {
            const t = args.trim();
            return t.length > 60 ? t.substring(0, 60) + '…' : t;
        }
        const s = JSON.stringify(args);
        return s.length > 80 ? s.substring(0, 80) + '…' : s;
    } catch { return ''; }
}

// ─── 失败模式识别 ─────────────────────────────────────────────────────────
// 把桥接层自身的错误归类为「不可重试」（网络/连接/超时）或「可重试」。
// C# 侧看到不可重试错误会直接返回 ❌，不再让 LLM 换说法反复重调任务（烧 token 元凶）。
function classifyTaskError(err) {
    const msg = (err && err.message) ? String(err.message) : String(err || '');
    const low = msg.toLowerCase();
    // 连接类 / 超时类 / 元数据异常 → 不可重试（重试只会继续烧 token）
    if (/gateway not connected|connection failed|disconnected|response timeout|timed? ?out|metadata|econnrefused|econnreset|enetunreach|socket hang up/i.test(low)) {
        return { fatal: true, kind: 'network' };
    }
    return { fatal: false, kind: 'other' };
}

function buildTaskPrompt(taskText, mode, maxSteps) {
    const budget = maxSteps > 0 ? maxSteps : 20;
    const budgetRule = `【步骤预算 — 必须遵守】
• 整个任务最多执行 ${budget} 步工具调用，达到预算仍未完成时立即停止，用中文如实汇报已完成的进度和失败原因。
• 若某个工具反复失败（网络连不上、下载失败、超时等），【最多重试 2 次】，之后立即放弃该方案并汇报，绝不可无限重试。
• 网络下载类任务：GitHub 直连可能不稳定，可尝试镜像源；但试 2 个来源仍失败就停止，报告原因。`;
    const heartbeatRule = `【长任务心跳汇报 — 必须遵守】
• 下载大文件/长时间操作（预计超过 2 分钟）时，必须每 60~120 秒向用户汇报一次进度（已下载大小/百分比/当前阶段/剩余估计），直到完成。
• 若某来源连续 2~3 分钟无任何下载字节增长，立即切换来源（镜像等）或放弃并如实汇报，绝不可静默卡住。
• 全程保持定期汇报，让用户知道任务还活着——这是判断任务是否卡死的关键依据。`;
    if (mode === 'browser') {
        return `【桌面助手·浏览器模式】请使用你的浏览器工具（browser）完成以下任务，完成后用中文简洁总结结果：\n\n${budgetRule}\n\n${taskText}`;
    }
    return `【桌面助手·任务模式】请使用你拥有的工具（浏览器/搜索/定时/文件/命令等）完成以下任务。涉及系统命令、文件写操作、浏览器提交等敏感操作前先向用户说明。完成后用中文简洁总结结果：\n\n${budgetRule}\n\n${heartbeatRule}\n\n${taskText}`;
}

function startTask(taskText, mode, timeoutMs, maxSteps, epoch, recordTask, projectId) {
    const id = randomUUID();
    // ★ 并行化：每个任务使用独立 sessionKey（agent:main:task-<id>）。
    //   → 任务与任务、任务与 /search 主会话之间完全并行（Gateway 真并行已实测）；
    //   → agent 事件按 sessionKey 精确路由到本任务 entry（getTaskBySessionKey）；
    //   → 任务上下文与主会话隔离，不会互相污染。
    const sessionKey = `agent:main:task-${id}`;
    const entry = {
        id,
        epoch,
        projectId,
        sessionKey,        // ★ 任务的独立会话 key（事件路由 + 取消中断 + per-session 锁用）
        status: 'queued',
        mode,
        task: taskText,
        maxSteps: maxSteps > 0 ? maxSteps : 20,
        result: null,
        error: null,
        fatal: false,        // ★ 不可重试错误标记（网络/超时/连接类）
        lastActivityAt: 0,   // ★ 心跳：最近一次 agent 活动时间戳（ms），0=尚无活动
        steps: [],           // ★ 步骤轨迹：[{tool, summary, ts}]，来自 agent 事件流
        seenToolCalls: new Set(), // ★ 已记录工具调用去重（tool.start 与 item.start 双推）
        pendingApproval: null, // ★ 挂起的 exec 审批：{id, command, cwd, createdAtMs, expiresAtMs}
        approvalResolutionInFlight: false, // ★ 防止同一审批在 Gateway 回执未完成时重复提交
        createdAt: Date.now(),
    };
    if (projectId) projectDelegated = true;
    taskStore.set(id, entry);
    recordTask(entry);

    // 后台执行（per-session 锁：任务用自己的 sessionKey，与其他任务/主会话并行，
    // 同一任务内自动排队；取消后不再启动）
    (async () => {
        try {
            if (entry.status === 'cancelled') return;
            entry.status = 'running';
            const prompt = buildTaskPrompt(taskText, mode, entry.maxSteps);
            // ★ 心跳：任何中间事件（进度汇报/工具调用）都刷新 lastActivityAt
            const result = await sendChatAndWait(prompt, timeoutMs, () => {
                entry.lastActivityAt = Date.now();
            }, sessionKey);
            if (entry.status === 'cancelled') return; // 取消后丢弃结果
            entry.status = 'done';
            entry.result = result;
        } catch (err) {
            if (entry.status === 'cancelled') return; // 取消引发的中断不算错误
            entry.status = 'error';
            const cls = classifyTaskError(err);
            entry.error = cls.fatal ? `[不可重试:${cls.kind}] ${err.message}` : err.message;
            entry.fatal = cls.fatal;
        } finally {
            // ★ 任务终止（done/error/cancelled）时清理挂起审批，防止悬挂
            entry.pendingApproval = null;
            // A role switch retires old entries before replacing the history writer.
            if (taskStore.get(id) === entry) recordTask(entry);
        }
    })();

    return entry;
}

function cancelTask(taskId) {
    const entry = taskStore.get(taskId);
    if (!entry) return { ok: false, error: `task ${taskId} not found` };
    if (entry.status === 'done' || entry.status === 'error') {
        return { ok: false, error: `task already ${entry.status}` };
    }
    if (entry.status === 'running' && waiters.has(entry.sessionKey)) {
        // 中断在途的 gateway 等待（per-session 锁：只中断本任务自己的 waiter）
        const w = waiters.get(entry.sessionKey);
        clearTimeout(w.timeout);
        waiters.delete(entry.sessionKey);
        w.reject(new Error('Task cancelled'));
        abortGatewayRun(entry.sessionKey, w.runId);
    } else if (entry.status === 'running') {
        abortGatewayRun(entry.sessionKey);
    }
    entry.status = 'cancelled';
    entry.error = 'cancelled by user';
    entry.pendingApproval = null; // ★ 取消时清理挂起审批
    return { ok: true };
}

function abortGatewayRun(sessionKey, runId) {
    if (!chatClient || !connected) return;
    const args = runId ? { sessionKey, runId } : { sessionKey };
    Promise.resolve().then(() => chatClient.client.request('chat.abort', args))
        .catch(() => console.warn('[Bridge] Gateway did not acknowledge task cancellation'));
}

// ─── LaTeX 清理工具 ──────────────────────────────────────────────────────────
// Gateway 可能返回结构化 JSON（text 块数组）或带 ``` 代码块包裹的文本，
// 统一提取为纯 LaTeX 源码字符串。
function cleanLatexFence(text) {
    let raw = (typeof text === 'string') ? text : JSON.stringify(text);
    try {
        const parsed = JSON.parse(raw);
        if (Array.isArray(parsed)) {
            raw = parsed
                .filter(item => item.type === 'text' && item.text)
                .map(item => item.text)
                .join('\n');
        }
    } catch { /* 不是 JSON，直接使用 */ }
    return raw.replace(/^```(?:latex|tex|)\s*/i, '').replace(/\s*```$/i, '').trim();
}

// ─── 办公文档生成（/generate_office 端点用）─────────────────────────────────
// 与 /compile_latex 同架构：AI 生成结构化内容 → 本地 Python 渲染成文件。
// AI 只负责「内容」，渲染交给 python-pptx / python-docx / openpyxl，快且零误差。

// 清理 AI 返回中的 ```json 围栏，取纯 JSON 文本
function cleanJsonFence(text) {
    let raw = cleanLatexFence(text);
    const m = raw.match(/^\s*```(?:json)?\s*([\s\S]*?)\s*```\s*$/i);
    if (m) raw = m[1];
    return raw.trim();
}

// 定位本地 Python 解释器（办公生成器依赖）
function resolvePython() {
    if (process.env.OFFICE_PYTHON) return process.env.OFFICE_PYTHON;
    // PM2 下 LOCALAPPDATA 可能缺失，用 USERPROFILE 兜底
    const home = process.env.LOCALAPPDATA || join(process.env.USERPROFILE || '', 'AppData', 'Local');
    const candidates = [
        join(home, 'Programs', 'Python', 'Python312', 'python.exe'),
        join(home, 'Programs', 'Python', 'Python311', 'python.exe'),
        join(home, 'Programs', 'Python', 'Python310', 'python.exe'),
    ];
    for (const c of candidates) {
        try { if (existsSync(c)) return c; } catch { /* ignore */ }
    }
    // 兜底：PATH 里的 python
    try {
        execSync('where python', { stdio: 'pipe', windowsHide: true, timeout: 5000, encoding: 'utf-8' });
        return 'python';
    } catch {
        return null;
    }
}

// AI 生成结构化内容 JSON（type: ppt | docx | xlsx）
async function generateOfficeContent(type, description, title, theme) {
    const schemas = {
        ppt: `输出一个 JSON 对象（不要 Markdown 代码块包裹），结构如下：
{
  "title": "PPT 标题",
  "subtitle": "副标题（可选）",
  "author": "作者（可选）",
  "theme": "blue|green|purple|dark|orange（可选）",
  "sections": [
    { "title": "章节标题", "bullets": ["要点1", "要点2", "要点3"], "notes": "演讲备注（可选）" }
  ]
}
要求：sections 不少于 3 个章节；每节 bullets 3~5 条；内容贴合需求、专业准确。${theme ? `主题色用 "${theme}"。` : ''}${title ? `标题用 "${title}"。` : ''}`,
        docx: `输出一个 JSON 对象（不要 Markdown 代码块包裹），结构如下：
{
  "title": "文档标题",
  "author": "作者（可选）",
  "intro": "文档简介（可选，显示在标题下方）",
  "blocks": [
    { "type": "h1", "text": "一级标题" },
    { "type": "p", "text": "正文段落" },
    { "type": "h2", "text": "二级标题" },
    { "type": "bullet", "text": "项目符号项" }
  ]
}
可用 block 类型：h1/h2/h3（标题）、p（正文，中文首行缩进）、bullet（项目符号）、number（编号）、quote（引用）。要求：结构完整、内容专业、正文段落有实际内容。${title ? `标题用 "${title}"。` : ''}`,
        xlsx: `输出一个 JSON 对象（不要 Markdown 代码块包裹），结构如下：
{
  "title": "工作簿标题",
  "sheets": [
    {
      "name": "Sheet 名（可选）",
      "headers": ["列1", "列2", "列3"],
      "rows": [["单元格", "单元格", "单元格"]],
      "note": "表底部备注（可选）"
    }
  ]
}
要求：headers 不少于 2 列；rows 不少于 3 行真实数据；数据贴合需求。${title ? `标题用 "${title}"。` : ''}`,
    };
    const schema = schemas[type];
    if (!schema) throw new Error(`不支持的文档类型: ${type}`);

    const prompt = `你是办公文档内容专家。请根据以下需求，生成结构化内容描述。\n\n需求：${description}\n\n${schema}\n\n**只输出 JSON，不要任何解释，不要 Markdown 代码块包裹。**`;
    if (!connected) {
        try { await connect_(); }
        catch (err) { throw new Error(`AI 内容生成连接失败: ${err.message}`); }
    }
    const raw = await sendChatAndWait(prompt, 180000);
    const cleaned = cleanJsonFence(raw);
    let parsed;
    try {
        parsed = JSON.parse(cleaned);
    } catch (e) {
        console.error(`[Bridge] Office AI returned invalid JSON (${cleaned.length} chars): ${cleaned.slice(0, 300)}`);
        throw new Error('AI 未能生成有效的结构化内容，请换一种更明确的描述重试');
    }
    if (!parsed || typeof parsed !== 'object') throw new Error('AI 返回内容格式错误');
    if (type === 'ppt' && (!Array.isArray(parsed.sections) || parsed.sections.length === 0)) throw new Error('AI 未生成 PPT 章节内容');
    if (type === 'docx' && (!Array.isArray(parsed.blocks) || parsed.blocks.length === 0)) throw new Error('AI 未生成文档正文内容');
    if (type === 'xlsx' && (!Array.isArray(parsed.sheets) || parsed.sheets.length === 0)) throw new Error('AI 未生成表格内容');
    return parsed;
}

// 调用本地 Python 生成器渲染文件
async function renderOfficeFile(type, contentJson, outDir) {
    const python = resolvePython();
    if (!python) throw new Error('未找到 Python 解释器，无法生成办公文档。请安装 Python 3.10+ 并加入 PATH');
    const scriptMap = { ppt: 'ppt_gen.py', docx: 'docx_gen.py', xlsx: 'xlsx_gen.py' };
    const script = scriptMap[type];
    if (!script) throw new Error(`不支持的文档类型: ${type}`);

    // ★ 多候选定位 scripts/office 目录（PM2 下 process.argv[1] 是容器脚本，必须兜底）：
    //   1) OFFICE_SCRIPTS_DIR 环境变量（最高优先）
    //   2) 已知项目根 D:\Unity\projects\Desktop_per_pro\scripts\office
    //   3) process.cwd() 向上 5 级
    //   4) process.argv[1] 所在目录向上 5 级
    const scriptCandidates = [];
    if (process.env.OFFICE_SCRIPTS_DIR) scriptCandidates.push(join(process.env.OFFICE_SCRIPTS_DIR, script));
    scriptCandidates.push('D:\\Unity\\projects\\Desktop_per_pro\\scripts\\office\\' + script);
    for (const base of [process.cwd(), dirname(process.argv[1])]) {
        let probe = base;
        for (let depth = 0; depth < 5; depth++) {
            scriptCandidates.push(join(probe, 'scripts', 'office', script));
            const parent = dirname(probe);
            if (parent === probe) break;
            probe = parent;
        }
    }
    let scriptPath = scriptCandidates.find(p => existsSync(p));
    if (!scriptPath) {
        throw new Error(`未找到生成器脚本 ${script}（候选位置均不存在，请设置 OFFICE_SCRIPTS_DIR 环境变量指向 scripts/office 目录）`);
    }

    mkdirSync(outDir, { recursive: true });
    // 内容写到临时 JSON 文件（避免命令行转义问题）
    const tmpJson = join(tmpdir(), `office_${Date.now().toString(36)}_${type}.json`);
    writeFileSync(tmpJson, JSON.stringify(contentJson), 'utf-8');

    console.log(`[Bridge] Office render: ${script}`);
    let stdout;
    try {
        ({ stdout } = await execFileAsync(python, [scriptPath, tmpJson, outDir], {
            windowsHide: true, timeout: 60000, encoding: 'utf-8',
            env: { ...process.env, PYTHONIOENCODING: 'utf-8', PYTHONUTF8: '1' }
        }));
    } finally {
        try { unlinkSync(tmpJson); } catch { /* ignore */ }
    }
    const result = stdout.trim().split('\n').pop(); // 取最后一行 JSON
    try {
        return JSON.parse(result);
    } catch {
        throw new Error(`生成器输出无法解析: ${result}`);
    }
}

// ─── 节内容合法性校验 ──────────────────────────────────────────────────────
// 防止两类坏响应混入 .tex：
//   1) Gateway 元数据 JSON（{runId, stopReason, ...}）——run#7 模块2 曾混入 140 chars
//   2) 响应错位（返回的是其他节的内容）——run#7 模块6 整节丢失
function normalizeTitle(t) {
    return (t || '')
        .replace(/\\_/g, '_')
        .replace(/\\[a-zA-Z]+\b/g, '')
        .replace(/\s+/g, '')
        .toLowerCase();
}

function isValidSectionBody(text, expectedTitle) {
    if (typeof text !== 'string' || !text.trim()) return false;
    // 1) 元数据 JSON 特征
    if (/"(runId|stopReason|sessionKey|agentId|state)"\s*:/.test(text)) return false;
    // 2) 过短（纯 JSON / 空壳占位）
    if (text.trim().length < 30) return false;
    // 3) 必须以 \section{ 开头（允许前导空白）
    if (!/\\section\s*\*?\s*\{/.test(text)) return false;
    // 4) 首个 \section 标题应与期望标题匹配（归一化后）
    const m = text.match(/\\section\s*\*?\s*\{([^}]*)\}/);
    if (!m) return false;
    const bodyTitle = normalizeTitle(m[1]);
    const expTitle = normalizeTitle(expectedTitle);
    if (bodyTitle === expTitle) return true;
    if (expTitle.length >= 4 && bodyTitle.includes(expTitle)) return true;
    if (bodyTitle.length >= 4 && expTitle.includes(bodyTitle)) return true;
    return false;  // 标题不匹配 → 大概率错位响应，拒绝
}

// ─── 检查点编译（增量验证）─────────────────────────────────────────────
// 每生成一节就拼「骨架 + 已完成节 + 新节」编译一次（本地编译免费，不耗 token）。
// 目的：
//   1) 坏节立即暴露——错误精确定位到某一节
//   2) 坏节自动重试/跳过，不拖垮整份文档（此前 \uline 缺宏包、引用不存在文件
//      会让整份文档编译失败）
async function compileCheckpoint(head, sectionBodies, checkpointDir, compiler) {
    const tex = head + '\n\n' + sectionBodies.join('\n\n') + '\n\n\\end{document}\n';
    const tmp = join(checkpointDir, 'checkpoint.tex');
    try {
        writeFileSync(tmp, tex, 'utf-8');
        await execFileAsync(compiler, [
            '-interaction=nonstopmode', '-halt-on-error', `-output-directory=${checkpointDir}`, tmp
        ], {
            cwd: checkpointDir, timeout: 120000, windowsHide: true, encoding: 'utf-8'
        });
        return { ok: true, tail: '' };
    } catch (e) {
        const stderr = (e.stderr || '').trim();
        const lines = stderr ? stderr.split('\n') : (e.stdout || '').split('\n');
        return { ok: false, tail: lines.slice(-15).join('\n') };
    }
}

// 把节内声明的 \usepackage 提升到 preamble（去重），返回 { tex, head }
function liftSectionPackages(sectionTex, head, headPkgs) {
    const pkgs = [...sectionTex.matchAll(/\\usepackage(?:\[[^\]]*\])?\{[^}]+\}/g)].map(m => m[0]);
    const cleaned = sectionTex.replace(/^\s*\\usepackage(?:\[[^\]]*\])?\{[^}]+\}\s*$/gm, '').trim();
    let newHead = head;
    const newOnes = pkgs.filter(p => !headPkgs.has(p));
    if (newOnes.length > 0) {
        newHead = head.replace(/\\begin\{document\}/, newOnes.join('\n') + '\n\n\\begin{document}');
        newOnes.forEach(p => headPkgs.add(p));
        console.log(`[Bridge] Promoted ${newOnes.length} usepackage(s): ${newOnes.join(', ')}`);
    }
    return { tex: cleaned, head: newHead };
}

// ─── 分块生成 LaTeX（AgentWrite 式）──────────────────────────────────────
// 超长文档一次生成容易超时/截断（日志里曾出现 "Error: Agent run ended before
// producing a complete result." 的 58 字符残篇）。改为：
//   1) 第一轮 AI 生成 \documentclass + preamble + 全部 \section 骨架
//   2) 之后每个 \section 单独请求 AI 填充内容（每节 1-2KB，几秒完成）
//   3) 拼接成完整源码再编译
async function generateChunkedLatex(description, compiler = 'xelatex') {
    const outlinePrompt = `你是 LaTeX 专家。请根据以下需求，先输出一份完整的「文档骨架」源码。

需求：${description}

骨架要求（只输出 LaTeX 源码）：
- 以 \\documentclass 开头，中文用 ctexart，英文用 article
- preamble 包含常用宏包：amsmath、amssymb、graphicx、booktabs、array、xcolor、listings、fancyhdr、enumitem、titlesec、parskip、hyperref、ulem、multicol、float、subcaption、longtable、multirow、caption、upquote（按需）
- 列出文档所有章节，每个 \\section{章节标题} 后紧跟一行 % 注释说明该节要写什么内容
- 以 \\begin{document} 开头、\\end{document} 结尾，骨架本身可编译
- **所有内容直接写在同一个文档里，绝对不要用 \\input、\\include、\\lstinputlisting 引用任何外部文件**（章节正文由后续步骤逐节补充，骨架阶段只列 \\section 标题）
- **不要使用 \\titleformat、\\titlespacing 等 titlesec 自定义命令**（默认章节样式即可，这些命令极易写坏导致编译失败）
- **不要使用 ① ② ③ 等圈号字符（会缺字），用「1.」「2.」或「第一」替代**
- **只输出 LaTeX 源码，不要任何解释、不要 Markdown 代码块包裹**`

    // ★ 健壮化：骨架请求也加重试（此前骨架 sendChatAndWait 抛错会直接 500，
    //   15:17 实测骨架偶发返回元数据 JSON 被校验拦截，加 2 次重试避免整次任务失败）
    let outline = null;
    for (let attempt = 1; attempt <= 2 && !outline; attempt++) {
        try {
            outline = cleanLatexFence(await sendChatAndWait(outlinePrompt));
            if (typeof outline !== 'string' || outline.trim().length < 50) {
                console.error(`[Bridge] Outline attempt ${attempt} invalid: ${JSON.stringify(String(outline).slice(0, 80))}`);
                outline = null;
            }
        } catch (e) {
            console.error(`[Bridge] Outline attempt ${attempt} failed: ${e.message}`);
        }
    }
    if (!outline) {
        throw new Error('Outline generation failed after retries');
    }
    let sectionTitles = [...outline.matchAll(/\\section\{([^}]+)\}/g)].map(m => m[1].trim());
    console.log(`[Bridge] Chunked mode: outline has ${sectionTitles.length} sections`);

    if (sectionTitles.length === 0) {
        // 骨架没解析出章节，直接退回使用骨架（保持可编译）
        return outline;
    }

    // 临时检查点目录（编译验证用，结束后删除）
    const ckDir = mkdtempSync(join(tmpdir(), 'latex-ck-'));
    try {
        // ── 骨架处理 ──
        // ★ BUG 修复 1：head 只保留 preamble + \begin{document}（剥离骨架中的 \section 占位，
        //   因为每节正文会自带 \section，骨架里再留一份会导致最终文档章节重复）
        // ★ BUG 修复 2：剥离 titlesec 的 \titleformat/\titlespacing 配置（AI 常写坏或被截断，
        //   导致 "Paragraph ended before \ttl@format@i" 崩溃；titlesec 配置只是美化，去掉不影响内容）
        const extractHead = (src) => {
            const eIdx = src.lastIndexOf('\\end{document}');
            const pre = eIdx >= 0 ? src.slice(0, eIdx) : src;
            const firstSec = pre.indexOf('\\section');
            return firstSec >= 0 ? pre.slice(0, firstSec) : pre;
        };
        const stripTitlesecConfig = (src) => {
            const lines = src.split('\n');
            const out = [];
            let skipping = false;
            let depth = 0;
            for (let i = 0; i < lines.length; i++) {
                const line = lines[i];
                if (skipping) {
                    if (line.includes('\\begin{document}')) {
                        // 坏配置吞到了 \begin{document}，必须保留它并停止跳过
                        skipping = false;
                        out.push(line);
                        continue;
                    }
                    const code = line.replace(/%[^\\]*$/, '');
                    for (const ch of code) {
                        if (ch === '{') depth++;
                        else if (ch === '}') depth--;
                    }
                    if (depth <= 0 && /}/.test(line)) {
                        // 括号闭合，但下一行若以 { 开头（titlesec 多行参数）则继续吞
                        const next = (lines[i + 1] || '').trim();
                        if (!next.startsWith('{')) skipping = false;
                    }
                    continue;
                }
                if (/\\title(format|spacing|line)\b/.test(line)) {
                    skipping = true;
                    depth = 0;
                    const code = line.replace(/%[^\\]*$/, '');
                    for (const ch of code) {
                        if (ch === '{') depth++;
                        else if (ch === '}') depth--;
                    }
                    if (depth <= 0 && /}/.test(line)) {
                        const next = (lines[i + 1] || '').trim();
                        if (!next.startsWith('{')) skipping = false;
                    }
                    continue;
                }
                out.push(line);
            }
            return out.join('\n');
        };

        // 自检一次 head（可编译则 ok）
        const selfCheck = async (h) => compileCheckpoint(h, [], ckDir, compiler);

        let head = stripTitlesecConfig(extractHead(outline));
        let headPkgs = new Set();
        let skeletonCheck = await selfCheck(head);
        let skeletonOk = skeletonCheck.ok;
        if (!skeletonOk) {
            // 失败时把错误尾部反馈给 AI（此前不反馈，AI 只能瞎猜）
            const failTail = (await selfCheck(extractHead(outline))).tail.slice(-300);
            console.error(`[Bridge] Skeleton self-check FAILED, regenerating once\n  └─ tail: ${failTail.split('\n').slice(-6).join('\n')}`);
            try {
                const retryOutline = cleanLatexFence(await sendChatAndWait(
                    outlinePrompt + '\n\n注意：你上次输出的骨架无法编译，错误信息（尾部）：\n' + failTail + '\n请修正后重新输出一份确定可编译的骨架。'
                ));
                const newTitles = [...retryOutline.matchAll(/\\section\{([^}]+)\}/g)].map(m => m[1].trim());
                if (newTitles.length > 0) {
                    outline = retryOutline;
                    sectionTitles = newTitles;
                    console.log(`[Bridge] Skeleton regenerated, now ${sectionTitles.length} sections`);
                }
                // ★ BUG 修复 3：重生成后必须重新提取 head（此前 head 还是旧的坏骨架）并再次自检
                head = stripTitlesecConfig(extractHead(outline));
                skeletonCheck = await selfCheck(head);
                skeletonOk = skeletonCheck.ok;
                if (!skeletonOk) {
                    console.error('[Bridge] Regenerated skeleton STILL fails self-check, continuing with stripped head');
                }
            } catch (e) {
                console.error(`[Bridge] Skeleton retry failed: ${e.message}`);
            }
        }
        if (skeletonOk) console.log('[Bridge] Skeleton self-check OK');

        const bodies = [];
        const dropped = [];
        for (let i = 0; i < sectionTitles.length; i++) {
            const title = sectionTitles[i];
            const sectionPrompt = `你是 LaTeX 专家。你正在分块编写一份长文档，现在写其中一节。

文档整体需求：${description}
文档章节列表：${sectionTitles.map((t, idx) => `${idx + 1}. ${t}`).join('；')}

当前任务：编写第 ${i + 1} 节「${title}」。

要求：
- 只输出这一节的 LaTeX 内容（**必须以 \\section{${title}} 精确开头**，标题不要改写、不要加序号、不要放在注释里），不要 \\documentclass、不要 preamble、不要 \\begin{document}/\\end{document}
- 内容充实具体（约 300-800 字正文），可用 \\subsection、列表、表格、代码环境（listings/verbatim）
- 若有代码示例，直接内嵌在 listings 或 verbatim 环境里；**绝对不要用 \\lstinputlisting、\\input、\\include 引用任何外部文件**
- **只用基础命令**（\\section/\\subsection/\\textbf/\\emph/\\texttt/\\begin{itemize}/\\begin{enumerate}/\\begin{tabular}/\\begin{figure}/\\underline 等）；**不要用需要额外宏包的命令**（如 \\uline 请用 \\underline 代替，\\sout、\\uwave、\\overbrace 等一律不用）
- 如果本节确实需要特殊宏包，在节首单独写一行 \\usepackage{宏包名}（会自动提升到 preamble）
- **不要使用 ① ② ③ 等圈号字符，用「1.」「2.」或「第一」替代**
- **只输出 LaTeX，不要任何解释、不要 Markdown 代码块包裹**`;

            let sectionTex = null;
            for (let attempt = 1; attempt <= 2 && !sectionTex; attempt++) {
                try {
                    sectionTex = cleanLatexFence(await sendChatAndWait(sectionPrompt));
                    if (!isValidSectionBody(sectionTex, title)) {
                        console.error(`[Bridge] Section ${i + 1}「${title}」attempt ${attempt} invalid body: ${JSON.stringify(String(sectionTex).slice(0, 80))}`);
                        sectionTex = null;
                    }
                } catch (e) {
                    console.error(`[Bridge] Section ${i + 1}「${title}」attempt ${attempt} failed: ${e.message}`);
                }
            }
            if (!sectionTex) {
                bodies.push(`% [第 ${i + 1} 节「${title}」生成失败，请手动补充]`);
                dropped.push(title);
                console.error(`[Bridge] Section ${i + 1}「${title}」generation failed after retries`);
                continue;
            }

            // 提升宏包 + 再校验 + 检查点编译（骨架 + 已完成节 + 新节）
            const lifted = liftSectionPackages(sectionTex, head, headPkgs);
            head = lifted.head;
            if (!isValidSectionBody(lifted.tex, title)) {
                console.error(`[Bridge] Section ${i + 1}「${title}」invalid after package lift: ${JSON.stringify(lifted.tex.slice(0, 80))}`);
                bodies.push(`% [第 ${i + 1} 节「${title}」内容校验未通过，已跳过，请手动补充]`);
                dropped.push(title);
                continue;
            }
            const ck = await compileCheckpoint(head, [...bodies, lifted.tex], ckDir, compiler);
            if (ck.ok) {
                bodies.push(lifted.tex);
                console.log(`[Bridge] Section ${i + 1}/${sectionTitles.length}「${title}」${lifted.tex.length} chars, checkpoint OK | head: ${lifted.tex.slice(0, 50).replace(/\n/g, ' ')}`);
                continue;
            }

            // 检查点编译失败 → 把错误反馈给 AI 重试 1 次
            console.error(`[Bridge] Section ${i + 1}「${title}」checkpoint FAILED, retrying with error feedback`);
            console.error(`[Bridge]   └─ compile error tail:\n${ck.tail.split('\n').map(l => '      ' + l).join('\n')}`);
            // 错误特征像「文件找不到」时，额外强调禁止外部文件引用
            const missingFileHint = /not found|cannot find|No file|找不到|No such file/i.test(ck.tail)
                ? '\n注意：如果错误与「找不到文件」有关，说明你引用了外部文件（\\input/\\include/\\lstinputlisting）。请删除所有外部文件引用，内容全部直接写在当前节里。'
                : '';
            let retryTex = null;
            try {
                retryTex = cleanLatexFence(await sendChatAndWait(
                    sectionPrompt + '\n\n你上一版输出编译失败，错误信息：\n' + ck.tail.slice(-20) + '\n请修正后重新输出这一节。' + missingFileHint
                ));
            } catch (e) {
                console.error(`[Bridge] Section ${i + 1}「${title}」retry failed: ${e.message}`);
            }
            if (retryTex) {
                if (!isValidSectionBody(retryTex, title)) {
                    console.error(`[Bridge] Section ${i + 1}「${title}」retry invalid body: ${JSON.stringify(retryTex.slice(0, 80))}`);
                } else {
                    const lifted2 = liftSectionPackages(retryTex, head, headPkgs);
                    head = lifted2.head;
                    if (!isValidSectionBody(lifted2.tex, title)) {
                        console.error(`[Bridge] Section ${i + 1}「${title}」retry invalid after lift: ${JSON.stringify(lifted2.tex.slice(0, 80))}`);
                    } else {
                        const ck2 = await compileCheckpoint(head, [...bodies, lifted2.tex], ckDir, compiler);
                        if (ck2.ok) {
                            bodies.push(lifted2.tex);
                            console.log(`[Bridge] Section ${i + 1}「${title}」retry OK (${lifted2.tex.length} chars)`);
                            continue;
                        }
                        console.error(`[Bridge] Section ${i + 1}「${title}」retry still fails`);
                        console.error(`[Bridge]   └─ retry compile error tail:\n${ck2.tail.split('\n').map(l => '      ' + l).join('\n')}`);
                    }
                }
            }
            bodies.push(`% [第 ${i + 1} 节「${title}」编译未通过，已跳过，请手动补充]`);
            dropped.push(title);
        }

        if (dropped.length > 0) {
            console.warn(`[Bridge] Chunked mode: ${dropped.length} section(s) dropped: ${dropped.join('、')}`);
        }

        // ★ 健壮化：组装前最终防线——过滤任何残留的元数据 JSON 片段
        const finalBodies = bodies.filter(b => !/"(runId|stopReason|sessionKey|agentId|state)"\s*:/.test(b));
        if (finalBodies.length !== bodies.length) {
            console.warn(`[Bridge] Final assembly removed ${bodies.length - finalBodies.length} suspicious fragment(s)`);
        }

        return head + '\n\n' + finalBodies.join('\n\n') + '\n\n\\end{document}\n';
    } finally {
        try { rmSync(ckDir, { recursive: true, force: true }); } catch { /* ignore */ }
    }
}

function isPathInside(rootDir, targetPath) {
    const rel = relative(resolve(rootDir), resolve(targetPath));
    return rel === ''
        || (!isAbsolute(rel) && rel !== '..' && !rel.startsWith('..\\') && !rel.startsWith('../'));
}

function validateLatexOutputPath(outputPath) {
    if (!outputPath || !String(outputPath).trim()) return null;
    const requested = String(outputPath).trim();
    if (!isAbsolute(requested)) return 'output_path 必须是 Documents 目录下的绝对 .tex 路径';
    const target = requested.toLowerCase().endsWith('.tex') ? requested : `${requested}.tex`;
    if (!isPathInside(LATEX_DOCUMENTS_ROOT, target))
        return 'output_path 只能写入 D:\\DesktopPetData\\Documents 目录，已阻止越权写文件';
    return null;
}

function validatePdfInputPath(inputPath) {
    if (!isAbsolute(inputPath)) return 'PDF path must be absolute';
    const target = resolve(inputPath);
    if (extname(target).toLowerCase() !== '.pdf') return 'PDF path must point to a .pdf file';
    const protectedRoots = [
        process.env.WINDIR || 'C:\\Windows',
        process.env.ProgramFiles || 'C:\\Program Files',
        process.env['ProgramFiles(x86)'] || 'C:\\Program Files (x86)',
        process.env.ProgramData || 'C:\\ProgramData',
        process.env.APPDATA,
        process.env.LOCALAPPDATA,
    ].filter(Boolean).map(resolve);
    // The app's own data directory is an intentional import/export area.
    const allowedDataRoot = resolve(DEFAULT_DATA_ROOT);
    for (const root of protectedRoots) {
        if (isPathInside(root, target) && !isPathInside(allowedDataRoot, target))
            return 'PDF path points to a protected system or application-data directory';
    }

    // Reject symlink/junction-like components to prevent path policy bypasses.
    let probe = target;
    while (probe && probe !== dirname(probe)) {
        try {
            if (lstatSync(probe).isSymbolicLink()) return 'PDF path must not contain symbolic-link components';
        } catch { /* missing parent is handled by the caller */ }
        probe = dirname(probe);
    }
    return null;
}

function hasValidBridgeToken(actual) {
    if (!BRIDGE_TOKEN || typeof actual !== 'string') return false;
    const expected = Buffer.from(BRIDGE_TOKEN, 'utf8');
    const supplied = Buffer.from(actual, 'utf8');
    return expected.length === supplied.length && timingSafeEqual(expected, supplied);
}

function readRequestBody(req, maxBytes = MAX_REQUEST_BODY_BYTES) {
    return new Promise((resolveBody, rejectBody) => {
        const chunks = [];
        let size = 0;
        let rejected = false;
        req.on('data', chunk => {
            if (rejected) return;
            size += chunk.length;
            if (size > maxBytes) {
                rejected = true;
                const error = new Error(`请求体超过 ${maxBytes} 字节上限`);
                error.statusCode = 413;
                rejectBody(error);
                req.resume();
                return;
            }
            chunks.push(chunk);
        });
        req.on('end', () => {
            if (!rejected) resolveBody(Buffer.concat(chunks).toString('utf8'));
        });
        req.on('error', rejectBody);
    });
}

const frontendFiles = new Map([
    ['/app/', ['index.html', 'text/html; charset=utf-8']],
    ['/app/app.js', ['app.js', 'text/javascript; charset=utf-8']],
    ['/app/ambient.js', ['ambient.js', 'text/javascript; charset=utf-8']],
    ['/app/styles/themes.css', ['styles/themes.css', 'text/css; charset=utf-8']],
    ['/app/styles/app.css', ['styles/app.css', 'text/css; charset=utf-8']],
    ['/app/assets/fuxuan_avatar.png', ['assets/fuxuan_avatar.png', 'image/png']],
    ['/app/assets/fuxuan_pixel.png', ['assets/fuxuan_pixel.png', 'image/png']],
]);

function serveFrontend(req, res, path) {
    const file = frontendFiles.get(path);
    if (!frontendDirectory || !file || req.method !== 'GET') {
        res.writeHead(404, { 'Content-Type': 'application/json; charset=utf-8' });
        res.end(JSON.stringify({ success: false, error: 'Unknown frontend asset' }));
        return;
    }
    let content;
    try { content = readFileSync(join(frontendDirectory, file[0])); }
    catch {
        res.writeHead(404, { 'Content-Type': 'application/json; charset=utf-8' });
        res.end(JSON.stringify({ success: false, error: 'Frontend asset unavailable' }));
        return;
    }
    res.writeHead(200, {
        'Content-Type': file[1], 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff',
        'Referrer-Policy': 'same-origin',
        'Content-Security-Policy': "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; " +
            "img-src 'self'; connect-src 'self'; form-action 'none'; frame-ancestors 'none'; base-uri 'none'",
    });
    res.end(content);
}

// ─── 编译前检查外部文件引用 ────────────────────────────────────────────────
// AI 生成的文档可能引用不存在的代码/图片文件（如 \lstinputlisting{code/gpio_poll.c}），
// 直接编译必然失败且报错晦涩。这里提前检查并给出明确提示。
function checkMissingExternalRefs(tex, baseDir) {
    const patterns = [
        { cmd: '\\lstinputlisting', re: /\\lstinputlisting(?:\[[^\]]*\])?\{([^}]+)\}/g },
        { cmd: '\\includegraphics', re: /\\includegraphics(?:\[[^\]]*\])?\{([^}]+)\}/g },
        { cmd: '\\input',            re: /\\input\{([^}]+)\}/g },
        { cmd: '\\include',          re: /\\include\{([^}]+)\}/g },
    ];
    const missing = [];
    for (const { cmd, re } of patterns) {
        for (const m of tex.matchAll(re)) {
            const ref = m[1].trim();
            if (!ref || ref.startsWith('http')) continue;
            // \input{foo} 可能是 foo.tex / foo.sty / foo.cls，都试一下
            const candidates = ref.includes('.') ? [ref] : [`${ref}.tex`, `${ref}.sty`, `${ref}.cls`];
            const found = candidates.some(c => {
                try {
                    const candidate = resolve(baseDir, c);
                    return isPathInside(baseDir, candidate) && existsSync(candidate);
                } catch { return false; }
            });
            if (!found) missing.push({ cmd, ref });
        }
    }
    return missing;
}

// ─── HTTP Server ─────────────────────────────────────────────────────────────
function startHttpServer() {
    // Never probe or fall back to a production directory for an explicitly isolated SQLite root.
    const dataRoot = process.env.FU_XUAN_STORAGE === 'sqlite'
        ? (process.env.FU_XUAN_DATA || '') : resolveAuthorityDataRoot();
    const templatesRoot = [
        resolve(bridgeDirectory, '..', '..', 'characters', 'templates'),
        resolve(bridgeDirectory, '..', 'characters', 'templates'),
    ].find(root => existsSync(root)) || null;
    const phase2 = createAuthority({
        dataRoot,
        templatesRoot,
        readBody: readRequestBody,
        taskStore,
        cancelTask,
    });
    const server = createServer(async (req, res) => {
        let u;
        try { u = new URL(req.url, `http://127.0.0.1:${BRIDGE_PORT}`); }
        catch {
            res.writeHead(400, { 'Content-Type': 'application/json' });
            res.end(JSON.stringify({ success: false, error: 'Invalid request URL' }));
            return;
        }
        const path = u.pathname;
        if (path === '/app') {
            res.writeHead(302, { Location: '/app/' });
            res.end();
            return;
        }
        if (path.startsWith('/app/')) {
            serveFrontend(req, res, path);
            return;
        }

        if (path === '/health') {
            const ready = Boolean(GatewayChatClient) && connected;
            res.writeHead(ready ? 200 : 503, { 'Content-Type': 'application/json' });
            res.end(JSON.stringify({
                status: ready ? 'ok' : 'error',
                connected,
                openclaw_ready: Boolean(GatewayChatClient),
                error: connectError || openClawResolveError,
            }));
            return;
        }

        // 🔒 除 /health 外所有请求必须携带 x-bridge-token，防止任意网页/进程滥用。
        // 不设置任何 CORS 头：浏览器跨域页面将无法读取响应。
        const authToken = req.headers['x-bridge-token'];
        if (!hasValidBridgeToken(authToken)) {
            res.writeHead(401, { 'Content-Type': 'application/json' });
            res.end(JSON.stringify({ success: false, error: 'Unauthorized: missing or invalid x-bridge-token header' }));
            return;
        }

        if (req.method === 'OPTIONS') { res.writeHead(405, { 'Content-Type': 'application/json' }); res.end(); return; }
        if (path.startsWith('/v1/')) {
            await phase2.handle(req, res, u);
            return;
        }

        if (path === '/search') {
            const query = u.searchParams.get('q') || u.searchParams.get('query') || '';
            if (!query.trim()) {
                res.writeHead(400, { 'Content-Type': 'application/json' });
                res.end(JSON.stringify({ error: 'Missing ?q=' }));
                return;
            }

            if (!connected) {
                try { await connect_(); }
                catch (err) {
                    res.writeHead(503, { 'Content-Type': 'application/json' });
                    res.end(JSON.stringify({ error: `Connection failed: ${err.message}` }));
                    return;
                }
            }

            try {
                console.log(`[Bridge] Search: "${sanitizeLogText(query)}"`);
                const t0 = Date.now();
                const text = await sendChatAndWait(query);
                const elapsed = Date.now() - t0;
                console.log(`[Bridge] Done (${text.length} chars, ${elapsed >= 1000 ? (elapsed/1000).toFixed(1)+'s' : elapsed+'ms'})`);

                res.writeHead(200, { 'Content-Type': 'application/json' });
                res.end(JSON.stringify({ success: true, query, response: text, elapsed_ms: elapsed }));
            } catch (err) {
                console.error(`[Bridge] Error: ${err.message}`);
                res.writeHead(500, { 'Content-Type': 'application/json' });
                res.end(JSON.stringify({ success: false, error: err.message }));
            }
            return;
        }

        // ─── 通用任务外包（OpenClaw 当"手"）────────────────────────
        // POST /task            {task, mode?, timeoutMs?, delegation?} → 立即返回 task_id（后台执行）
        // GET  /task/{id}       → 轮询 {status, result?, error?}
        // POST /task/{id}/cancel → 取消（排队任务直接跳过；在途任务中断等待）
        if (path === '/task' && req.method === 'POST') {
            const epoch = phase2.taskEpoch(); // Capture before either the body or Gateway can block.
            readRequestBody(req).then(async bodyText => {
                try {
                    const body = JSON.parse(bodyText || '{}');
                    const task = typeof body?.task === 'string' ? body.task.trim() : '';
                    if (!task) {
                        res.writeHead(400, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify({ success: false, error: '缺少 task 字段' }));
                        return;
                    }
                    if (task.length > MAX_TASK_TEXT_CHARS) {
                        res.writeHead(413, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify({ success: false, error: `task 超过 ${MAX_TASK_TEXT_CHARS} 字符上限` }));
                        return;
                    }
                    const requestedTimeout = parseInt(body.timeoutMs || CHAT_TIMEOUT_MS, 10);
                    const requestedSteps = parseInt(body.maxSteps || 0, 10);
                    const timeoutMs = Number.isFinite(requestedTimeout)
                        ? Math.min(Math.max(requestedTimeout, 10000), 600000) : CHAT_TIMEOUT_MS;
                    const maxSteps = Number.isFinite(requestedSteps)
                        ? Math.min(Math.max(requestedSteps, 0), MAX_TASK_STEPS) : 0;
                    const entry = await phase2.submitTask(epoch, body, async () => {
                        if (connected) return;
                        try { await connect_(); }
                        catch { throw Object.assign(new Error('Gateway connection failed'), { status: 503 }); }
                    }, projectId => {
                        // No await between the post-connect checks and task registration.
                        const active = [...taskStore.values()].filter(t => ['queued', 'running'].includes(t.status));
                        if (active.length >= MAX_ACTIVE_TASKS) return null;
                        return startTask(task, body.mode || 'agent', timeoutMs, maxSteps, epoch, phase2.recordTask, projectId);
                    });
                    if (!entry) {
                        res.writeHead(429, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify({ success: false, error: '当前任务队列已满，请等待已有任务完成' }));
                        return;
                    }
                    console.log(`[Bridge] Task ${entry.id} queued (timeout=${entry.timeoutMs}ms, maxSteps=${entry.maxSteps})`);
                    res.writeHead(200, { 'Content-Type': 'application/json' });
                    res.end(JSON.stringify({ success: true, task_id: entry.id, status: entry.status, projectId: entry.projectId }));
                } catch (err) {
                    const status = err instanceof SyntaxError ? 400 : err.status || 500;
                    res.writeHead(status, { 'Content-Type': 'application/json' });
                    res.end(JSON.stringify({ success: false, error: err instanceof SyntaxError ? 'Invalid JSON' : err.message }));
                }
            }).catch(err => {
                res.writeHead(err.statusCode || 400, { 'Content-Type': 'application/json' });
                res.end(JSON.stringify({ success: false, error: err.message }));
            });
            return;
        }

        if (path.startsWith('/task/')) {
            const rest = path.slice('/task/'.length);
            const slashIdx = rest.indexOf('/');
            const taskId = slashIdx >= 0 ? rest.slice(0, slashIdx) : rest;
            const action = slashIdx >= 0 ? rest.slice(slashIdx + 1) : '';
            const entry = phase2.taskFor(taskId, u);
            if (!entry) {
                res.writeHead(404, { 'Content-Type': 'application/json' });
                res.end(JSON.stringify({ success: false, error: 'Task not found' }));
                return;
            }

            if (taskId && action === '' && req.method === 'GET') {
                const resp = { success: true, task_id: taskId, status: entry.status, projectId: entry.projectId };
                if (entry.result != null) resp.result = entry.result;
                if (entry.error) resp.error = entry.error;
                if (entry.fatal) resp.fatal = true;
                if (entry.lastActivityAt > 0) resp.lastActivityAt = entry.lastActivityAt; // 心跳：agent 最后活动时间
                // ★ 新增：步骤轨迹（进度显示）与挂起审批（关键步审批）
                if (Array.isArray(entry.steps) && entry.steps.length > 0) resp.steps = entry.steps;
                if (entry.pendingApproval) resp.pendingApproval = entry.pendingApproval;
                res.writeHead(200, { 'Content-Type': 'application/json' });
                res.end(JSON.stringify(resp));
                return;
            }

            if (taskId && action === 'cancel' && req.method === 'POST') {
                const r = cancelTask(taskId);
                if (!r.ok) {
                    res.writeHead(400, { 'Content-Type': 'application/json' });
                    res.end(JSON.stringify({ success: false, error: r.error }));
                    return;
                }
                res.writeHead(200, { 'Content-Type': 'application/json' });
                res.end(JSON.stringify({ success: true, task_id: taskId, status: 'cancelled' }));
                return;
            }

            // ★ 新增：审批回执 POST /task/{id}/approve {decision: 'allow-once'|'allow-always'|'deny'}
            //   把 Unity 侧的用户决定回执给 Gateway（exec.approval.resolve），命令才继续/中止。
            if (taskId && action === 'approve' && req.method === 'POST') {
                readRequestBody(req).then(async bodyText => {
                    try {
                        const body = JSON.parse(bodyText || '{}');
                        if (phase2.taskFor(taskId, u) !== entry) {
                            res.writeHead(404, { 'Content-Type': 'application/json' });
                            res.end(JSON.stringify({ success: false, error: `task ${taskId} not found` }));
                            return;
                        }
                        if (!entry.pendingApproval || (entry.pendingApproval.expiresAtMs > 0 &&
                            entry.pendingApproval.expiresAtMs <= Date.now())) {
                            res.writeHead(400, { 'Content-Type': 'application/json' });
                            res.end(JSON.stringify({ success: false, error: 'no pending approval for this task' }));
                            return;
                        }
                        const decision = body.decision;
                        if (!['allow-once', 'allow-always', 'deny'].includes(decision)) {
                            res.writeHead(400, { 'Content-Type': 'application/json' });
                            res.end(JSON.stringify({ success: false, error: "decision must be 'allow-once' | 'allow-always' | 'deny'" }));
                            return;
                        }
                        if (!connected) {
                            res.writeHead(503, { 'Content-Type': 'application/json' });
                            res.end(JSON.stringify({ success: false, error: 'Gateway not connected' }));
                            return;
                        }
                        if (entry.approvalResolutionInFlight) {
                            res.writeHead(409, { 'Content-Type': 'application/json' });
                            res.end(JSON.stringify({ success: false, error: 'approval resolution already in flight' }));
                            return;
                        }
                        const pending = entry.pendingApproval;
                        if (!matchesTaskApproval(entry, body)) {
                            res.writeHead(409, { 'Content-Type': 'application/json' });
                            res.end(JSON.stringify({ success: false, error: 'Approval is stale' }));
                            return;
                        }
                        phase2.auditTaskApproval(entry, pending, 'requested-' + decision);
                        entry.approvalResolutionInFlight = true;
                        const approvalId = entry.pendingApproval.id;
                        const kind = entry.pendingApproval.kind || 'plugin';
                        const stillPending = () => taskStore.get(taskId) === entry && entry.pendingApproval === pending &&
                            (!pending.expiresAtMs || pending.expiresAtMs > Date.now());
                        try {
                            // ★ 审批决议通道选择（2026-08-12 E2E 实测修复）：
                            //   - kind='exec'（exec.approval.requested 独立事件）→ exec.approval.resolve
                            //   - kind='plugin'（agent 事件 approval 流）→ plugin.approval.resolve
                            //   此前一律用 resolvePluginApproval（plugin 通道），exec 审批 id 报
                            //   'unknown or expired approval id'，导致审批永远无法通过。
                            let resolvedOk = false;
                            let lastErr = null;
                            if (kind === 'exec') {
                                try {
                                    await chatClient.client.request('exec.approval.resolve', { id: approvalId, decision });
                                    resolvedOk = true;
                                } catch (err) {
                                    if (!stillPending()) throw err;
                                    lastErr = err;
                                    // exec 找不到时回退 plugin 通道（插件审批也可能推成独立事件）
                                    await chatClient.resolvePluginApproval(approvalId, decision);
                                    resolvedOk = true;
                                }
                            } else {
                                try {
                                    await chatClient.resolvePluginApproval(approvalId, decision);
                                    resolvedOk = true;
                                } catch (err) {
                                    if (!stillPending()) throw err;
                                    lastErr = err;
                                    await chatClient.client.request('exec.approval.resolve', { id: approvalId, decision });
                                    resolvedOk = true;
                                }
                            }
                            if (!resolvedOk) throw lastErr || new Error('approval resolve failed');
                            if (entry.pendingApproval === pending) entry.pendingApproval = null;
                            phase2.auditTaskApproval(entry, pending, decision);
                            if (decision === 'deny') cancelTask(taskId);
                            console.log(`[Bridge] Task ${taskId} approval resolved: ${decision} (${kind} id=${approvalId})`);
                            res.writeHead(200, { 'Content-Type': 'application/json' });
                            res.end(JSON.stringify({ success: true, task_id: taskId, decision }));
                        } catch (err) {
                            // HTTP 失败只代表本次回执未确认；保留 pendingApproval 供用户重试。
                            console.error(`[Bridge] Approval resolve failed: ${err.message}`);
                            res.writeHead(500, { 'Content-Type': 'application/json' });
                            res.end(JSON.stringify({ success: false, error: err.message }));
                        } finally {
                            entry.approvalResolutionInFlight = false;
                        }
                    } catch (err) {
                        res.writeHead(500, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify({ success: false, error: err.message }));
                    }
                }).catch(err => {
                    res.writeHead(err.statusCode || 400, { 'Content-Type': 'application/json' });
                    res.end(JSON.stringify({ success: false, error: err.message }));
                });
                return;
            }

            res.writeHead(404, { 'Content-Type': 'application/json' });
            res.end(JSON.stringify({ success: false, error: 'Unknown /task route' }));
            return;
        }

        // ─── POST /compile_latex ─────────────────────────────────────
        if (path === '/compile_latex' && req.method === 'POST') {
            // ★ BUG 修复：必须用 Buffer.concat 收集请求体。
            // 之前用 `body += chunk` 会把每个 TCP 数据块单独转成字符串，
            // 当描述文本较长被拆成多个块时，跨块边界的 UTF-8 中文字符会被截断成乱码
            // （日志里 "???????????,?50?" 就是此问题导致的）。
            const bodyChunks = [];
            let bodyBytes = 0;
            let bodyTooLarge = false;
            req.on('data', chunk => {
                bodyBytes += chunk.length;
                if (bodyBytes <= MAX_COMPILE_BODY_BYTES) bodyChunks.push(chunk);
                else bodyTooLarge = true;
            });
            req.on('end', async () => {
                if (bodyTooLarge) {
                    res.writeHead(413, { 'Content-Type': 'application/json' });
                    res.end(JSON.stringify({
                        success: false,
                        error: `LaTeX 请求体过大（上限 ${MAX_COMPILE_BODY_BYTES} 字节），请拆分文档或减少内嵌源码`
                    }));
                    return;
                }
                const body = Buffer.concat(bodyChunks).toString('utf-8');
                try {
                    const { source, description, output_path, compiler: requestedCompiler, title, pin_to_desktop, mode } = JSON.parse(body);

                    // ── 获取 LaTeX 源码：直接提供或由 AI 生成 ──
                    let latexSource = source && source.trim() ? source : null;
                    let aiGenerated = false;  // 外部文件引用检查只针对 AI 生成的源码
                    if (!latexSource) {
                        if (!description || !description.trim()) {
                            res.writeHead(400, { 'Content-Type': 'application/json' });
                            res.end(JSON.stringify({ success: false, error: '需要提供 source（直接源码）或 description（描述需求由 AI 生成）' }));
                            return;
                        }
                        // 让 Gateway AI 生成 LaTeX 源码
                        if (!connected) {
                            try { await connect_(); }
                            catch (err) {
                                res.writeHead(503, { 'Content-Type': 'application/json' });
                                res.end(JSON.stringify({ success: false, error: `AI 生成连接失败: ${err.message}` }));
                                return;
                            }
                        }
                        aiGenerated = true;
                        // 超长文档自动切分块模式（也可通过 mode: 'chunked' 显式指定）
                        const wantChunked = (mode === 'chunked')
                            || /超长|长文档|分块|分段|长篇幅|多章节|几十页|数十页|100页|50页|50 页/i.test(description);
                        console.log(`[Bridge] Generating LaTeX via AI for: "${sanitizeLogText(description, 80)}"${wantChunked ? ' [chunked]' : ''}`);
                        const t0 = Date.now();
                        let aiResponse, elapsed;
                        if (wantChunked) {
                            aiResponse = await generateChunkedLatex(description, requestedCompiler || 'xelatex');
                            elapsed = Date.now() - t0;
                        } else {
                            const prompt = `你是一个 LaTeX 专家。请根据以下需求生成完整的 LaTeX 文档源码。

需求：${description}

要求：
- 输出纯 LaTeX 源码（以 \\documentclass 开头）
- 中文文档用 ctexart 或 xeCJK，英文用 article
- 包含 \\begin{document} 和 \\end{document}
- 结构完整、排版美观
- 若有代码示例，直接内嵌在 listings/verbatim 环境，**不要引用外部代码文件**（如 \\lstinputlisting）
- **只输出 LaTeX 源码，不要任何解释、不要 Markdown 代码块包裹**`;
                            aiResponse = await sendChatAndWait(prompt);
                            elapsed = Date.now() - t0;
                        }
                        latexSource = cleanLatexFence(aiResponse);
                        console.log(`[Bridge] AI generated ${latexSource.length} chars of LaTeX in ${elapsed >= 1000 ? (elapsed/1000).toFixed(1)+'s' : elapsed+'ms'}${wantChunked ? ' (chunked)' : ''}`);

                        // ★ BUG 修复：校验 AI 生成结果是否为有效 LaTeX 源码。
                        // 此前 Gateway 生成失败时会返回 "⚠️ Agent couldn't generate a response..."，
                        // 该文本被直接写入 .tex 导致编译必然失败且报错不明。
                        if (!/\\documentclass/.test(latexSource)) {
                            const snippet = latexSource.length > 200 ? latexSource.slice(0, 200) + '…' : latexSource;
                            console.error(`[Bridge] AI returned invalid LaTeX (${latexSource.length} chars): ${snippet}`);
                            res.writeHead(502, { 'Content-Type': 'application/json' });
                            res.end(JSON.stringify({
                                success: false,
                                error: 'AI 未能生成有效的 LaTeX 源码（返回内容不以 \\documentclass 开头），可能因文档太长超出生成能力。建议分段生成，或换一种更明确的描述重试。',
                                ai_response_snippet: snippet
                            }));
                            return;
                        }
                    }

                    // ── 选择编译器 ──
                    const compiler = String(requestedCompiler || 'xelatex').trim().toLowerCase();
                    if (!ALLOWED_LATEX_COMPILERS.has(compiler)) {
                        res.writeHead(400, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify({
                            success: false,
                            error: 'PDF 编译器只允许 xelatex、pdflatex 或 lualatex',
                            compiler
                        }));
                        return;
                    }
                    const compilerPath = process.env.LATEX_COMPILER || compiler;
                    try {
                        await execFileAsync('where', [compilerPath], {
                            windowsHide: true, timeout: 5000, encoding: 'utf-8'
                        });
                    } catch {
                        res.writeHead(412, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify({
                            success: false,
                            error: `未找到编译器「${compilerPath}」。请安装 TeX Live (https://tug.org/texlive/) 并确保 ${compilerPath} 在 PATH 中。`,
                            compiler: compilerPath
                        }));
                        return;
                    }

                    const normalizedOutputPath = typeof output_path === 'string' ? output_path.trim() : '';
                    const outputPathError = validateLatexOutputPath(normalizedOutputPath);
                    if (outputPathError) {
                        res.writeHead(403, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify({ success: false, error: outputPathError }));
                        return;
                    }

                    // ── 确定输出路径（按标题建文件夹） ──
                    const docTitle = (typeof title === 'string' ? title : 'document')
                        .replace(/[<>:"\/\\|?*]/g, '_').trim() || 'document';
                    let texPath, outDir;
                    if (normalizedOutputPath) {
                        texPath = resolve(normalizedOutputPath.endsWith('.tex')
                            ? normalizedOutputPath : normalizedOutputPath + '.tex');
                        outDir = dirname(texPath);
                    } else {
                        const folderName = `${docTitle}_${new Date().toISOString().slice(0,10).replace(/-/g,'')}_${Date.now().toString(36)}`;
                        outDir = join(LATEX_DOCUMENTS_ROOT, folderName);
                        texPath = join(outDir, `${docTitle}.tex`);
                    }
                    if (!existsSync(outDir)) mkdirSync(outDir, { recursive: true });

                    // ── 写 .tex 文件 ──
                    writeFileSync(texPath, latexSource, 'utf-8');

                    // ── 编译前检查外部文件引用（仅 AI 生成的源码）──
                    // AI 常引用不存在的代码/图片文件（如 \lstinputlisting{code/gpio_poll.c}），
                    // 直接编译必然失败且报错晦涩，提前检查并给出可操作提示。
                    if (aiGenerated) {
                        const missingRefs = checkMissingExternalRefs(latexSource, outDir);
                        if (missingRefs.length > 0) {
                            const detail = missingRefs.map(r => `${r.cmd}{${r.ref}}`).join('、');
                            console.error(`[Bridge] Missing external refs: ${detail}`);
                            res.writeHead(422, { 'Content-Type': 'application/json' });
                            res.end(JSON.stringify({
                                success: false,
                                error: `AI 生成的文档引用了不存在的文件：${detail}。请重新描述需求，明确要求「代码示例直接内嵌在 listings/verbatim 环境，不要引用外部代码文件」；或自行创建这些文件后重试。`,
                                missing_refs: missingRefs,
                                tex_path: texPath
                            }));
                            return;
                        }
                    }

                    // ── 编译前检查可用内存（Windows）──
                    // ★ BUG 修复：此前内存不足（如仅剩 ~800MB）时 xelatex 启动即崩溃，
                    //   只留下 .tex 没有 .pdf/.log，报错不明。现在低于阈值直接给出明确提示。
                    const MIN_FREE_MEM_GB = parseFloat(process.env.LATEX_MIN_FREE_MEM_GB || '1.5');
                    try {
                        const { stdout: memStdout } = await execFileAsync('powershell', [
                            '-NoProfile', '-Command',
                            '$os=Get-CimInstance Win32_OperatingSystem; [math]::Round($os.FreePhysicalMemory/1MB,1)'
                        ], { windowsHide: true, timeout: 15000, encoding: 'utf-8' });
                        const memOut = memStdout.trim();
                        const freeGB = parseFloat(memOut);
                        if (!isNaN(freeGB) && freeGB < MIN_FREE_MEM_GB) {
                            console.warn(`[Bridge] Low memory ${freeGB}GB < ${MIN_FREE_MEM_GB}GB, aborting compile`);
                            res.writeHead(503, { 'Content-Type': 'application/json' });
                            res.end(JSON.stringify({
                                success: false,
                                error: `系统可用内存不足（仅 ${freeGB.toFixed(1)}GB，低于安全阈值 ${MIN_FREE_MEM_GB}GB），长文档编译可能崩溃。请先关闭部分程序释放内存后重试。`,
                                free_mem_gb: freeGB, min_free_mem_gb: MIN_FREE_MEM_GB
                            }));
                            return;
                        }
                        console.log(`[Bridge] Free memory OK: ${freeGB}GB (min ${MIN_FREE_MEM_GB}GB)`);
                    } catch (memErr) {
                        console.warn(`[Bridge] Memory check skipped: ${memErr.message}`);
                    }

                    // ── 编译 ──
                    // ★ BUG 修复：xelatex 的 putenv 在 Windows 上无法处理含中文/非 ASCII 的输出目录
                    //   （TEXMF_OUTPUT_DIRECTORY=中文路径 → "fatal: putenv(...)"）。
                    //   因此先复制 .tex 到 ASCII 临时目录编译，成功后再把产物拷回中文输出目录。
                    const COMPILE_TIMEOUT_MS = parseInt(process.env.LATEX_TIMEOUT_MS || '300000', 10);
                    const compileDir = mkdtempSync(join(tmpdir(), 'latex-main-'));
                    const compileTex = join(compileDir, 'main.tex');
                    copyFileSync(texPath, compileTex);
                    const baseNoExt = join(outDir, basename(texPath, '.tex'));
                    const logPath = baseNoExt + '.log';
                    const compilePdf = join(compileDir, 'main.pdf');
                    const compileLog = join(compileDir, 'main.log');

                    for (let pass = 1; pass <= 2; pass++) {
                        try {
                            await execFileAsync(compilerPath, [
                                '-interaction=nonstopmode', '-halt-on-error',
                                `-output-directory=${compileDir}`, compileTex
                            ], {
                                cwd: compileDir, timeout: COMPILE_TIMEOUT_MS, windowsHide: true, encoding: 'utf-8'
                            });
                        } catch (e) {
                            // 提取错误信息：优先读 .log 文件尾部（比 stderr 更完整）
                            const stderr = (e.stderr || '').trim();
                            const lines = stderr ? stderr.split('\n') : (e.stdout || '').split('\n');
                            let tail = lines.slice(-10).join('\n').trim();
                            try {
                                if (existsSync(compileLog)) {
                                    const logLines = readFileSync(compileLog, 'utf-8').split('\n');
                                    const logTail = logLines.slice(-40).join('\n').trim();
                                    if (logTail) tail = logTail;
                                }
                            } catch { /* ignore */ }

                            // 智能识别常见失败原因，给出可操作提示
                            let friendly = `编译失败（第 ${pass} 遍）`;
                            if (/capacity exceeded|main memory|Memory capacity/i.test(tail)) {
                                friendly = '文档过长导致 TeX 内存溢出（TeX capacity exceeded）。建议分段生成：例如「先写第 1-4 模块，再写第 5-8 模块」并分别编译。';
                            } else if (/Undefined control sequence|! LaTeX Error/i.test(tail)) {
                                friendly = 'LaTeX 语法或宏包错误（可能是缺失 \\end{document} 或宏包冲突）。可读取 .tex 源码检查修正。';
                            }

                            // 失败时也把 .log 拷回中文目录（便于用户查看），并清理临时目录
                            try {
                                if (existsSync(compileLog)) copyFileSync(compileLog, logPath);
                            } catch { /* ignore */ }
                            try { rmSync(compileDir, { recursive: true, force: true }); } catch { /* ignore */ }

                            res.writeHead(500, { 'Content-Type': 'application/json' });
                            res.end(JSON.stringify({
                                success: false, error: friendly,
                                compiler: compilerPath, log_tail: tail, log_path: logPath
                            }));
                            return;
                        }
                    }

                    // ── 编译成功：把产物从 ASCII 临时目录拷回中文输出目录 ──
                    try {
                        copyFileSync(compilePdf, baseNoExt + '.pdf');
                        copyFileSync(compileLog, logPath);
                        copyFileSync(compileTex, texPath);
                    } catch (copyErr) {
                        console.error(`[Bridge] Copy compile output failed: ${copyErr.message}`);
                    } finally {
                        try { rmSync(compileDir, { recursive: true, force: true }); } catch { /* ignore */ }
                    }

                    // ── 清理中间产物（保留 .log） ──
                    const allExts = ['.aux', '.out', '.toc', '.lof', '.lot', '.idx', '.bbl', '.blg', '.fls', '.synctex.gz'];
                    for (const ext of allExts) {
                        const p = baseNoExt + ext;
                        try { if (existsSync(p)) unlinkSync(p); } catch { /* ignore */ }
                    }

                    const pdfPath = baseNoExt + '.pdf';
                    if (!existsSync(pdfPath)) {
                        res.writeHead(500, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify({ success: false, error: '编译失败，未生成 PDF' }));
                        return;
                    }

                    // ── 创建桌面快捷方式 ──
                    let shortcutPath = null;
                    if (pin_to_desktop === true) {
                        try {
                            const desktopDir = join(process.env.USERPROFILE || 'C:\\Users\\25295', 'Desktop');
                            shortcutPath = join(desktopDir, `${docTitle}.lnk`);
                            const psCmd = `$wshell = New-Object -ComObject WScript.Shell; $lnk = $wshell.CreateShortcut('${shortcutPath.replace(/'/g, "''")}'); $lnk.TargetPath = '${pdfPath.replace(/'/g, "''")}'; $lnk.Save()`;
                            await execFileAsync('powershell', ['-NoProfile', '-Command', psCmd], {
                                windowsHide: true, timeout: 10000
                            });
                            console.log(`[Bridge] Shortcut created: ${shortcutPath}`);
                        } catch (e) {
                            console.error(`[Bridge] Shortcut creation failed: ${e.message}`);
                            shortcutPath = null;
                        }
                    }

                    res.writeHead(200, { 'Content-Type': 'application/json' });
                    res.end(JSON.stringify({
                        success: true, pdf_path: pdfPath, tex_path: texPath,
                        folder_path: outDir, shortcut_path: shortcutPath,
                        title: docTitle, compiler: compilerPath
                    }));
                } catch (err) {
                    console.error(`[Bridge] Compile error: ${err.message}`);
                    res.writeHead(500, { 'Content-Type': 'application/json' });
                    res.end(JSON.stringify({ success: false, error: err.message }));
                }
            });
            return;
        }

        // ─── POST /generate_office ──────────────────────────────────
        // 办公文档生成：AI 组织内容 → 本地 Python 渲染成 .pptx/.docx/.xlsx
        // body: { type: "ppt"|"docx"|"xlsx", description, title?, theme? }
        if (path === '/generate_office' && req.method === 'POST') {
            readRequestBody(req).then(async body => {
                try {
                    const { type, description, title, theme } = JSON.parse(body);
                    if (!type || !['ppt', 'docx', 'xlsx'].includes(type)) {
                        res.writeHead(400, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify({ success: false, error: 'type 必须是 ppt / docx / xlsx 之一' }));
                        return;
                    }
                    if (!description || !description.trim()) {
                        res.writeHead(400, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify({ success: false, error: '需要提供 description（文档需求描述）' }));
                        return;
                    }

                    // 1) AI 生成结构化内容
                    console.log(`[Bridge] Generating office content (${type}): "${sanitizeLogText(description, 80)}"`);
                    const t0 = Date.now();
                    const content = await generateOfficeContent(type, description.trim(), title, theme);
                    console.log(`[Bridge] AI generated office content in ${Date.now() - t0}ms`);

                    // 2) 确定输出目录（Documents 下按标题建文件夹；★数据目录跟随 FU_XUAN_DATA，禁止硬编码 D:\）
                    const docTitle = String(content.title || title || 'document').replace(/[<>:"\/\\|?*]/g, '_');
                    const folderName = `${docTitle}_${new Date().toISOString().slice(0, 10).replace(/-/g, '')}_${Date.now().toString(36)}`;
                    const outRoot = join(DEFAULT_DATA_ROOT, 'Documents');
                    const outDir = join(outRoot, folderName);
                    mkdirSync(outDir, { recursive: true });

                    // 3) 本地 Python 渲染
                    const result = await renderOfficeFile(type, content, outDir);
                    if (!result || result.success !== true) {
                        res.writeHead(500, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify({ success: false, error: result?.error || '文档生成失败', folder_path: outDir }));
                        return;
                    }

                    res.writeHead(200, { 'Content-Type': 'application/json' });
                    res.end(JSON.stringify({
                        success: true,
                        path: result.path,
                        title: docTitle,
                        folder_path: outDir,
                        type: type,
                        detail: result
                    }));
                } catch (err) {
                    console.error(`[Bridge] Office generate error: ${err.message}`);
                    res.writeHead(500, { 'Content-Type': 'application/json' });
                    res.end(JSON.stringify({ success: false, error: err.message }));
                }
            }).catch(err => {
                res.writeHead(err.statusCode || 400, { 'Content-Type': 'application/json' });
                res.end(JSON.stringify({ success: false, error: err.message }));
            });
            return;
        }

        // ─── POST /extract_pdf ─────────────────────────────────────
        // PDF 文本提取：供「藏书阁」knowledge_index 索引 PDF 用。
        // body: { path: "D:\\xxx.pdf", max_chars?: 500000 }
        // 返回: { success, text?, pages?, chars?, is_scanned?, error? }
        if (path === '/extract_pdf' && req.method === 'POST') {
            readRequestBody(req).then(async body => {
                try {
                    const { path: rawPdfPath, max_chars } = JSON.parse(body);
                    if (!rawPdfPath || typeof rawPdfPath !== 'string') {
                        res.writeHead(400, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify({ success: false, error: '需要提供 path（PDF 文件路径）' }));
                        return;
                    }
                    const pdfPath = rawPdfPath.trim();
                    const pdfPathError = validatePdfInputPath(pdfPath);
                    if (pdfPathError) {
                        res.writeHead(403, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify({ success: false, error: pdfPathError }));
                        return;
                    }
                    if (!existsSync(pdfPath)) {
                        res.writeHead(400, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify({ success: false, error: `PDF 文件不存在: ${pdfPath}` }));
                        return;
                    }

                    const python = resolvePython();
                    if (!python) {
                        res.writeHead(500, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify({ success: false, error: '未找到 Python 解释器，无法提取 PDF。请安装 Python 3.10+ 并加入 PATH' }));
                        return;
                    }

                    // 定位 pdf_extract.py（与 office 脚本同策略：环境变量 → 已知路径 → 向上探测）
                    const scriptName = 'pdf_extract.py';
                    const scriptCandidates = [];
                    if (process.env.KNOWLEDGE_SCRIPTS_DIR) scriptCandidates.push(join(process.env.KNOWLEDGE_SCRIPTS_DIR, scriptName));
                    scriptCandidates.push('D:\\Unity\\projects\\Desktop_per_pro\\scripts\\knowledge\\' + scriptName);
                    for (const base of [process.cwd(), dirname(process.argv[1])]) {
                        let probe = base;
                        for (let depth = 0; depth < 5; depth++) {
                            scriptCandidates.push(join(probe, 'scripts', 'knowledge', scriptName));
                            const parent = dirname(probe);
                            if (parent === probe) break;
                            probe = parent;
                        }
                    }
                    const scriptPath = scriptCandidates.find(p => existsSync(p));
                    if (!scriptPath) {
                        res.writeHead(500, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify({ success: false, error: `未找到 PDF 提取脚本 ${scriptName}（请设置 KNOWLEDGE_SCRIPTS_DIR 环境变量）` }));
                        return;
                    }

                    const maxChars = Number.isInteger(max_chars) && max_chars > 0
                        ? Math.min(max_chars, 500000) : 500000;
                    // 文件路径经 JSON 序列化传给 Python，避免命令行转义问题
                    const tmpJson = join(tmpdir(), `pdf_${Date.now().toString(36)}.json`);
                    writeFileSync(tmpJson, JSON.stringify({ path: pdfPath, max_chars: maxChars }), 'utf-8');

                    console.log(`[Bridge] Extract PDF: ${pdfPath}`);
                    let stdout;
                    try {
                        ({ stdout } = await execFileAsync(python, [scriptPath, tmpJson], {
                            windowsHide: true, timeout: 120000, encoding: 'utf-8',
                            env: { ...process.env, PYTHONIOENCODING: 'utf-8', PYTHONUTF8: '1' }
                        }));
                    } finally {
                        try { unlinkSync(tmpJson); } catch { /* ignore */ }
                    }

                    const resultLine = stdout.trim().split('\n').pop(); // 取最后一行 JSON
                    let parsed;
                    try {
                        parsed = JSON.parse(resultLine);
                    } catch {
                        throw new Error(`提取脚本输出无法解析: ${resultLine.slice(0, 200)}`);
                    }
                    if (!parsed || parsed.success !== true) {
                        res.writeHead(200, { 'Content-Type': 'application/json' });
                        res.end(JSON.stringify(parsed || { success: false, error: 'PDF 提取失败' }));
                        return;
                    }

                    res.writeHead(200, { 'Content-Type': 'application/json' });
                    res.end(JSON.stringify({
                        success: true,
                        text: parsed.text,
                        pages: parsed.pages || 0,
                        chars: parsed.chars || 0
                    }));
                } catch (err) {
                    console.error(`[Bridge] Extract PDF error: ${err.message}`);
                    res.writeHead(500, { 'Content-Type': 'application/json' });
                    res.end(JSON.stringify({ success: false, error: err.message }));
                }
            }).catch(err => {
                res.writeHead(err.statusCode || 400, { 'Content-Type': 'application/json' });
                res.end(JSON.stringify({ success: false, error: err.message }));
            });
            return;
        }

        res.writeHead(404, { 'Content-Type': 'application/json' });
        res.end(JSON.stringify({ success: false, error: 'Not found. Use /v1/, /search?q=, /compile_latex, /generate_office, /extract_pdf, /task[/{id}[/cancel|/approve]], or /health' }));
    });

    // Bound the HTTP parser independently from the long-running Gateway/Python work.
    // This limits slow-header/body connections without cutting off an accepted task.
    server.requestTimeout = 30_000;
    server.headersTimeout = 10_000;
    server.keepAliveTimeout = 5_000;
    server.once('close', phase2.close);
    server.listen(BRIDGE_PORT, '127.0.0.1', () => {
        console.log(`[Bridge] HTTP server on http://127.0.0.1:${BRIDGE_PORT}`);
    });
}

async function main() {
    console.log(`[Bridge] Starting...`);
    // Start the local diagnostic surface first. Gateway/OpenClaw may take a while
    // to resolve or connect; /health must remain available during that period.
    startHttpServer();
    try { await connect_(); } catch (e) { console.error(`[Bridge] Initial connect failed: ${e.message}`); }
    process.on('SIGINT', () => { console.log('\n[Bridge] Shutdown'); chatClient?.stop(); process.exit(0); });
    process.on('SIGTERM', () => { console.log('\n[Bridge] Shutdown'); chatClient?.stop(); process.exit(0); });
    process.on('uncaughtException', (e) => { console.error(`[Bridge] Uncaught: ${e.message}`); });
    process.on('unhandledRejection', (e) => { console.error(`[Bridge] Unhandled rejection: ${e?.message || e}`); });
}

main().catch(e => { console.error(`[Bridge] Fatal: ${e.message}`); process.exit(1); });
