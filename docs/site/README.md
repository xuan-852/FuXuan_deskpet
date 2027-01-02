# 单一前端观看网站规范（`docs/site/dist`）

> **强制规约（2026-12-23 起生效）**：本机**只允许存在一个**统一前端观看网站入口：
> - 研发总览入口：[`dist/index.html`](dist/index.html)（`D:\Unity\projects\Desktop_per_pro\docs\site\dist\index.html`）
> - 对外分发手册：[`dist/manual.html`](dist/manual.html)（自动剥离研发页、纪要与内部链接）
>
> 任何分支、任何 Agent 新增的独立 HTML 页面（含 FX Journey 研发纪要、验收板、决策专题页、日常实机对照页）**不得再另起独立观看网站**，最终必须收敛进本站点，经 `build.py` 统一索引后在「纪要」(`#journal`) 中同站浏览。

---

## 在本机重建站点

切到目标提交后，在仓库根目录运行 `python -B docs/site/build.py --mode all`。首页和手册都是本机构建产物，不提交到 Git。请保留上述入口位置，避免浏览器把相遇册当作新站点。发布清单变更后重建两页。

首页和整合进度的日用编号取自[发布清单](../../scripts/governance/release.json)。这里显示仓库基线。核对正在运行的程序时用 `python -B scripts/governance/next.py status`。片单、纪念册与历史记录保留拍摄或验证时的版本。

研发站引用本机素材。克隆仓库可重建页面，完整回看仍需对应素材。下文按文件名标注的历史研究记录和专项复算脚本随研究分支保留，不参与日用构建。个人记录只保存在原浏览器中。

站点测试先构建两页。将 TEMP、TMP 设到本次受管临时目录，再运行 `python -B -m unittest discover -s docs/site -p "test_*.py"`。在具备实录素材和 Playwright 的本机用环境变量 `FUXUAN_ATLAS_BROWSER=1` 开启离线 Edge 回归。录像分析测试另需 OpenCV、NumPy 和 imageio-ffmpeg。

## R47 纪念册与池畔（2027-01-01）

在[研发站](dist/index.html)使用「纪念册」，或点池畔的「能告诉我，你的名字吗？」进入[相遇册](dist/index.html#album:personal)扉页。点「打开相遇册」后才读取记录。称呼、纪念和回访由本人填写，保存在当前浏览器的本站本地存储中，不读取桌宠忆境和工作记录，不上传。共用同一台电脑、同一份浏览器资料的人都可以在这里翻阅和修改同一本册子，记录不按账号或项目分开。清理站点数据、移动站点或换浏览器前先备份，妥善保管明文备份。

开始「纯净录屏」时，当前标签页先合上相遇册，移除正文、目录、编辑框和残留提示。录屏期间从链接或浏览器历史进入相遇册只会看到封面。退出录屏后仍需手动打开。离开相遇册、刷新或其他标签页更新这本册子也会合上书页，未提交的草稿不会保存。公开演示时建议使用独立浏览器资料，录屏模式只保护启用它的页面。

[研发生涯](dist/index.html#album:development)的七章来自 `data/album47.json`，按事件串起研发过程，部分章节可跳到原实录。相遇册和研发册的代码在 `src/album47.js` 和 `src/album47.css`，仅开发版加载。[演进星图](dist/index.html#tree)保留版本和能力关系。[桌面试玩](dist/index.html#play)优先展示桌面体验，互动星盘留在页内折叠项。掬水成星使用 `src/pond47.js`，支持拖动进度、往返和低动效。

本轮构建 `python -B docs/site/build.py --mode dev`。将临时目录指向受管 scratch，设置 `FUXUAN_ATLAS_BROWSER=1` 后，从仓库根目录运行 `python -B -m unittest docs.site.test_atlas docs.site.test_firststar docs.site.test_workshop`，50 项通过。Edge 使用独立离线环境与假名验证空册、回访、录屏切换、历史回退、迟到的备份导入、失效链接和跨标签页变动。池畔往返、星河、实录跳转和桌面试玩已在研发站检查。手机尺寸为浏览器模拟，未在手机硬件上验证。分发手册不含两本纪念册和本地记录。

## R46 内页与实录（2027-01-01）

保留池畔首页和星河过场。实录、工坊和资料的插画下方直接显示正文，顶栏「直达」可切换栏目。

- [实录](dist/index.html#first-star:review) 从 `data/first_star.json` 的 `review.spotlight` 选片。聚光、让位、绕看、静立来自同一版隔离实录。历史链接、双路对照与搜索继续可用。首页日用编号由构建脚本从发布清单读取。
- [工坊](dist/index.html#workshop) 可在 37 个任务中按状态、方向和关键词筛选。这里展示研发任务。本机个人工作委托从桌宠 F2 的「任务进度」进入。
- [书阁](dist/index.html#library) 支持搜索正文，按回车跳到首个命中页并高亮。窄屏按单页阅读。[纪要](dist/index.html#journal) 筛选时同步更新预览。
- 本机素材保留在 `E:\FuXuanLab\scratch\20270101-R46-reels\`，清单到期日为 2027-06-30。维护人 BlueLake 在到期前核对引用，继续引用时续期或迁入长期存储。构建产物引用原文件，不复制视频。
- 研发版构建和 78 项站点测试完成，74 通过、4 跳过。Edge 在 1440 和 390 像素宽度验证五个入口、四条片段播放、任务筛选和正文跳页高亮。

## 研发首页 · 第一颗星

[池畔](dist/index.html#home)以 `atlas-pond-hd.png` 作为封面和序片首尾的共同原画。量子与存护纹样只放在池畔标题区。点「掬水成星」看七秒序片，进入[项目星河](dist/index.html#first-star:sky)。在星河点「落星归水」或顶部「池畔」播放四秒返程。空格暂停或继续，Esc 跳到目的地。浏览器后退和顶部「星河」走短转场。系统减少动态效果时默认直达，仍可主动重看。

[实录](dist/index.html#first-star:review)、[工坊](dist/index.html#workshop)和[资料](dist/index.html#library)各有一页插画。点亮掌中亭、星盘或光蝶可重看线条动画。向下滚动或点标题下的入口看原有内容。具体的录像、专题、书目和纪要链接直接打开对应内容。纯净录屏隐藏封面文字，Esc 恢复。网站插画和短片属于美术演出，隔离庭院与桌宠实际表现以实录为准。

[现在的她](dist/index.html#first-star:sky:now)取自同一份整合记录。点[自我](dist/index.html#first-star:sky:self)或[世界](dist/index.html#first-star:sky:world)，再选「展开手记」查看关联的专题和录像。[data/atlas.json](data/atlas.json) 控制主星位置、场次归属和首页首推片。编辑 [data/first_star.json](data/first_star.json) 的 `review.program` 或演进树后运行 `python -B docs/site/build.py --mode dev`。每条连线最多六个装饰光点，手记保留全部条目。主星由人复核，手记数量不参与六幕验收。

两条转场位于 `E:\FuXuanLab\scratch\20261229-H44-show\`，清单保留至 2027-02-28。`final-pond-pearl.mp4` 与 `final-sky-return.mp4` 均为 2560×1440、48 fps 的静音 H.264，分别为 336 帧与 192 帧。以 1672×941 插画和 1254×1254 指尖透明图合成，水珠、涟漪、星光按输出尺寸绘制。没有继续使用 720p 表演片源。影片不可用时直接打开目的页。

用 Edge、Playwright 和 imageio-ffmpeg 运行 `python -B docs/site/render_atlas.py --output 新片路径`，返程追加 `--back`。输出须为带清单的受管目录下的新 MP4。同步 `data/atlas.json` 的 `film` 和 `returnFilm` 后重建研发入口。设置 `FUXUAN_ATLAS_BROWSER=1` 后运行 `python -B -m unittest discover -s docs/site -p "test_*.py"` 可包含本机 Edge 播放与导航检查。静态画面从 `assets/` 加载，勿单独移动 index.html。分发手册不加载研发数据与本机转场。

[池畔的午后 · H43](dist/index.html#first-star:review:h43-c-visit)从 C 组的来访开始。可以直接打开[独处](dist/index.html#first-star:review:h43-c-quiet)，在同一秒切换 [A · M18](dist/index.html#first-star:review:h43-a-quiet)、[B · 灵魂](dist/index.html#first-star:review:h43-b-quiet)与 C · 协作。展开「这一刻」可对照灵魂层意图、动作提案、庭院活动、视线目标和手部控制。A 组的意图仅旁观，手部目标本身不证明实际接触。只比较隔离庭院，日用仍是 R31。

H43 六条原片保存在 `E:\FuXuanLab\scratch\20261229-H43-show`，清单保留至 2027-02-28。重新核对时，在仓库根目录运行 `python -B docs/site/h43_review.py E:/FuXuanLab/scratch/20261229-H43-show --check`。导入新批次须先由 `scripts/test/h43_review.py` 核验并归档，再去掉 `--check` 更新站点数据，最后重建研发页。导入器核对原片与记录的 SHA-256、连续 9,000 个采样点、情境和决策拍数，仅在站点中保留状态变化点。切换对齐录像时钟，动作和构图可能不同。同秒读数与 H39 复核（研究记录 `h43-resident.md`）记录本次结果及比较边界。

[池畔的午后 · H42](dist/index.html#first-star:review:resident-afternoon)与[独处对照](dist/index.html#first-star:review:resident-quiet)共用同一个 150 秒播放时钟。暂停后切换可对照同一秒。两条都是 1080p 静音原片，保存在 `E:\FuXuanLab\scratch\20261229-H42-show`，清单保留至 2027-02-28。日用仍为 R31，隔离验证范围详见H42 整合记录（研究记录 `h42-resident.md`）。

[池畔的午后](dist/index.html#first-star:review:pond-afternoon)是 H41 的 M17 隔离实录，1080p、150 秒、静音原速。两次呼唤标记均提前两秒。外界输入、实测回执、安静对照和局限见摄制记录（研究记录 `h41-afternoon.md`）。

[应声回眸](dist/index.html#first-star:review:turn-e)展示 H40 的两版 E 近景。[M17](dist/index.html#first-star:review:turn-m17) 和 [V1](dist/index.html#first-star:review:turn-v1) 各有 B、C、E 的同秒原片与双画面，另有[手臂限制对照](dist/index.html#first-star:review:turn-arm)。E 由人工设计的表演控制驱动。隔离开关、同源回放和观测边界见 H40 记录（研究记录 `h40-turn.md`）。

[听见你时](dist/index.html#first-star:review:rhythm-call)与[光蝶三次转向](dist/index.html#first-star:review:rhythm-flight)从同一份隔离程序录制，比较 H36 和 H37 的眼、头、胸和双手协调。另有[雨中回望](dist/index.html#first-star:review:rhythm-rain)。日用仍是 R31。见测量方法与边界（研究记录 `h37-rhythm.md`）。

[蝶落掌心](dist/index.html#first-star:review:visitor-days)记录光蝶、呼唤和阵雨交替时的连续表演。[托掌对照](dist/index.html#first-star:review:visitor-pair)把身体控制和过往经验分别开关。H36 为隔离实机，日用仍是 R31。见测量方法与边界（研究记录 `h36-feedback.md`）。

[雨里叫她](dist/index.html#first-star:review:rain-call)保留连续全景、单独录制的实机近景和同场对照。[斜雨复测](dist/index.html#first-star:review:rain-loop)比较打开与关闭身体反馈的差别，另收录迈步后呼唤和晴天阵风。H35 为隔离实机，日用仍是 R31。见测量方法与边界（研究记录 `h35-feedback.md`）。

[云台上的日常](dist/index.html#first-star:review:garden-days)把散步、看光蝶、风中收袖、避雨途中被叫住剪成 34 秒，另附五个场景的全程原片。[池边视线对照](dist/index.html#first-star:review:look-ahead)可按同一秒切换左关右开和两个全景。H34 仍在隔离庭院，日用启动为 R31。见实录方法与限制（研究记录 `h34-daily.md`）。

[听见你以后](dist/index.html#first-star:review:gesture-pair)、[三种呼唤](dist/index.html#first-star:review:gesture-calls)和[水边的一分钟](dist/index.html#first-star:review:settle-pair)来自同一份 H33 隔离庭院。双栏左关右开，三栏的亮灯表示真实测试输入。各组保留原速全景和旧片链接。见测量方法和限制（研究记录 `h33-acting.md`）。首轮试录和正式对照分开，未更改日用启动版。

[叫住她的那几秒](dist/index.html#first-star:review:turn-back)、[没有人叫她](dist/index.html#first-star:review:pause-pair)和[水面又动了](dist/index.html#first-star:review:water-pair)取自 H32 隔离庭院。每组片段共享本组时钟，暂停后切换可看同一秒。[JEPA 旁录](dist/index.html#first-star:review:turn-probe)点时间会暂停并显示当时的建议和实际请求。录制范围、输入和限制见核对记录（研究记录 `h32-attention.md`）。实录保留在本机的 20261228-H32 目录，没有更改日用版本或六幕验收状态。

[再看一眼](dist/index.html#first-star:review:resight)为 H31 隔离庭院原片。点「从 14 秒看」，比较第 19 秒重现、第 26 秒放松和持续低头的旧版。[并排近看](dist/index.html#first-star:review:resight-pair)将旧版放在左侧，新版放在右侧。原片同位置截取 240 × 270，放大两倍并排，保持 30 帧每秒、完整 60 秒，作为辅助对照。[留在掌心的作品](dist/index.html#first-star:review:kept)比较同版两份隔离档。两组均按秒切换，保留暂停状态。旧的[六幕试映](dist/index.html#first-star:review:film)分段录制，整合页另列开机版的验证范围。

往期实录保留 H26 [松手之后，她还在听](dist/index.html#first-star:review:response-turn)。前两段（现在版与 H25 `walk-d` 旧版）按同一秒切换，可在第 8 秒暂停对照她何时重新对准与起步；展开组内存档按钮可看极短一声、连叫两声、叶子中途消失、M4 故障保底与晚呼唤。录制条件与证据口径见 H26 联调（研究记录 `h26-garden.md`）。上一版[听见你叫她](dist/index.html#first-star:review:garden-turn)整组已标 `supplement` 收入「专题与复核」，原组 11 个链接地址与 `src` 均未变；其录制条件见 H25 联调（研究记录 `h25-garden.md`）。[池边的落叶](dist/index.html#first-star:review:terrace-leaf)和H24 联调（研究记录 `h24-terrace.md`）保留供回看。隔离实录不自动更改六幕验收。

[春节主线](dist/index.html#first-star)以[指星问忆](dist/index.html#first-star:story:recall)为起点，六段体验均可单独链接。另有[整合顺序](dist/index.html#first-star:plan)、[架构调整](dist/index.html#first-star:design)、[协作分工](dist/index.html#first-star:team)。分工是建议，页面不领取任务。工坊保留原任务记录与实验回放，演进包含观星台，资料包含格物志、研发纪要和实证对照。旧地址仍可打开。

更新 [data/first_star.json](data/first_star.json) 后重建研发版。用 `asOf` 标明核对日期，`current` 对应 `phases` 中的阶段编号。每幕的 `proof` 从空对象开始，按顺序填入可复查的 `commit`（已合入整合分支的提交）、`native`（原生实机操作记录）和 `recording`（同一版本的原速可录制证据），每项为非空字符串。构建检查顺序与缺项，实际内容由复核人确认。若新版本回退，撤掉失效项及后续记录。首页与演进星图共用这份快照，不按工坊通过数换算完成率。

“整合顺序”页的可选 `integration` 快照按能力区分日用底座、整合提交、隔离实测和历史保全。`caption` 写核对时间与提交，`rows` 每行依次写能力、所在版本、已核实的进展、仍需验证的内容。改动运行代码或补录后重新核对，沿用原来的六幕 `proof` 计算可录制进度。

有双路录像时，[早间复盘](dist/index.html#first-star:review)收录主线与洞天，[六幕验收](dist/index.html#first-star:story)保留。复盘从 `first_star.json` 的可选 `review.tracks` 读取 A、B 两路。每路首项为本机原速 MP4，其余可放对照视频或图片。路径相对 `E:\FuXuanLab\scratch`，包含受管目录名。可用 `marks` 列出秒数和提示，`poster` 指向本次实录截图。请同时写明输入方式、实测结果、局限、版本与到期时间。录屏和研究结果不会自动计入六幕验收。移除 `review` 后首页恢复到六幕体验。分发版不加载这份记录。

复盘可以用 `review.feature` 指定优先观看的一路（`A` 或 `B`）。数据仍按 A、B 排列。设有封面的影片可点画面或用键盘开始播放，浏览器支持时也可把整幅画面和对照滑块一起全屏查看。需要留存的旧片段或图片可设 `archive: true` 收入下方的「版本、复现与往期实录」。每路第一项仍应是当前实录。

同一比例的两张图片可在后一张用 `compareWith` 引用本路前一张的 `label`，在复盘页拖动分界线或按方向键比较。每路标签须唯一。两图宽高比不一致时单独查看原图。机位不同时标明为构图对照，量动作变化须用同一机位。确认属于同一次经历要核对角色、事件和回执，外观相似不能证明身份。

离线回归用 `python -B -m unittest docs.site.test_firststar docs.site.test_workshop`。在临时目录中生成两版做隔离检查，不改正式站点或任务账本。

<!-- screening:start -->
### 第一颗星 · 本轮试映

[云上居 · 夏日听雨](dist/index.html#first-star:review:rain-arrival)保留在往期片单中，另有[雨停归院](dist/index.html#first-star:review:rain-return)作为对照。两段均为隔离窗口录像，避雨目标与运镜由测试指定。独立运行方法及观察范围（研究记录 `h23-rain.md`）。

[旧版云亭](dist/index.html#first-star:review:sky-dusk)切换正午、雨天、暮色时沿用原片的播放秒数和播放或暂停状态，只方便对照同机位光色，不保证人物动作同步。[雨中星光](dist/index.html#first-star:review:day-rain)和[42 秒全景](dist/index.html#first-star:review:day-body)各自从头播放。天色来自隔离播放器的模拟输入，掌星为匿名回放，未接个人存档。

研发站 `#first-star` 的片单由 `data/first_star.json` 中的 `review.program` 排序。第一组的第一条是默认影片，每组须给出所属场次、验证方式、结论、限制与实证来源。首条用外部封面，所有影片和静帧继续引用受管目录的原文件。`#first-star:review:<slug>` 能定位单片，旧版双路实录仍可回看。片单不会为任何场次补齐验收证据。

使用 `python -B docs/site/build.py --mode dev` 更新研发站。分发手册不带本机录像。加片后检查路由唯一性、键盘启动、时间点、后退及手机宽度，复核自动发现的文件是否仍有效。不要通过脚本选中「四封回信」的任何候选。

`scripts/test/first_star_noon.py --pair <take目录> --output <受管目录/未用文件名>` 按原速保留整段初见和重启后的整段掌心。先由 `first_star_name_verify.py` 核对原始采样。剪辑再交叉检查角色、代次、存档、进程链、无笔迹、指偏、指中、打断、再问、释放及源片长度，记下输入与成片 SHA-256。依赖 Windows 字体、Python 3 和 imageio-ffmpeg。独立场景用 `--chapters` 指向受管 JSON 清单，成片显式标明分段。输出无声 MP4、封面与时间表，均不进 Git。

同一场首句的双路录像使用 `--reply <meeting目录>`。它检查提问未带称呼、一次本机生成、原文和显示均含称呼、两个来源哈希、帧数与前后校时，按两端测得的平均时差对齐。若两次校时相差超过一帧便拒绝生成。保留完整窗口时长，人物部分只截同时段。画面采样仍可能有缺口，不能据此推断逐帧响应延迟。

六幕片与同档片的证据口径见同一份存档的两次相见（研究记录 `first-star-noon.md`）。研发站默认打开六幕试映。`#first-star:review:pair` 为两份独立存档并排，`#first-star:review:live` 和 `#first-star:review:live-name` 各自记录一份存档的重启问答。主片单常显，专题与往期复核分别折叠。重建时保留旧片地址。变更素材须复查启播、跳转、实际片长和停止后的观察段。

[同场联调](dist/index.html#first-star:review:join4)默认打开 074f811f 人物原片。[同版窗口](dist/index.html#first-star:review:join4-chat)晚约 1.05 秒，按每秒 30 帧取整，偏移 32 帧。[修正前人物](dist/index.html#first-star:review:handoff)和[修正前窗口](dist/index.html#first-star:review:handoff-chat)相差 35 帧。各组在重叠时段可切换同一时刻，跨组仅对照相对播放进度。仍有掉帧、转头偏快。测试宿主触发选星和停止，未进入云亭，不改变六幕验收记录。
<!-- screening:end -->

### 四封回信 · 离线盲读

在本机直接打开[四封回信](dist/index.html#first-star:letters)。并排阅读或展开通读，选择一封后可以改选。点击「揭晓对照」才读取实验条件和原答。盲码和顺序在封装时随机确定，刷新不会重排。选择用当前历史条目里的随机凭据恢复，新窗口不保证延续。人评仅指读者的选择。自动检查只定位可能相关的原句，需对照材料判断信息保留、遗漏和误报。

私有附件由本机受管实验目录提供，计划保留至 2027-03-01。构建只收录阅读器，不读取附件。沙箱中的 SVG 只传递编码数据，阅读器以纯文本显示。附件到期后会提示无法取信。分发手册不含入口或阅读器。

把临时目录指向有清单的测试 scratch 后运行 `python -B -m unittest docs.site.test_letters`。浏览器检查使用 Playwright、本机 Edge 或 Chromium 和合成附件，覆盖选信、改选、刷新、揭晓和文本隔离。请勿用真实回信做投票测试。

### 沙发上的三个人 · 本机动作对照

[打开动作对照](dist/index.html#first-star:observe)。「实录」页的「实机复盘」旁可进入。静音视频保留原片全部 5,228 个画面时间戳。可暂停、按帧前后走、选倍速或循环当前片段。选「小个子」再点「闭眼」，能在 91.647 秒看到两次均匀抽样之间漏掉的眨眼。选「银发 · 手」可核对伸手后保持指向的时间。曲线来自手选固定框内的相邻帧灰度差，会受遮挡、光影和压缩影响。没有骨架估计，也没有自动跨镜追踪。

2026-12-27 的离线快照在 [data/observation.json](data/observation.json)。全片 36 组共 216 张抽样由 Qwen3.5 4B Q4 描述。三段各取 8 帧，另存两版全景回答、三个角色的局部回答及四个区域的相邻帧回答。共 63 份有效正文，去重后涉及原片 289 个时点。Qwen3-VL 4B 达到输出上限仍无正文。提示词、失败记录说明和计数口径在页末。复核文字和时间按钮在 [src/observation.js](src/observation.js)，由 Codex 看帧后单独编写。18 项复核只评这三组全景盲看，不对全片判分，不计入六幕验收。

#### CPU 逐帧追踪

第二轮默认显示银发手部轨迹。点「动作时间线」的色带跳到对应状态，点「眨眼候选」查看闭眼与重开。斜纹代表未知。「旧版复核」保留第一轮的固定框和原始回答。覆盖层可以关掉。首帧人工指定手背、袖口、可见的邻机上沿、眼睛和花饰。指尖朝向、接触力或指尖操作没有可靠的三维证据。匹配分数只反映局部跟踪质量。

[测量脚本](track_sofa.py) 在 `5a9225db` 冻结参数。主段在 89.836 秒测得银发手部离开起始区，90.125 秒靠近左侧电脑上沿，90.289 秒起连续保持 118 帧，覆盖至切镜。橙发可见手背最大偏移 1 像素。画面右眼在 91.647–91.811 秒间有 4 帧闭眼候选，前 3 帧有双眼证据。第二段检测到离开和返回，未误报保持。其闭眼后紧邻帧未知，漏掉 1 次完整眨眼。第三段检出一次单眼候选，前景遮挡另一眼，无可用邻机上沿。三段共 320 帧，橙发 5 帧未知，没有真伸手正例可估计召回率。CPU 单次实测解码 2.045 秒，跟踪 2.091 秒。

复算用 OpenCV 4.12 headless、NumPy、imageio-ffmpeg，运行 `python -B docs/site/track_sofa.py $source $evidence`。输入原始录屏和新的受管目录。脚本只读首帧选点、镜头范围、帧时间和图像，不读旧动作答案。产出 `sofa_cpu.json`，站内数据的 `cpu` 字段为本次实测快照。`sofa-first-0.jpg` 到 `sofa-first-2.jpg` 是首帧对照，随无声视频原位引用。回归另加 `docs.site.test_sofa`。

#### 眨眼复核与遮挡

第二、三段默认打开眼部连拍。主镜头可点「小个子」或「眨眼复核」。每格按画面左右显示两眼状态，点图定位原片。两版共用首帧的 8、8、6 个参照点，其中每段眼部各有 2 个眼位、1 个花饰。复核版只处理原有观测，不补帧、不增加手选点或动作提示，首版的未知与失败记录保留。

[复核算法](blink_check.py) 以同一规则检查每只眼的连续闭合和前后睁开。仅在另一眼可见且已睁开、紧接着能确认双眼都睁开时，接受一边至多一帧且不超过 60 毫秒的过渡未知。第二段首版漏掉一次完整眨眼，原因是 109.050 秒画面右眼的虹膜匹配仅 2 个像素，低于首帧 36 个像素的 30%。该帧右眼仍未知，109.091 秒确认双眼均睁开。主段只有右眼能确认前后，3 帧双眼同闭，银发保持 118 帧不变。前两段按定位到双眼同闭事件计，首版命中 1、漏 1、多报 0，复核版命中 2、漏 0、多报 0。不能据此估计全片准确率。

规则提交 `349da02a` 后检查第三段。两版都只有右眼开合证据，遮挡侧未知，双眼动作无法判分。[复算与遮挡检查](blink_proof.py) 从第二帧起分别遮住画面左眼、右眼、双眼或花饰，第一种只剩右眼证据，后三种均无事件。首版与复核版均未把这些遮挡多报成双眼动作。

复算用 `python -B docs/site/blink_proof.py $source $evidence`，源片与上节相同，使用另一个已登记的空证据目录。解码重测若与旧版轨迹不一致则停止。输出 `blink-proof.json`（站内 `blink` 字段）和三张从原片自动取样的 `blink-proof-N.png`，按原位引用。回归测试另加 `docs.site.test_blink_check`。

原始响应、输入拼图和无声转码留在 `E:\FuXuanLab\scratch\20261227-video-observe\`，清理期限延至 2027-02-05。到期后站内仍可读文本和曲线。构建不读原片、不运行推理，分发版不加载快照。仅做离线观察，未训练、未接入桌宠。

复算使用同一原片和新的受管证据目录。安装有 Pillow、NumPy、imageio-ffmpeg 的 Python 可运行 [observe_video.py](observe_video.py)。令 `$source` 指向原片，`$evidence` 指向已有 MANIFEST.json 的空证据目录。先用 imageio-ffmpeg 附带的 FFmpeg 生成无声副本。下列命令会串行请求本机 Ollama，请与其他显卡任务错开。每批保留原始回答，不覆盖同名回答。重新推理的文字可能不同，更新站点快照前须重新核对页面复核文字。

```powershell
$ff = python -B -c "import imageio_ffmpeg as f; print(f.get_ffmpeg_exe())"
& $ff -nostdin -n -i $source -map 0:v:0 -an -fps_mode passthrough -enc_time_base:v demux -video_track_timescale 90000 -c:v libx264 -pix_fmt yuv420p -preset veryfast -threads 6 -crf 17 -g 24 -movflags +faststart "$evidence/observe.mp4"
if ($LASTEXITCODE -ne 0) { throw "转码失败" }
foreach ($stage in 'blind','scan','direct','measure','detail','peaks','export') {
    python -B docs/site/observe_video.py $source $evidence $stage
    if ($LASTEXITCODE -ne 0) { throw "中止于 $stage" }
}
```

输出为证据目录的 `observation.json`。离线回归运行 `python -B -m unittest docs.site.test_observation docs.site.test_firststar docs.site.test_workshop`，临时目录指向受管 scratch。站内播放按浏览器验证，未对 Unity 或原生宿主作验收。

### 身体表现 · 同一次回望

[打开原版与修正版](dist/index.html#first-star:body)。先看 3.40 秒的停留，再跳到 4.83 秒的回望。拖动骨架下方的时间轴可逐帧比较参考、小脑、原版与修正版。打断片单独标出 M4 接管和 M17 恢复。录像来自 2026-12-27 的隔离 Windows Player，角色图层静音原速，统一提交后读回。自制参照只覆盖站立时的上身表演和水平视线，未计入六幕验收。

研发版读取 [data/body.json](data/body.json)、[src/body.js](src/body.js) 和 [src/body.css](src/body.css)。媒体和轨迹位于 `E:\FuXuanLab\scratch\20261227-star-body\`，登记保留至 2027-03-31。构建不读视频，分发版不引入该模块。复算、版本与取样限制见 `git show research/first-star-body:docs/evidence/first-star-body.md`。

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
     研发站的「架构调整」和「远景」可直达[四层总设计](dist/index.html#workshop:design)，查看世界、灵魂、身体、能力的职责与联调提案。研究证据快照由 `src/workshop.js` 的 `design()` 维护，独立于任务计数，实验结果变化时应同步更新日期与证据链接。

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

### H19 · 符玄与云海初灯

[实时壁纸评审](dist/index.html#workshop:h19)提供 H18 与 H19 的 61 秒同屏、新版原片、小红车试映画面及离线循环。文件引用本机受管试用目录。安装与核验记录（研究记录 `h19-wallpaper.md`）说明实时端、离线播放和试用期。

### H18 · 云海初灯

[打开壁纸试映](dist/index.html#workshop:h18)。人物实机、纯景循环、初版取景和宽屏实机共用一个播放器。可叠加模拟图标、任务栏和文稿窗口，均不访问当前桌面。只有纯景片循环。文件仍在受管试用目录中，过期后可查核验记录（研究记录 `h18-wallpaper.md`）。本页不更改系统壁纸。

### H17 · 同一座洞天，两段经历

[打开 H17 对照](dist/index.html#workshop:h17)。首组为预先指定的半小时离线实验。可切换同经历、打乱配对、减少结果反馈和原位对照。用「结果改变选材」查看保留现场、只撤去最近参考的当步变化。插画按记录演示，未接入日用角色。24 组主检验未通过稳定习惯门槛，另见复算结果和追加诊断（研究记录 `h17-life.md`）。

### H16 · 我与世界

[照影台](dist/index.html#workshop:h16)使用本地合成光迹。默认五盏与微风，点「到下个新问题」再拿掉一条发现，可以比较同一画面下的不同选择。另选「旧影重播」，比较常规试探与变向复核，再用「完全模仿」检查不可辨别的情形。离开本页清空实验，不读取真实桌面或日用存档。验收数据、结论边界及复算方法见实验记录（研究记录 `h16-agency.md`）。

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

