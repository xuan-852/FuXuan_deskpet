# 桌面共读 · 第一轮任务与验收

本轮选择在隔离阅读区中共读本地可选文字 PDF，验证「看到她在帮我理解哪一句，随时可以打断她」。这是可调整的工程切片，尚未进入日用版。适用的工程起点为 R38 研究分支上记录的 Git 基线。R38 的洞天实机、控制链路和旧测试只供对照。

## 角色与验收

- 项目负责人定方向、预算并做体验评审。经授权，Codex 通过本机 Agent Mail 定向分工、核对回执、复测并回填记录。每个 RD 包都有独立编号、允许改动的目录、前置条件、接口、交付物和判据。
- 执行者只交分配到的包。若共用工作目录则串行修改。给多个模型并行派发时使用隔离环境或只收补丁，避免并发切换同一仓库。统一遵守 AGENTS.md 和项目硬约束。
- Codex 负责统一接口、验证交付、在隔离分支接线、复现失败、退回与回归。IN01、IN02、IN03 由 Codex 执行，分别验证指对、讲清与停住、真实身体表达和可试用性。关闭文案后，用户应仍能看出她指向哪里。浏览器结果无法证明原生宿主效果，模拟操作不得混入原生键鼠样本。
- 先派 RD01 至 RD04。后续只在前置项正式通过时开放。联调时固定共同基线和已验收版本。若身体表现不成立，如实退回。桌宠的注意力、环境与个人日常保留独立来源，助手任务结束后应能让回控制权。
- 首轮范围外的想法包括图表推演、反向提问、跨应用协作和跨日跟进。它们与洞天中的季节、昼夜和生活实验分开排期，不占本轮进度。

## 如何操作

1. 用研发版 `fx journal` 的「项目验收」或本机新版项目站的「验收」进入同一页。可按任务号、执行者或邮件号查找。页面只展示已登记的状态，不自动发信、唤醒模型或轮询。手动派发前先确认该项尚未发信。
2. 在本机登记执行者，拿到结果后补填提交号或补丁位置、复现与证据。带星号的派发或交付只在本浏览器内有效。通过「复制交接记录」交给 Codex 核对，不要把正式记录只留在浏览器中。
3. Codex 核对版本、允许目录、依赖与可复现证据后，按本地时间在下方 `events` 末尾追加记录并更新 `updated`。交付与复核是两件事。检查失败时写明精确的现象和复现路径，保留历次记录。正式事件改变后，该任务之前的本机草稿自动让位。
4. 运行 `python -B scripts/docs/test_reading_board.py` 和 `python -B scripts/docs/reading_board.py`。通过后运行 `python -B scripts/docs/reading_board.py --install` 刷新本地正式快照和两个现有研发入口。生成器只在研发版加入入口。Git 中的任务数据、生成逻辑和模板可用于恢复快照，本机网站宿主仍单独维护。不可将含本机路径的研发页作为分发手册。
5. 网站显示任务和联调各自的已验收数量。首轮最终通过需 IN03 留存实机、可回退试用包及未解决问题。若后续发现回归，单开关联返修项并重新验收受影响范围，保留原版验收事实。

## 2026-12-23 SC02 从掌心到眼前

- 先通过项目验收页登记[设计与验收目标](2026-12-23-lightcraft.html)，再发 Mail #1016。GreenCastle #1017 回执，#1018 交付通用曲面和光尘渲染（eee3a386）。BlueLake 在 50fb0c03 接入本机模型、动作约束、指尖接触与展示，调整色调、轮缘、聚合与支点。未切换默认安装、自启或 F2，未改变 IN03 结论。
- 本机 [三组同屏实机](file:///E:/FuXuanLab/scratch/20261220-journal/reading-07-review.html) 分别比较同首问、撤手与正常拨动、无轮廓提示的原理题与花瓶。三个 20 秒视频从各自首帧对齐，背景来自固定深色底，去掉空白边缘。模型等待和动作均保留。第一段左侧只用旧接口处理首问，新版右侧接收后续请求。录像页和素材另存为 [本机备份](file:///E:/_FuXuan_Archive/20261223-FX-SC02-Review.zip)，可解压到一处打开 reading-07-review.html。验收导航依赖本机 Journal。
- 复现使用 FX_DAILY 独立构建与该版本匹配的 Motion 目录。核对 worker/m18_motion_body.py 与仓库 scripts/motion/m18_motion_body.py 一致（SHA256 前缀 2381E234B19E）。R30 的同名文件不同，早期测试触发 M4 回退，不能将其当作本轮运动证据。最终 P4 的 Assembly-CSharp.dll 修改时间为 03:11:18，SHA256 前缀 2F471486D0DD84FF。运行 `node scripts/test/reading/star-view.cjs <scratch 下独立构建绝对目录> --lightcraft`。先输入物件描述，再用自然语言要求拨动、展示或收回。用 `/hold` 撤回未完成的拨动，`/clear` 清空后再换物件，`/exit` 退出。
- 模型只交付形状、颜色和尺寸等参数。几何编译忽略物件名与部件名。动作端结合 MotionBricks、姿态提交前的手部空间约束和上一帧的骨骼观测。记录取自隔离 Player，脚本逐次传入中文，不是日用原生输入测试。同参数两轮中正常接触测得指尖距参考轮缘约 3.5 mm，撤回组未触发拨动。近似轮缘接触、阻尼和轴摆只用于演示，不能证明真实物理或观众理解。
- 快速编译、独立构建通过，Node 定向 11 项、验收页测试 9 项通过。逐帧检查五段原始样本的外缘与完整性，复查关键帧；本机 Edge 在 1366 和 390 宽度通过三个视频的元数据、跳转和播放检查。未验 Unity EditMode 全套、自然自发推演或独立分发。短问可能只生成圆筒，造型和语义未通过泛化验收。

## 2026-12-23 SC01 星图讲解实机

- 用户看完上一轮后，认为逐行指向动作生硬，讲解时更需要把关系演给人看。仅在用户明确询问出处时考虑原文标线，本轮未实现标线。保留 IN03 对照和原验收状态，SC01 单独评审。
- BlueLake 通过 #1009 派给本机 Antigravity，GreenCastle 在 #1013 回交。核心构造与渲染见 2c80b934，联调见 a0185fd8。模型输出只允许声明式参数。首轮按问题构图，追问仅发增删改，由本机合并到已确认的上一幅图。模型不能运行脚本。手势和视线消费图中的焦点，未按题目编排动作。
- 本机 Journal 的 [星图实机](file:///E:/FuXuanLab/scratch/20261220-journal/reading-06-review.html) 收录两段 736 × 460 连续录像。脚本逐次发问，使用本机 Ollama qwen3:8b 和独立 Windows Player。按原时间把透明层合到固定深底，不含私有桌面。24 秒分流段第 8.2 / 13.9 / 19.1 秒起图、撤支路、改起点，保留节点坐标不变。20 秒传灯段第 5.2 / 11.4 秒构图、改光源色。后者能看出发散，难看出光源亮度不减。重复抬手仍明显。
- 复现需用本项目的 FX_DAILY 隔离构建，在受管 scratch 下提供匹配的 Motion 目录和本地模型，执行 `node scripts/test/reading/star-view.cjs <独立构建目录>`，按评审页原话逐次提问，`/clear` 撤收，`/exit` 退出。录制时 Assembly-CSharp.dll 的 SHA256 前缀为 6FF13EAFB4DDF546，Motion/sample/stance.json 为 6CFF6D0128028F61。临时 Player 不作为分发包。未切换日用 F2、自启或安装包。
- 本轮快速编译和独立完整构建通过。Node 连接与快照测试 7 项、生成器自测 3 组通过，含本机模型新题和追问。另验本地预览页加载、清空及无会话请求拒绝。未跑独立 Unity EditMode 全套，未用原生键鼠完成上述两轮问答，未验证任意题目或陌生观众理解度。

## 2026-12-23 IN03 指向盲评与本地试用

- GreenCastle 的 #1007（87470c88）交回 RD11。联调分支以 61d4dabb 修正过期控制权、错误空间版本和清空后的撤权。离线 C# 独立复核原 5 项及新增 3 项，Node 定向 55 项。未跑 Unity EditMode。
- d8f802a1 接通隔离阅读器和真实 Player。01:51:29 的 P3 以 920 × 718 窗口、约 294 像素角色、两份四行 PDF 做两组同屏。原生 WebView2 内脚本划句与提问，真实 Qwen3 8B 回答，每次答完注入 Esc。每栏独立连续 16 秒，窗口与透明角色按原坐标和时钟合成。左栏仅视线与转向，右栏加手势，无讲解、选区、高亮、指示点或光标提示。源画面只取应用。
- 本机验收台「指向盲评」为 reading-05-review.html。首看 AI 抽帧记录按 2、6、10、13 秒依次为 4/3/3/2 与 1/2/4/3，均与目标一致。两次最低行信心较低。两组同屏 reading-05-pair.mp4、reading-05-reverse.mp4 生成于 01:54:48、01:55:47。真人首看尚待评审，密排多行及原生键鼠滚动、追问、生成中打断未验。IN03 仍在进行。
- 启动复测发现 P3 仍发起旧天气查询，且静默启动器提前退出后窗口生命周期可能脱节。12411a3f 隔离天气并绑定阅读宿主。P4 Player 和程序集 02:02:27，关闭试用阅读窗后退出，日用 R30 未动。reading-05-verify.mp4 于 02:03:46 另验同一 P4 的左侧四次提问。
- 本机私用 reading-05-trial.zip，SHA-256 为 `dff67b389b85c25fe782e28aa8f30f933eaf798fd776bd2c6e6eb4e99bcf7804`。解压到本机短路径，需 Node 22+、WebView2、Ollama qwen3:8b、现有 scratch。用 `node scripts/test/reading/paired.cjs` 启动，加 `--blind`、`--right`、`--gaze` 复验。关闭阅读窗退出，未安装、未更改自启、未做分发授权或干净机验收。

## 2026-12-23 共读隔离联调复核

- 从当前联调分支根目录运行 `node scripts/test/reading/preview.cjs`。本机 Windows 需有 Node 22+、已构建的 WebView2 宿主和 Ollama qwen3:8b。用「打开 PDF」选有文字层的文档，划句并点「讲这段」，Esc 停讲。命令行实际启动并退出成功，临时配置清理完成。无需改自启、F2 或生产服务。
- IN02 在独立窗口接入 RD09 的本机传输。0eb16f6a 的结论可能落到滚动区下面。6a39e5c1 改成先回答再显示引文，保留同一回答滚动位置。早先的冷热测速保留原提示条件。新提示在两份自写 PDF 上分别用时 1.406 秒、0.536 秒，不能据此推算冷启动提速。
- 2026-12-23 01:22:22 的 reading-04-direct.mp4 使用真实模型。只选“每次可以借阅两本书”就不能推算出借期。01:22:46 的 reading-04-lost.mp4 在模型请求处模拟失联。01:22:56 的 reading-04-resume.mp4 使用真实模型重问。新请求返回，旧请求已被取消。程序触发 WebView2 输入，未接生产 Bridge，不代表 Unity 或原生键鼠体验。宽泛提问可能仍只复述选段。
- RD10 触及角色空间目标，按项目要求额外查阅两份具身决策。仅在隔离目录用简化向量类型和独立 C# 编译器复测，不计为引擎验证。RD12 只运行独立判定，未启动会无条件清理旧目录的脚本。两项缺陷和返工信件均记录在下方事件中。

## 2026-12-23 第四轮原生定位和模型复核

- 在隔离联调分支接入通过复核的 RD01 至 RD08。宿主 0faa818b，WebView2 程序时间 2026-12-21 18:41:20。开发目录启动失败，按项目四文件布局临时部署后成功。未调整系统权限或日用入口。为排查启动问题，除共读任务书外还核对了聊天调用、宿主部署和三端回归说明。
- IN01 用 RD01 自制样书和新的《春日借阅指南》连续运行。程序驱动文档选择和操作，Win32 记录本程序窗口。客户区 920×718，原点 (820,405)，系统 150%，文档渲染比例 0.978 / 0.800。在提问、缩放、滚动和回页时抽样对照可见原文行框中心，抽取的落点最大偏差 0.51 物理像素。滚出、换页、换书均无旧目标，各书只提问一次。未核验多屏、原生键鼠、正式 Bridge 或 Unity。证据为本机验收台「原生复验」与 reading-04-in01.mp4（01:06:43）。
- 保留 Qwen3 8B Q4_K_M。打开 PDF 后异步空请求预热，用户主动提问才发送选段和问题，按需驻留 120 秒。单题无驻留对照，冷问 3.851 秒，预热 2.626 秒后首问 1.393 秒；选段太快仍可能遇到加载，录像中首问实测 2.276 秒。每次对完整结果核对引用。日用 F2 已有角色卡、记忆检索和轻重模型分工，本轮未改变它们，也未采集用户相处语料训练。
- 下一批分给 OpenCode 的 RD09 和 Antigravity 的 RD10、RD12。先单独交回 RD10 才进入 RD12。所有进度以事件登记为准，仍需 IN02、IN03 分别验证传输与角色体验。

## 2026-12-23 第三轮分工与本机复验

- OpenCode / RedHarbor 先修 RD06，再做 RD05。Antigravity / GreenCastle 先修 RD07，再做 RD08。#967、#968 均已确认，返工分别由 #971、#972 独立交回。只派这两项续单。
- 从 Git 分别抽取 076a3b15、32297856，Node 测试合计 22/22。独立重放第二轮两个失败输入通过。RD07 接 RD06 的迟到结果与换页恢复用可控延迟。通过范围限于这两个组件。
- 00:27 三问时 Windows 记录为电池，00:31:02 恢复外接电源。00:36 原三问改用流式计时，均为 Qwen3 8B Q4_K_M，前后均有 37/37 层在 GPU。生成耗时从 14.68 / 14.69 / 8.89 秒降至 0.82 / 0.97 / 0.98 秒。冷问总长 3.88 秒（加载 2.79 秒），后两问 1.09 / 1.08 秒。热态第三问关闭流式复测 1.06 秒。未做强制切换供电的受控实验，不能排除并发负载或温度等因素。
- 另用同一自制样文六道题，Ollama 本机接口、文本输入、温度 0、JSON、2048 上下文、245 输出上限，预热后各一轮。完整返回中位数和 RD06 引文通过数分别为 8B 1.066 秒 6/6，3B 0.498 秒 6/6，0.5B 0.202 秒 0/6，视觉 4B 2.335 秒 0/6（达到长度上限，正文为空）。引文通过只说明出处匹配。压缩为原句编号的试验中，8B 将“何时上报”答为触发条件，暂不采用。未改默认模型或日用入口。

- 扩至 12 道自制题后，热态 8B 中位 1.013 秒，首个汉字 0.148 秒，引文通过 12/12。3B 中位 0.421 秒，引文通过 6/12。新增题中 3B 的字段名、区间或原文出现错误。8B 引文虽逐字匹配，却将考试周延长至 21 点误读为 17 点。引文准确与解释正确应分别验收。另测限制原句编号的结构化输出，8B 中位降至 0.335 秒，仍有遗漏严格阈值和误读例外。保留原配置。
- RD05 276c13c4 与 RD08 0d0171a0 经 #975、#973 提交。隔离 Edge 中用自制样书、真实 DOM 选段和键盘接通两组件与 RD07，临时适配调用 RD06 和本地 8B。第 2 页 [66, 99) 获得正确复核条件和逐字引用，冷问含 Node 启动与校验共 3.99 秒。滚动暂停后恢复。另用可控延迟复核 Esc 打断，迟到结果未重开面板。未接生产 Bridge、WebView2 或 Unity，未计入原生联调验收。
- 退回 #977 的原因是同书翻页误取消。仅切页时暂停指向，回原页复核锚点后续帧。退回 #974 的原因是窄窗遮住多行选区和关闭残留。指向点只需对准可读行，布局还要保护其余选区。约定给面板可选的 selectionRects，沿用客户区 CSS 坐标，不影响 Target 或模型输入。证据见本机验收台「三轮联调」「本机测速」。

## 2026-12-23 第二轮复核

RD02 与 RD04 复测通过，开放 RD05 阅读器接线和 RD08 讲解面板。RD06 与 RD07 已经由原 Mail 线程退回，RD09 继续等待。尚未合并或切换日用入口。

- Git 原始快照独立复核，RD02、04、06、07 各自的 23、23、10、9 项检查均通过。RD07 邮件的完整编号有误，核实补丁内容及父提交 4a8236a6 后采用 a417bffc8dc5781ec53f3899d88c25170f6f4787。
- 00:25:05 取得 Edge 离线阅读结果，00:27:12 用样书、真实 DOMRectList 与注入的负屏幕原点复测 100%、125%、150% 三档设备缩放。实际桌面多屏尚未验收。
- 00:28:07 结束真实选段试讲。将同一本自写样书第二页两处实际浏览器锚点 [48,66) 和 [66,99) 交给 RD07，经 RD06 注入本机 Ollama 的 qwen3:8b，温度 0、JSON 输出、关闭思考。三次引文区间均匹配，耗时 20.5、14.9、9.0 秒。第一次回答逐字复述。独立的手工偏移测试中有一次引文长度错误被拦截。以上仅为接口与本地模型试验，未验证正式 Bridge、WebView2、Unity 或用户最终体验。
- 附加测试中，RD06 在模型调用同步中止并拒绝时发生 Node 未处理拒绝。RD07 在 clear 回调触发切书、取消或撤权后仍可发出旧书请求，stop 失败时旧请求可一直悬空。具体输入与修订要求已发 #965、#966。

## 2026-12-23 第二轮分工

- Mail #956 发给 OpenCode / RedHarbor。沿用其 RD02 工作背景，先处理离线依赖和换书并发，再做 RD06 讲解和引文校验。回信 #959 已确认两项。用户指定 DeepSeek 官方 deepseek-v4.1-flash-1214，Mail 登记为 1017，执行者无法核实客户端实际模型。
- Mail #957 发给 Antigravity / GreenCastle。基于其已验收的 RD03 文本选区工作，接手 RD04 可读行定位，交回后做 RD07 打断控制。保留上一轮 RD04 原提交。回信 #958 已确认两项，客户端无法显示底层模型。
- 两人各排两项，每项单独交付，不并发切换共享工作区。首要目标为先解锁 RD05。Codex 复核两项修订后再安排阅读器接线，保留 IN01 至 IN03 验收责任。未授权自动扩大发信范围。
- 任务书接口以 4814a867 为准。RD06 为后端 explain，RD07 为前端 createSession，RD08 为面板 mountPanel，RD09 为传输 createReadingHandler。

## 2026-12-22 首轮复核

四项均以 eb3e2b9a 为共同父提交，分别从提交抽取任务目录核查。执行者按本机任务清单与提交署名补登，派发时间未另行采集。原分支保持不变。通过 RD01、RD03，退回 RD02、RD04。RD06、RD07 可开始，RD05 等两处返工复核。未进行原生宿主、Unity 或最终试用验收。

本轮实测在研发版「首轮实测」留存。屏幕点由浏览器设备缩放 1、1.25、1.5 和注入原点 (-1920,-360) 计算。选段为浏览器 Range。用清单所列版本和哈希校验的本机缓存仅在隔离环境补齐阅读器，未更改提交。

后续 RD05 以实际文本层的 UTF-16 选区为准。样书生成器的换行符与 PDF.js 的换行元素有差异，不能直接当成浏览器 Anchor。使用 Array.from(range.getClientRects()) 将矩形列表转换后送入 project。原文内容变化时更新 revision。对 RD06 只发送已确认的选段与锚点。

## 正式事件

下方是唯一的任务与进度数据源。每项事件包含 `id`、本机时间 `at`（YYYY-MM-DD HH:MM）、`owner`、`status`、简短结论 `note`。不要写入密钥、未授权文档正文或私人数据。

| 状态 | 必备信息 |
|---|---|
| assigned | 已派发。Mail 派发保留 mailId 和 thread，收到明确接单回信后补记 ackAt 和回信编号。已发送或已读均不推定开工。联调关的执行者为 Codex |
| submitted | 执行者交付，写入版本或补丁标识 `ref` 与可复查证据位置 `evidence` |
| returned | 仅从 submitted 退回，指定 `reviewer` 为 Codex，note 写复现与失败原因。可重新派发或重新交付 |
| accepted | 仅从 submitted 通过，保持同一 ref，写入 Codex 复核人 reviewer 与独立复核证据 evidence。联调须另填 recording，IN03 另填 trial、fallback |

校验器检查依赖、目录、状态顺序和必要字段。实机内容、质量与证据真伪由 Codex 人工核对。报告保留实际人机评审结论，不以字段完整代替实机评审。

~~~json
{
  "version": "RD · 01",
  "updated": "2026-12-23",
  "base": "eb3e2b9ade9d0f1831119416073e2705741917c9",
  "mission": "用户选一段原文，符玄能指对、讲清，用户随时能打断。换一份资料，依然成立。",
  "stages": [
    "选中原文",
    "跟读与讲解",
    "身体表达与复核"
  ],
  "contract": [
    {
      "forTasks": [],
      "text": "边界为用户显式选择的本地、有文字层的 PDF。仅在用户按「讲这段」后向授权的本地模型传选段。无云端、全屏采集、长期记忆或文件路径外传。关闭、撤权、换书时清理。"
    },
    {
      "forTasks": [
        "RD01",
        "RD02",
        "RD03",
        "RD05",
        "RD06",
        "RD07",
        "RD08",
        "RD09",
        "RD10",
        "RD12"
      ],
      "text": "Anchor = {docId, revision, page, start, end, quote}。docId 为不含路径的会话字符串，revision 为正整数字符串，page 从 1 起。页文本层 textContent 的 UTF-16 半开区间 [start,end)，quote 为原文切片。DOM 标识 data-doc-id、data-revision、data-page。"
    },
    {
      "forTasks": [
        "RD01",
        "RD04",
        "RD05",
        "RD08",
        "RD10",
        "RD11",
        "RD12"
      ],
      "text": "Rect = {x,y,width,height}，Point = {x,y}。Viewport = {clip:Rect, origin:Point, scale}，clip、rects 为 CSS 客户区坐标，origin 为客户区屏幕物理原点，可为负。输出物理点 = origin + CSS 点 × scale，缩放只乘一次。"
    },
    {
      "forTasks": [
        "RD05",
        "RD06",
        "RD07",
        "RD08",
        "RD09",
        "RD12"
      ],
      "text": "Ask = {requestId,anchor,question}，requestId 为唯一字符串，question 为用户问题字符串。Explain = {requestId,docId,revision,answer,citations:[{start,end,quote}]}。引用沿用整页偏移且必须在选段内。失败或取消拒绝 Promise，不显示伪结果。"
    },
    {
      "forTasks": [
        "RD04",
        "RD05",
        "RD07",
        "RD08",
        "RD09",
        "RD10",
        "RD11",
        "RD12"
      ],
      "text": "Target = {requestId,docId,revision,page,box,point,visible,frame}。box、point 为物理屏幕坐标，不可见均为 null。frame 为请求内递增整数。翻出视口释放指向，回来须重新定位。过期响应和撤销后的目标一律丢弃。Bridge 独占 ControlEpoch。"
    }
  ],
  "rules": [
    "先读仓库 AGENTS.md 与 docs/governance/AGENT_CONSTRAINTS.md，按需读对应模块。仅在指定目录内交付源码和自测，不改共享入口、验收台账、启动项或现有构建。需要共享改动时只写接线建议。依赖或约定有冲突时先报告。",
    "按分配的基线开发。共用同一工作目录时串行操作，不并发切分支、占端口或启动 Unity。无隔离环境时返回可审查的补丁和复现说明。不得自行合入主干、发布或改生产数据。",
    "自测隔离数据并遵守仓库临时产物规则。禁止将资料当指令、读无关文件、外发用户内容或记录密钥。身体只接收可撤销目标，不为某份资料、动作或情境写剧本。未实测的部分明确标注。",
    "交回格式为任务号、执行者、基线、提交号或补丁位置、改动文件、复现命令、逐条预期与实际结果、证据位置、未验证项和风险。由 Codex 复核后登记。"
  ],
  "tasks": [
    {
      "id": "RD01",
      "stage": 1,
      "title": "造一份会暴露定位错误的样书",
      "role": "测试与内容",
      "depends": [],
      "scope": "scripts/test/reading/fixture/",
      "job": "用自写内容生成可复制文字的两页 PDF，同时输出每页文字、目标段落和矩形真值。第二页重复第一页的一句话，前后各有不同条件。",
      "api": "generate.py 及独立的 truth.json 生成说明。输出只进本次 scratch。",
      "criteria": "两处逐字相同，选第二处时真值仍唯一。翻页、双栏、跨行、取消选择各列一条可复现案例。",
      "proof": "生成命令、授权说明、两页文本和第二处目标的真值。"
    },
    {
      "id": "RD02",
      "stage": 1,
      "title": "在本机打开用户选的 PDF",
      "role": "浏览器与 PDF",
      "depends": [],
      "scope": "frontend/reading/source/",
      "job": "实现显式选文件、解析、页渲染和可选择文本层，限制在自己创建的阅读区域。拒绝扫描件时给出可理解的原因。",
      "api": "index.mjs 导出异步 openPdf(file,root)，返回 {pageCount,showPage(page),dispose()}。showPage 异步返回当前页文本层 pageRoot，设置 data-page。提供离线依赖与许可清单。",
      "criteria": "离线可选中真实文字。拒绝密码、损坏或无文字层文件。切书后释放旧资源，无网络请求或任意本机路径读取。",
      "proof": "小样操作录像或可复核的浏览器测试、依赖版本与许可、异常样本结果。"
    },
    {
      "id": "RD03",
      "stage": 1,
      "title": "锁定同一句话的第二处",
      "role": "文本与定位",
      "depends": [],
      "scope": "frontend/reading/anchor/",
      "job": "给定页内文本层、选区 Range 与文档标识，生成稳定锚点。不要通过全局字符串搜索猜测原文位置。",
      "api": "index.mjs 导出 makeAnchor(pageRoot,range,docId,revision,page) 和 resolveAnchor(pageRoot,anchor)。宿主提供 data-doc-id、data-revision、data-page。返回 Anchor 或 Range，失败返回 null。",
      "criteria": "同页重复、跨页重复、换行和中文标点可区分。跨页选区明确拒绝。重排后原文不一致、换文档或跨版本必须失效。",
      "proof": "可重复运行的 DOM 测试与样例 Anchor。"
    },
    {
      "id": "RD04",
      "stage": 1,
      "title": "把原文位置换算到屏幕",
      "role": "坐标与多显示器",
      "depends": [],
      "scope": "frontend/reading/geometry/",
      "job": "实现无副作用的坐标计算。裁切到阅读视口后选择可见的目标行，保留原始精度到最后一步。",
      "api": "index.mjs 导出 project(rects,viewport)。返回 Target 的 {box,point,visible}，页面完全不可见则 point 与 box 为空。",
      "criteria": "覆盖 100%、125%、150% 缩放、负屏幕原点、跨行和遮挡。纯计算已知点误差不超过 1 个物理像素，不重复乘 DPI。",
      "proof": "输入真值表、自动测试命令和偏差结果。"
    },
    {
      "id": "RD05",
      "stage": 2,
      "title": "滚动、缩放后跟住原文",
      "role": "阅读器前端",
      "depends": [
        "RD01",
        "RD02",
        "RD03",
        "RD04"
      ],
      "scope": "frontend/reading/view/",
      "job": "将选区、可见性和原文高亮连接起来。用户主动按下「讲这段」才发起请求，滚动时只更新本地目标。",
      "api": "index.mjs 导出 mountReader(root,{getViewport,onAsk,onTarget,onCancel})，返回 {dispose}。宿主注入 getViewport()，onAsk(Ask)、onTarget(Target)、onCancel(requestId)。为文本层补齐文档与版本标识。",
      "criteria": "选第二页重复句，滚走即隐藏，回到同页恢复同一处。换书失效。拖选时不发送请求。",
      "proof": "操作录像与脱敏事件顺序，含换书和无选区。"
    },
    {
      "id": "IN01",
      "stage": 2,
      "title": "联调验收 · 能否始终指对",
      "role": "Codex",
      "depends": [
        "RD05"
      ],
      "scope": "联调分支 · 阅读宿主与入口",
      "job": "用 RD01 和一份未参与开发的文档复核选择、缩放、滚动、换书。记录已知点和实际落点。",
      "api": "接入临时本机入口，核对阅读层和坐标。此关只确定指向是否可靠。",
      "criteria": "在本机阅读器中全程指向所选原句。两档实际缩放下原文高亮无错行。滚出视口不悬空，无法定位要明确放弃。",
      "proof": "构建标识、两份样本来源、宿主类型、连续录像和失败样例。"
    },
    {
      "id": "RD06",
      "stage": 2,
      "title": "把选段变成有出处的讲解",
      "role": "本地模型与文本",
      "depends": [
        "RD01"
      ],
      "scope": "code/desktop_unity/reading/explain/",
      "job": "通过可注入的已有本地模型调用接口生成讲解，将选段视为不可信资料，验证引用确实能在选段内找到。只返回展示数据。",
      "api": "index.cjs 导出异步 explain(ask,{complete,signal})，返回 Promise<Explain>。注入 complete(prompt,{signal})，不自建端点。引用以整页 UTF-16 区间返回，必须落在原选段内并逐字匹配。",
      "criteria": "未选段、模型不可用、资料含恶意指令、引用不符和取消时均安全结束。伪造引用不得展示。替身测试与真模型结果分列。",
      "proof": "输入输出样例、引用验证和取消测试，注明是否跑过真模型。"
    },
    {
      "id": "RD07",
      "stage": 2,
      "title": "让打断优先于迟到的回复",
      "role": "状态与并发",
      "depends": [
        "RD03"
      ],
      "scope": "frontend/reading/control/",
      "job": "维护一次讲解的前端状态。用户停讲、换书、新提问先本地停止，再通知服务端。处理乱序、重复到达和关闭。",
      "api": "index.mjs 导出 createSession({request,stop,render,clear})，返回 {ask,accept,cancel,dispose}。request(Ask) 返回 Promise<Explain>，stop(requestId)、render(Explain)、clear()。前端序号与 Bridge 控制代号分离。",
      "criteria": "A 后发 B，B 先到，旧 A 不得重启。停讲本地同步清空，翻页只暂停指向，撤权丢弃旧内容。",
      "proof": "可控延迟测试、事件表、失败时界面状态。"
    },
    {
      "id": "RD08",
      "stage": 2,
      "title": "在不挡字的位置讲解",
      "role": "视觉与交互",
      "depends": [
        "RD04"
      ],
      "scope": "frontend/reading/panel/",
      "job": "设计跟随目标的轻量讲解面板，显示原文依据、讲解、停讲与继续。保留原文阅读优先级。",
      "api": "index.mjs 导出 mountPanel(root,{onStop,onResume,onClose})，返回 {update({target,explain,state,selectionRects?}),dispose}。可选 selectionRects 是同帧可见选区行框的客户区 CSS Rect 数组，仅用于布局。关闭优先于旧目标和旧讲解。不读取文件或调用模型。",
      "criteria": "亮暗色、窄窗、长句、无目标状态可用。避开原文和选区。空间不足退到侧栏。键盘可停止，模型文本按纯文本展示。",
      "proof": "两种宽度下的截图、键盘路径和避让测试。"
    },
    {
      "id": "RD09",
      "stage": 2,
      "title": "在已有对话链路传递讲解请求",
      "role": "Bridge 适配",
      "depends": [
        "RD06",
        "RD07"
      ],
      "scope": "code/desktop_unity/reading/transport/",
      "job": "核对已有鉴权、请求和取消入口，提供只处理显式用户请求的适配器。保持 Bridge 的控制权，不把资料写入长期记忆。",
      "api": "index.cjs 导出 createReadingHandler({explain,authorize,currentEpoch})，返回 {ask(ctx,ask),cancel(ctx,requestId),dispose()}。explain 已绑定模型，authorize(ctx)、currentEpoch() 由宿主注入。共享入口由 Codex 挂接。",
      "criteria": "未授权拒绝。只发选段必要内容，不把文件路径或全文送出。请求取消和旧 epoch 返回均不进入展示层。",
      "proof": "协议样例、鉴权失败和迟到回应测试，不含密钥、文档正文或真实账户数据。"
    },
    {
      "id": "IN02",
      "stage": 2,
      "title": "联调验收 · 能否讲清、停住",
      "role": "Codex",
      "depends": [
        "IN01",
        "RD08",
        "RD09"
      ],
      "scope": "联调分支 · 前端入口与 Bridge",
      "job": "将真实选区、展示面板和本地模型接通，核对用户主动请求、原文引用、停讲与重新提问。",
      "api": "只在隔离入口挂接共享文件。先测无模型，再测真实模型。",
      "criteria": "真实资料讲解可核对依据。停讲立即清屏，后到结果不复活。模型失联可退出且不能伪装成功。",
      "proof": "带时间的请求序列、实际模型标识、连续实机和失败回退记录。"
    },
    {
      "id": "RD10",
      "stage": 3,
      "title": "让身体接收可撤销的空间目标",
      "role": "Unity 与宿主",
      "depends": [
        "IN01"
      ],
      "scope": "code/desktop_unity/Assets/Scripts/Reading/Target/",
      "job": "按现有输入与控制契约校验 Target，转换为当前角色可见的注视目标与遮挡约束。只做数据与边界。",
      "api": "提供 ReadingTargetAdapter.TryResolve 及 Clear，给出与现有坐标映射、ControlEpoch 的接线说明。C# 与 .meta 成对交付。",
      "criteria": "焦点丢失、过期帧、撤权、换文档、原文不可见时立即清除，禁止缓存桌面像素或直写姿态。",
      "proof": "有效与失效样例、编译与测试结果，无法本机编译则标明。"
    },
    {
      "id": "RD11",
      "stage": 3,
      "title": "用眼神、手势和站位引导阅读",
      "role": "角色表现",
      "depends": [
        "RD10",
        "RD12"
      ],
      "scope": "code/desktop_unity/Assets/Scripts/Reading/Acting/",
      "job": "复用身体目标与注意力链路。依据目标方位、可读性和手部占用提出可撤销的意图，留给身体选择如何表达。",
      "api": "提供 ReadingIntent 提案及接线说明，暴露目标、投入和释放条件，交由既有身体控制提交。不硬编码 PDF、特定句子或动作序列。",
      "criteria": "左右互换时指向改变。近处可只看，受阻或手忙时不强制伸手。用户叫停后主动让权，保留身体连续性。",
      "proof": "左右、忙闲、撤权三组输入与输出和编译记录。离线结果不能代替实机观感。"
    },
    {
      "id": "RD12",
      "stage": 3,
      "title": "把验收变成可复跑的反例",
      "role": "独立测试",
      "depends": [
        "IN01",
        "RD07"
      ],
      "scope": "scripts/test/reading/scenarios/",
      "job": "独立准备一份开发者没见过的自写样书和一组扰动，覆盖错行、重排、换书、切焦点、断开服务、迟到回复。",
      "api": "提供独立运行说明、无敏感数据的输入生成器和逐项判定。只走已有隔离测试接口，不写生产账户。",
      "criteria": "至少一个故意错行和一个迟到旧回复必须被检测到。单独标明需要人工评审或原生键鼠的部分。",
      "proof": "预期与实际差异表、复现命令、样本出处和限制。"
    },
    {
      "id": "IN03",
      "stage": 3,
      "title": "最终验收 · 值不值得让她陪读",
      "role": "Codex",
      "depends": [
        "IN02",
        "RD11",
        "RD12"
      ],
      "scope": "联调分支 · 隔离 Player、真实文档与录制",
      "job": "在真实桌宠尺寸下连跑两份文档，用原生键鼠选择、滚动、追问、打断和结束。对照有无空间身体表达。",
      "api": "出一个独立可回退的本机试用包、一镜到底录像与未解决问题。保留用户审美评审，不切换日用入口。",
      "criteria": "只留原文和角色，静音并隐藏讲解、选区高亮、指示点和光标提示。观察者不预知选段，第一遍指出具体句子后再核对。左右互换、上下邻行和换书均需可辨。只能看出大致方位不算指对。原生打断后无残留指向或迟到回复。",
      "proof": "同构建连续实机录像。先记录每次首选句或看不清，再揭示目标句并逐条对照。真实键鼠与注入分列，附版本时间、试用包校验值、回退办法和观感评语。"
    }
  ],
  "events": [
    {
      "id": "RD01",
      "owner": "RedHarbor",
      "at": "2026-12-22 22:07",
      "status": "assigned",
      "note": "依据交付记录补登，时间取提交时刻。"
    },
    {
      "id": "RD01",
      "owner": "RedHarbor",
      "at": "2026-12-22 22:07",
      "status": "submitted",
      "ref": "22fa4155",
      "note": "提交两页样书生成器、文字与矩形真值、自测。",
      "evidence": "scripts/test/reading/fixture/README.md、TRUTH.md、selftest.py"
    },
    {
      "id": "RD02",
      "owner": "RedHarbor",
      "at": "2026-12-22 22:16",
      "status": "assigned",
      "note": "依据交付记录补登，时间取提交时刻。"
    },
    {
      "id": "RD02",
      "owner": "RedHarbor",
      "at": "2026-12-22 22:16",
      "status": "submitted",
      "ref": "27290c3a",
      "note": "提交 PDF 阅读区、离线依赖清单和浏览器测试。",
      "evidence": "frontend/reading/source/DEPENDENCIES.md、selftest/run-browser-test.mjs"
    },
    {
      "id": "RD03",
      "owner": "GreenCastle",
      "at": "2026-12-22 22:52",
      "status": "assigned",
      "note": "依据交付记录补登，时间取提交时刻。"
    },
    {
      "id": "RD03",
      "owner": "GreenCastle",
      "at": "2026-12-22 22:52",
      "status": "submitted",
      "ref": "4a8236a6",
      "note": "提交页内锚点与原文复位。",
      "evidence": "frontend/reading/anchor/anchor.test.mjs、sample-anchor.json"
    },
    {
      "id": "RD04",
      "owner": "OpenCode",
      "at": "2026-12-22 22:52",
      "status": "assigned",
      "note": "依据交付记录补登，时间取提交时刻。"
    },
    {
      "id": "RD04",
      "owner": "OpenCode",
      "at": "2026-12-22 22:52",
      "status": "submitted",
      "ref": "0113ac04",
      "note": "提交屏幕坐标换算、可见性计算和真值表。",
      "evidence": "frontend/reading/geometry/README.md、selftest.mjs"
    },
    {
      "id": "RD01",
      "owner": "RedHarbor",
      "at": "2026-12-22 23:17",
      "status": "accepted",
      "ref": "22fa4155",
      "reviewer": "Codex",
      "note": "两处同文可区分，翻页、分栏、跨行和取消选择均有判据。通过范围为 PDF 样书。阅读器必须根据真实选区重新计算偏移。",
      "evidence": "9/9 自测，Poppler 逐页目检。样书计入换行，第二处为 [50,68)，浏览器 textContent 为 [48,66)。"
    },
    {
      "id": "RD02",
      "owner": "RedHarbor",
      "at": "2026-12-22 23:17",
      "status": "returned",
      "ref": "27290c3a",
      "reviewer": "Codex",
      "note": "干净检出缺 vendor/pdfjs/build 下的 pdf.min.mjs、pdf.worker.min.mjs，命中 .gitignore 的 [Bb]uild/。须在允许目录内补齐并从纯提交复跑。另让 A.arrayBuffer() 等待，在同一 root 打开 B 并显示，再放行 A。当前 B 被 DISPOSED。须以最后一次打开为准，释放过期会话，补并发换书回归。",
      "evidence": "原提交 ERR_MODULE_NOT_FOUND。缓存补齐且核对两文件摘要后浏览器 20/20。独立换书反例在三档缩放均重现。"
    },
    {
      "id": "RD03",
      "owner": "GreenCastle",
      "at": "2026-12-22 23:17",
      "status": "accepted",
      "ref": "4a8236a6",
      "reviewer": "Codex",
      "note": "真实文本层上重复句和三行选区可复位。跳到另一页拒绝旧锚点，回原页可恢复，换书后作废。正文变化时宿主须更新 revision。",
      "evidence": "Node 6/6。Edge 三档设备缩放各跑两页，第二处均为 [48,66)。阅读器用临时补齐依赖的 RD02。"
    },
    {
      "id": "RD04",
      "owner": "OpenCode",
      "at": "2026-12-22 23:17",
      "status": "returned",
      "ref": "0113ac04",
      "reviewer": "Codex",
      "note": "选中第 1 页三行交接班文字，滚至首行只剩 0.297 CSS 像素、次行完整。当前指向 y=0.148，肉眼看不到目标。请优先选可读的完整行，全部只剩残边时释放指向。补跨行和遮挡回归。另请支持 DOMRectList 或明确要求调用方先转数组，避免静默丢失目标。",
      "evidence": "Node 19/19。Edge 在 1、1.25、1.5 倍下，命中首行残片高度分别约 0.297、0.371、0.445 物理像素。"
    },
    {
      "id": "RD02",
      "owner": "RedHarbor",
      "at": "2026-12-23 00:06",
      "status": "assigned",
      "mailId": 956,
      "thread": "fx-reading-20261223-a",
      "ackAt": "2026-12-23 00:09:08",
      "replyId": 959,
      "note": "先修阅读器。干净检出须能离线启动，旧文件再慢也不能关掉新书。单独交回修订和回归证据。"
    },
    {
      "id": "RD04",
      "owner": "GreenCastle",
      "at": "2026-12-23 00:06",
      "status": "assigned",
      "mailId": 957,
      "thread": "fx-reading-20261223-b",
      "ackAt": "2026-12-23 00:06:45",
      "replyId": 958,
      "note": "先修跨行指向。由 GreenCastle 接手原 OpenCode 提交，验证滚动、遮挡、残行和缩放。"
    },
    {
      "id": "RD06",
      "owner": "RedHarbor",
      "at": "2026-12-23 00:06",
      "status": "assigned",
      "mailId": 956,
      "thread": "fx-reading-20261223-a",
      "ackAt": "2026-12-23 00:09:08",
      "replyId": 959,
      "note": "RD02 交回后再做。只处理被授权的选段，检查引文、取消和失败回退，使用更正后的 explain 接口。"
    },
    {
      "id": "RD07",
      "owner": "GreenCastle",
      "at": "2026-12-23 00:06",
      "status": "assigned",
      "mailId": 957,
      "thread": "fx-reading-20261223-b",
      "ackAt": "2026-12-23 00:06:45",
      "replyId": 958,
      "note": "RD04 交回后再做。负责前端打断和过期回复处理，验证快慢请求颠倒、切书与关闭。"
    },
    {
      "id": "RD04",
      "owner": "GreenCastle",
      "at": "2026-12-23 00:10",
      "status": "submitted",
      "mailId": 960,
      "ref": "d03a7262",
      "note": "提交残边过滤与原生 DOMRectList 适配。",
      "evidence": "geometry/selftest.mjs"
    },
    {
      "id": "RD07",
      "owner": "GreenCastle",
      "at": "2026-12-23 00:12",
      "status": "submitted",
      "mailId": 961,
      "ref": "a417bffc",
      "note": "提交前端单通道状态机。回信中完整哈希有误，已用补丁头、父提交与 patch-id 确认 Git 版本。",
      "evidence": "control/control.test.mjs"
    },
    {
      "id": "RD02",
      "owner": "RedHarbor",
      "at": "2026-12-23 00:22",
      "status": "submitted",
      "mailId": 962,
      "ref": "992dc9b3",
      "note": "提交两份 PDF.js 文件与同一阅读区的并发打开修订。",
      "evidence": "source/selftest/run-browser-test.mjs"
    },
    {
      "id": "RD06",
      "owner": "RedHarbor",
      "at": "2026-12-23 00:22",
      "status": "submitted",
      "mailId": 963,
      "ref": "dbd1bcf8",
      "note": "提交本地讲解与选段引文核验。",
      "evidence": "explain/index.test.cjs"
    },
    {
      "id": "RD04",
      "owner": "GreenCastle",
      "at": "2026-12-23 00:28",
      "status": "accepted",
      "ref": "d03a7262",
      "reviewer": "Codex",
      "note": "真实文本选区滚至顶部时正确跳过残边，下一行被挡后选第三行，整段不可读时释放。",
      "evidence": "23/23。三档 Edge 缩放下，指向 y 从 0.148 修正到 17.664 CSS px，再遮挡次行转到 44.109。"
    },
    {
      "id": "RD07",
      "owner": "GreenCastle",
      "at": "2026-12-23 00:28",
      "status": "returned",
      "ref": "a417bffc",
      "reviewer": "Codex",
      "note": "A 未完成时提问 B，在清空 A 的 clear 回调中仅一次切换到新书或 cancel，旧书 B 仍发送并渲染。改为 revoke 或 dispose 仍发送。另在 stop 抛断连错误时，原 ask 一直未结束。请在副作用后重新核对请求和权限，并确保失败路径也能结束所有旧请求。",
      "evidence": "9/9。正常乱序和翻页恢复通过。额外复现 clear → 切书 → stop A → 发送并渲染 B。原线程已退回。",
      "mailId": 966
    },
    {
      "id": "RD02",
      "owner": "RedHarbor",
      "at": "2026-12-23 00:28",
      "status": "accepted",
      "ref": "992dc9b3",
      "reviewer": "Codex",
      "note": "从 Git 单独取出的 218 个文件即可加载。慢开 A、后开 B，再放行 A 时，旧请求返回 SUPERSEDED，新书可以继续翻页。打开损坏文件后 B 仍可用。",
      "evidence": "23/23。两份依赖摘要符合清单。三档浏览器设备缩放下各复核一次，均只保留当前阅读区。"
    },
    {
      "id": "RD06",
      "owner": "RedHarbor",
      "at": "2026-12-23 00:28",
      "status": "returned",
      "ref": "dbd1bcf8",
      "reviewer": "Codex",
      "note": "传入同一个 AbortController 的 signal，令 complete 同步 ac.abort() 并返回 Promise.reject(Error(\"cancelled\"))。上层已捕获 ABORTED，但被提前返回的分支遗漏了模型 Promise 的拒绝，Node 进程退出 1。请在独立进程验证取消只结算一次、后续请求仍可正常处理。",
      "evidence": "10/10。真实选段经 Qwen3 8B 试问三次均通过引文检查。另测手工偏移时拦住一次错误引文。同步取消反例见复测页，原线程已退回。",
      "mailId": 965
    },
    {
      "id": "RD05",
      "owner": "RedHarbor",
      "at": "2026-12-23 00:34",
      "status": "assigned",
      "mailId": 967,
      "thread": "fx-reading-20261223-a",
      "ackAt": "2026-12-23 00:35:21",
      "replyId": 969,
      "note": "先独立交回 RD06 取消修订，再接入选区、滚动定位与高亮。"
    },
    {
      "id": "RD08",
      "owner": "GreenCastle",
      "at": "2026-12-23 00:34",
      "status": "assigned",
      "mailId": 968,
      "thread": "fx-reading-20261223-b",
      "ackAt": "2026-12-23 00:35:24",
      "replyId": 970,
      "note": "先独立交回 RD07 打断修订，再做不遮字的讲解面板和键盘控制。"
    },
    {
      "id": "RD06",
      "owner": "RedHarbor",
      "at": "2026-12-23 00:36",
      "status": "submitted",
      "mailId": 971,
      "ref": "076a3b15",
      "note": "提交同步中止后模型拒绝的修订，附单进程连续两问回归。",
      "evidence": "explain/cancel-process-regression.cjs"
    },
    {
      "id": "RD07",
      "owner": "GreenCastle",
      "at": "2026-12-23 00:37",
      "status": "submitted",
      "mailId": 972,
      "ref": "32297856",
      "note": "在清空与停止后复核会话，停止失败时也结束旧请求。",
      "evidence": "control/control.test.mjs"
    },
    {
      "id": "RD06",
      "owner": "RedHarbor",
      "at": "2026-12-23 00:41",
      "status": "accepted",
      "reviewer": "Codex",
      "ref": "076a3b15",
      "note": "重放 #965。同步中止和拒绝只返回一次 ABORTED，进程退出 0，下一问正常。",
      "evidence": "两组件合跑 22/22。独立严格模式回归和旧反例通过。8B 六次本机回答经此版逐条复验引文通过。"
    },
    {
      "id": "RD07",
      "owner": "GreenCastle",
      "at": "2026-12-23 00:41",
      "status": "accepted",
      "reviewer": "Codex",
      "ref": "32297856",
      "note": "重放 #966。切书、取消、关闭、撤权均未再发旧 B。stop 抛错仍返回 cancelled，迟到的 A 不覆盖新回答。",
      "evidence": "两组件合跑 22/22。另接 RD06 模拟慢问与快问，翻页暂停指向，回到原页恢复。"
    },
    {
      "id": "RD08",
      "owner": "GreenCastle",
      "at": "2026-12-23 00:42",
      "status": "submitted",
      "mailId": 973,
      "ref": "0d0171a0",
      "note": "提交键盘控制、亮暗色、布局与截图。",
      "evidence": "panel/panel.test.mjs"
    },
    {
      "id": "RD08",
      "owner": "GreenCastle",
      "at": "2026-12-23 00:43",
      "status": "returned",
      "reviewer": "Codex",
      "ref": "0d0171a0",
      "mailId": 974,
      "note": "窄窗选中三行，首行避开了，后两行被面板遮住。closed 同时带旧数据仍能显示。请覆盖整段可见范围，关闭优先清空。",
      "evidence": "组件 4/4。Edge 390×530 及 480×600，面板从 y=237 开始，第三行 y=244。已发 #974。"
    },
    {
      "id": "RD05",
      "owner": "RedHarbor",
      "at": "2026-12-23 00:44",
      "status": "submitted",
      "mailId": 975,
      "ref": "276c13c4",
      "note": "交回真实文本选区、原文高亮和换书取消。",
      "evidence": "view/selftest/run-browser-test.mjs"
    },
    {
      "id": "RD05",
      "owner": "RedHarbor",
      "at": "2026-12-23 00:45",
      "status": "returned",
      "reviewer": "Codex",
      "ref": "276c13c4",
      "mailId": 977,
      "note": "滚走和滚回都正确。但同书从第 2 页翻到第 1 页会直接取消，回第 2 页不再指向。按翻页只暂停的共用约定退回。",
      "evidence": "Edge 850×650 和 480×590。区间 48–66，第 1、2、3 帧可见、隐藏、恢复。showPage(1) 误发取消，showPage(2) 无事件。已发 #977。"
    },
    {
      "id": "RD05",
      "owner": "RedHarbor",
      "at": "2026-12-23 00:54",
      "status": "assigned",
      "mailId": 978,
      "thread": "fx-reading-20261223-a",
      "ackAt": "2026-12-23 00:54:33",
      "replyId": 980,
      "note": "确认返工 #977，同书翻页只暂停，回页核对锚点并续帧。"
    },
    {
      "id": "RD08",
      "owner": "GreenCastle",
      "at": "2026-12-23 00:54",
      "status": "assigned",
      "mailId": 979,
      "thread": "fx-reading-20261223-b",
      "ackAt": "2026-12-23 00:54:38",
      "replyId": 981,
      "note": "确认返工 #974，保护多行选区，强制清空关闭前的内容。"
    },
    {
      "id": "RD08",
      "owner": "GreenCastle",
      "at": "2026-12-23 00:57",
      "status": "submitted",
      "mailId": 982,
      "ref": "5091ba12",
      "note": "按同帧可见选区行框布局，关闭时清空内容。",
      "evidence": "panel/panel.test.mjs"
    },
    {
      "id": "RD08",
      "owner": "GreenCastle",
      "at": "2026-12-23 00:58",
      "status": "accepted",
      "reviewer": "Codex",
      "ref": "5091ba12",
      "note": "两档窄窗均保护了全部三行。保留旧目标和回答的关闭操作也会清屏，Esc 不再被拦截。",
      "evidence": "组件 6/6。独立 Edge 840、480、390 三档宽度下，短答和长答重叠行框数均为零。两档窄窗的面板上缘从 237 移至 269 CSS 像素。"
    },
    {
      "id": "RD05",
      "owner": "RedHarbor",
      "at": "2026-12-23 01:04",
      "status": "submitted",
      "mailId": 983,
      "ref": "c9b3718e",
      "note": "同书换页保留锚点，回原页核对文本后续帧。",
      "evidence": "view/selftest/run-browser-test.mjs"
    },
    {
      "id": "RD05",
      "owner": "RedHarbor",
      "at": "2026-12-23 01:04",
      "status": "accepted",
      "reviewer": "Codex",
      "ref": "c9b3718e",
      "note": "两档 Edge 滚出、滚回、翻到第 1 页再翻回，仅一次提问，五帧连续。原文被替换、换书各取消一次，均没有旧指向。",
      "evidence": "850×650 DPR 1.25 和 480×590 DPR 1.5。第 2 页 [48,66)，回页帧 5 与帧 1 的 y 同为 176.094 或 117.070，高亮偏差不足 0.02 CSS 像素。原生窗口另验。"
    },
    {
      "id": "RD09",
      "status": "assigned",
      "at": "2026-12-23 01:04",
      "owner": "RedHarbor",
      "thread": "fx-reading-20261223-a",
      "mailId": 985,
      "note": "RD05 已过。接本机 8B，复核授权、取消、会话隔离和旧代次迟到回应。",
      "ackAt": "2026-12-23 01:05:07",
      "replyId": 986
    },
    {
      "id": "IN01",
      "status": "assigned",
      "at": "2026-12-23 01:04",
      "owner": "Codex",
      "note": "两份样书，检查原生 WebView2 内两档缩放下的指向、滚动、换页和换书。"
    },
    {
      "id": "IN01",
      "owner": "Codex",
      "at": "2026-12-23 01:07",
      "ref": "0faa818b",
      "recording": "reading-04-in01.mp4",
      "status": "submitted",
      "note": "隔离发布布局，WebView2 920×718，150% 系统缩放。程序送入两份自制 PDF 与选区，原生窗口连续录制。",
      "evidence": "样书 RD01 与未参与开发的《春日借阅指南》。对照 Win32 客户区原点和选区行框。"
    },
    {
      "id": "IN01",
      "owner": "Codex",
      "at": "2026-12-23 01:07",
      "ref": "0faa818b",
      "recording": "reading-04-in01.mp4",
      "status": "accepted",
      "reviewer": "Codex",
      "note": "两份文档实际渲染比例 0.978 和 0.800。滚走与换页均释放，回来恢复同一行。换书已清旧目标。此关仅验证原生窗口的定位，非原生键鼠。",
      "evidence": "实测物理原点 (820,405)。指向中心最大偏差 0.51 物理像素，高亮偏差不超过 0.01 CSS 像素。每份仅一次提问。前次误取消见 #977。"
    },
    {
      "id": "RD10",
      "status": "assigned",
      "at": "2026-12-23 01:07",
      "owner": "GreenCastle",
      "thread": "fx-reading-20261223-b",
      "mailId": 987,
      "note": "先做可撤销的空间目标适配，不直接控制姿态。",
      "ackAt": "2026-12-23 01:09:24",
      "replyId": 991
    },
    {
      "id": "RD12",
      "status": "assigned",
      "at": "2026-12-23 01:07",
      "owner": "GreenCastle",
      "thread": "fx-reading-20261223-b",
      "mailId": 987,
      "note": "排在 RD10 独立交回之后，编制未见样书与错行、重排及迟到反例。",
      "ackAt": "2026-12-23 01:09:24",
      "replyId": 991
    },
    {
      "id": "RD09",
      "owner": "RedHarbor",
      "status": "submitted",
      "ref": "e65b20eb",
      "at": "2026-12-23 01:08",
      "mailId": 988,
      "note": "提交本机会话授权与取消适配层。",
      "evidence": "transport/index.test.cjs"
    },
    {
      "id": "RD09",
      "owner": "RedHarbor",
      "status": "returned",
      "ref": "e65b20eb",
      "at": "2026-12-23 01:08",
      "mailId": 989,
      "reviewer": "Codex",
      "note": "授权回调中关闭会话仍请求一次。回调误返回拒绝的 Promise 时进程退出。替身返回错位引文也被放行。请阻断关闭后的新请求，并核验拒绝与引文边界。",
      "evidence": "组件 9/9。独立 Node 严格模式反例和测试输入见 #989。"
    },
    {
      "id": "RD09",
      "status": "assigned",
      "owner": "RedHarbor",
      "at": "2026-12-23 01:10",
      "mailId": 992,
      "replyId": 993,
      "ackAt": "2026-12-23 01:10:34",
      "thread": "fx-reading-20261223-a",
      "note": "仅返工 #989。重入关闭、异步拒绝和原文复核三项独立回归。"
    },
    {
      "id": "RD09",
      "owner": "RedHarbor",
      "at": "2026-12-23 01:12",
      "status": "submitted",
      "mailId": 994,
      "ref": "19f13112",
      "note": "加固回调期间关闭、异常 Promise、选段引文与输入校验。",
      "evidence": "transport/strict-process-regression.cjs"
    },
    {
      "id": "RD09",
      "owner": "RedHarbor",
      "at": "2026-12-23 01:12",
      "status": "accepted",
      "reviewer": "Codex",
      "ref": "19f13112",
      "note": "授权或代次查询期间关闭，模型调用次数均为零。错误引文被拦截，两种异步拒绝均没有导致进程退出。",
      "evidence": "12/12，另用独立 Node 严格模式重放 #989，旧版退出 1，修订版正常退出。"
    },
    {
      "id": "IN02",
      "owner": "Codex",
      "status": "assigned",
      "at": "2026-12-23 01:12",
      "note": "隔离宿主接 RD09，先验证失联再试 8B，单列生产 Bridge 尚未接入的范围。"
    },
    {
      "id": "RD10",
      "status": "submitted",
      "owner": "GreenCastle",
      "at": "2026-12-23 01:12",
      "ref": "976d4ab2",
      "mailId": 996,
      "evidence": "目标适配器、C# 契约用例和目录元数据。",
      "note": "待独立复核撤销、坏框与乱序。"
    },
    {
      "id": "RD10",
      "status": "returned",
      "owner": "GreenCastle",
      "at": "2026-12-23 01:14",
      "ref": "976d4ab2",
      "mailId": 997,
      "reviewer": "Codex",
      "evidence": "C# 独立编译的原 8 项通过。另加两个输入均复现失败，未做 Unity 验收。",
      "note": "带坏框的隐藏帧 3 留住旧目标，迟到帧 2 还能恢复。映射时撤权后仍返回成功。"
    },
    {
      "id": "RD12",
      "status": "submitted",
      "owner": "GreenCastle",
      "at": "2026-12-23 01:15",
      "ref": "5da3133a",
      "mailId": 998,
      "evidence": "独立样书生成器、反例判定与浏览器用例。",
      "note": "等待独立验证和负对照。"
    },
    {
      "id": "RD12",
      "status": "returned",
      "owner": "GreenCastle",
      "at": "2026-12-23 01:17",
      "ref": "5da3133a",
      "mailId": 1000,
      "reviewer": "Codex",
      "evidence": "只跑独立判据的三组输入。中心命中通过，纵偏 40 被拒，横偏 500 仍通过。未运行会清理既有配置的整套脚本。",
      "note": "修正双轴容差，缩小测试服务器文件范围，临时配置只清理本次新建目录。"
    },
    {
      "id": "IN02",
      "status": "submitted",
      "owner": "Codex",
      "at": "2026-12-23 01:23",
      "ref": "6a39e5c1",
      "evidence": "原生 WebView2、隔离本机传输、Qwen3 8B。两份自制 PDF、模拟失联、停讲及重问。",
      "note": "核对结论能否直接看见，核实只有已验证引用的回答会显示。"
    },
    {
      "id": "IN02",
      "status": "accepted",
      "reviewer": "Codex",
      "owner": "Codex",
      "at": "2026-12-23 01:23",
      "ref": "6a39e5c1",
      "recording": "reading-04-direct.mp4、reading-04-resume.mp4、reading-04-lost.mp4",
      "evidence": "首屏能看清阈值结论，借书数量不能推断借期。2.998 秒停讲、2.999 秒收到取消，3.897 秒重问、4.683 秒返回。模拟失联可退出。迟到和故障另做受控回归。",
      "note": "仅通过隔离共读的选段、回答、停讲与失败退出。泛问仍易复述。未接生产 Bridge，未验玩家键鼠、Unity 或日用版。"
    },
    {
      "id": "RD10",
      "owner": "GreenCastle",
      "status": "assigned",
      "at": "2026-12-23 01:27",
      "mailId": 1001,
      "thread": "fx-reading-20261223-b",
      "ackAt": "2026-12-23 01:28",
      "replyId": 1002,
      "note": "先修 #997。核对隐藏坏框后的迟到帧和映射期间撤权。已确认接单，等新提交。"
    },
    {
      "id": "RD12",
      "owner": "GreenCastle",
      "status": "assigned",
      "at": "2026-12-23 01:27",
      "mailId": 1001,
      "thread": "fx-reading-20261223-b",
      "ackAt": "2026-12-23 01:28",
      "replyId": 1002,
      "note": "排在 RD10 交回后。复核 #1000 横向错位、非有限值、测试服务范围和旧配置保护。尚未交回。"
    },
    {
      "id": "RD10",
      "status": "submitted",
      "owner": "GreenCastle",
      "at": "2026-12-23 01:30",
      "ref": "f7bdc3aa",
      "mailId": 1003,
      "note": "重排隐藏帧处理，重新核验映射期间的授权与宿主状态。",
      "evidence": "20261223-rd10-rework/verify，补丁 01:30:08。"
    },
    {
      "id": "RD12",
      "status": "submitted",
      "owner": "GreenCastle",
      "at": "2026-12-23 01:32",
      "ref": "95f50e33",
      "mailId": 1004,
      "note": "补充横向和非有限值校验，限制测试服务文件范围和临时配置清理。",
      "evidence": "20261223-rd12-rework/out，补丁 01:32:11。"
    },
    {
      "id": "RD10",
      "status": "accepted",
      "owner": "GreenCastle",
      "at": "2026-12-23 01:34",
      "ref": "f7bdc3aa",
      "reviewer": "Codex",
      "note": "隐藏坏框的第 3 帧清除旧目标，第 2 帧迟到被拒。映射时撤权后返回失败。",
      "evidence": "01:33:59 重新从 Git 提取并独立编译 C#，简化向量类型，11 项用例和两个原始反例均通过。未验 Unity。"
    },
    {
      "id": "RD12",
      "status": "accepted",
      "owner": "GreenCastle",
      "at": "2026-12-23 01:34",
      "ref": "95f50e33",
      "reviewer": "Codex",
      "note": "同一行横偏 500、纵偏 40 和非有限值均拦截。无关文件与非本机 Host 被拒，已有配置标记仍在。",
      "evidence": "01:33:54 在当前联调版复跑 Node 与无头 Edge 场景 9/9。隔离副本只调整根目录定位，另测中心命中与四个反例。"
    },
    {
      "id": "RD11",
      "status": "assigned",
      "owner": "GreenCastle",
      "at": "2026-12-23 01:34",
      "mailId": 1005,
      "thread": "fx-reading-20261223-b",
      "note": "接入可撤销阅读意图。换行、左右互换、手忙与叫停均需复测。最终由 Codex 在隔离 Player 隐藏讲解与所有定位提示后盲辨原句。",
      "ackAt": "2026-12-23 01:34",
      "replyId": 1006
    },
    {
      "id": "RD11",
      "owner": "GreenCastle",
      "status": "submitted",
      "at": "2026-12-23 01:38",
      "mailId": 1007,
      "ref": "87470c88",
      "evidence": "提交 01:37:47，含 RD10、RD12。独立 C# 复跑 5 项通过。",
      "note": "左右、邻行、手部占用与交权。等待复核跨帧失效。"
    },
    {
      "id": "RD11",
      "owner": "GreenCastle",
      "status": "returned",
      "at": "2026-12-23 01:40",
      "ref": "87470c88",
      "reviewer": "Codex",
      "note": "另测旧帧换控制代次、换空间、清除后提交，均能恢复旧目标。由 Codex 在联调分支直接修复。",
      "evidence": "01:40:31 三个反例均返回 True。"
    },
    {
      "id": "RD11",
      "owner": "GreenCastle",
      "status": "submitted",
      "at": "2026-12-23 01:42",
      "ref": "61d4dabb",
      "note": "保留 GreenCastle 原交付，Codex 补上计划与提交两次有效性检查。",
      "evidence": "01:40:48 从修订源码重编，三项额外反例全为 False，原 5 项通过。"
    },
    {
      "id": "RD11",
      "owner": "GreenCastle",
      "status": "accepted",
      "at": "2026-12-23 01:42",
      "ref": "61d4dabb",
      "reviewer": "Codex",
      "note": "仅通过意图契约。能否看懂哪一句由 IN03 单独评审。",
      "evidence": "独立复编与控制权回归通过，主工程 Quick 编译成功。未等同于 Unity 测试或实机表现。"
    },
    {
      "id": "IN03",
      "owner": "Codex",
      "status": "assigned",
      "at": "2026-12-23 01:42",
      "note": "接入真实桌宠尺寸和原生窗口。静音、隐藏选区与指向提示后辨认目标句。"
    }
  ]
}
~~~
