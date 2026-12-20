# 符玄 3D 生理启发式控制架构

2026-12-05。3D 自治、感知、身体与手部训练的长期开发决策。现状以提交 `cf98d8c` 为核对基线，上位长期愿景见[具身桌面生命体长期愿景](2026-12-10-embodied-physical-life-vision.md)（含 500 Hz 物理小脑、机械做功体力/挫败稳态与昼采夜固演进），验收口径沿用[六大系统北极星](2026-12-02-six-systems-northstar-and-acceptance.md)与[统一生命控制闭环](../guides/approved/unified-life-control-loop.md)。本文明确[具身自治设计](2026-12-03-embodied-perception-autonomy-and-tri-tier-convergence.md)和[招牌动作语汇讨论稿](2026-12-03-fuxuan-signature-vocabulary-and-v3-architecture.md)的长期实现分工。已有姿态源和手型层可用作迁移期回退与对照。

## 1. 目标与职责分工

符玄在无人操作时也能持续自己的活动。同一处境允许安静等待、改变坐姿、伸手、走动或观察等多种合理反应。她的选择来自当前身体、环境、近期行为和性格。符玄的仪态、留拍与招牌动作通过训练样本和实机评审保留，动作的开始、途中变化和收尾同样需要自然可读。

| 生理学启发 | 符玄中的职责 |
| --- | --- |
| 感觉系统传递外界线索与各部位反馈 | 桌面感知提供前台、输入节律及授权目标。身体提供已提交姿态、速度、碰撞和支撑。每项信号应保留来源、时间和有效性。 |
| 大脑维持目的、评估情境并选择是否行动 | 主 Agent 和本地自治读取同一活动上下文，提供意图、注意力目标、态度和继续或结束活动的倾向。动作细节由小脑生成。显式呼唤和抓取保留本地快路径。 |
| 动作依靠预测与实际反馈协调 | 动作小脑读取近期全身与手部状态，预测短段联合运动，并用已提交姿态和物理结果更新下一段。转身、待机、行走、坐与起身、手势和换支撑共享此入口。 |
| 快速局部反馈参与触地、承重和滑移修正 | 物理引擎负责碰撞、重力、有效支撑和关节限位。仲裁负责控制权和打断。模型学习何时弯关节、预备接触、卸力、重新接触或收手。 |

这套分工借鉴状态估计、视觉引导手形和滑移反馈。各模块名是工程上的职责划分。研究参考见末节。

```mermaid
flowchart LR
    P["人格、记忆与当前情绪"] --> A["主 Agent / 本地自治"]
    S["桌面感知与显式用户输入"] --> A
    A --> G["注意力目标、活动意图与态度"]
    G --> R["控制权仲裁"]
    U["呼唤、抓取与取消快路径"] --> R
    R --> M["动作小脑"]
    B["第 n 帧实际姿态、速度、接触与支撑"] --> M
    E["舞台几何、局部可达面与目标有效期"] --> M
    M --> W["身体输出：重心、躯干、头、肩肘腕"]
    M --> H["手部输出：逐指姿态、预期接触与用力"]
    W --> C["统一姿态提交与物理约束"]
    H --> C
    C --> N["第 n+1 帧实际姿态、速度、接触与支撑"]
```

因果图按帧展开。第 `n+1` 帧发布的状态是后一轮的输入。沿用已有 DAG、`ControlEpoch` 与状态版本契约，明确区分提案、仲裁结果与实际提交。抓取获得控制权和脚是否离地是独立事实。渲染裁切决定可见范围，支撑由舞台几何与物理决定。

## 2. 已接入的 RTOS 四级循环

这里的 RTOS 指应用中的多时间尺度调度。下表分别记录状态的变化尺度和实际调用路径。

| 时间尺度 | 当前代码与数据流 | 开发时应保留的边界 |
| --- | --- | --- |
| 多天 · 人格基线 | `PersonalityManager.ApplyMultiDayBaselineDecay()` 在载入时按离线时间回落五维人格特质，半衰期 **5 天**。亲密度和里程碑保留，`lastBaselineDecayDate` 防止保存后重载重复衰减。`GetMotionDriveBias()` 输出专注、好奇、社交、休息倾向。 | 用于长期偏好。持续活动、当前姿态和正在承重的部位来自更快的状态。 |
| 小时 · 心情 | `MotionAgent` 调用 `EmotionState.TickDecay()`，效价、激活度、温暖度、精力按默认 **7,200 秒**半衰期回归。`BuildRtosDriveBias()` 把激活度、温暖度和精力的偏差与人格倾向汇入 `CompanionContext.MemoryBias`。 | 半衰期描述状态回落速度。心情可偏置休息和反应强度，显式交互走独立快路径。 |
| 约 4 Hz · 桌面状态消费 | Windows Player 的 `Model3DRenderer.Perception.PollDesktopPerception()` 每 **0.25 秒**打开一次消费窗口，读取 `WorldStateSnapshot`，分发快照并更新环境鼠标注视。在非隐私、非心流且打字低于门限时，光标位移或前台变化可抬升 `PerceptionStimulusPulse`。该值随帧衰减。 | **4 Hz 是消费节拍**。`DesktopPerceptionService` 后台循环末尾休眠约 125 ms，前台窗口几何和许可下的雷达采样各有约 0.5 s 的调度间隔。摄取、发布和消费需要分别测量。 |
| 每渲染帧与物理步 · 自治和姿态 | `Model3DRenderer.Update()` 调用 `UpdateCompanionAutonomy()`，`CompanionUtility` 使用当前情境和慢偏置选择活动。`SetPostureLiveBias()` 把精力、好奇与刺激脉冲送入现有栖息表现。`FixedUpdate` 推进物理与桌面动作，`BodyPoseCommit` 在帧末合并姿态层并提交。 | 身体控制和直接用户输入依赖实时姿态与接触。预测更新可以低于渲染频率，实际姿态连续性由现有提交与交接链维持。 |

代码入口：[人格](../../code/desktop_unity/Assets/Scripts/Live2DFramework/ActionAgent/PersonalityManager.cs)、[情绪](../../code/desktop_unity/Assets/Scripts/Live2DFramework/ActionAgent/EmotionState.cs)、[桌面消费](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.Perception.cs)、[自治接线](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.Perch.cs)、[帧调度](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.cs)。[RTOS 回归证据](../evidence/rtos-curation-v3-admission-20261204.md)覆盖衰减、时钟、姿态与隐私门控。Windows Player 专用的 4 Hz 消费分支仍需单独运行时取证。

### M22 首轮已验证的控制与反馈（2026-12-20）

- 地面控制。落地、暂停恢复也会调用 `DesktopPet.StartNextGroundTask`。已有地面控制者或尚在暂停时不重新抽取随机任务。松手后仅清理空闲或停留状态残余的拖动速度，保留明确的行走任务。
- 环境观察。`ScreenAttention` 提供本帧方向，`BodyPoseCommit.PoseCommitted` 后才采样。快速一瞥只要求眼睛对齐，其余还要求头部跟随。`GazeDwell` 至少收集三个有效样本、跨度至少 100 毫秒，相邻间隔和消费前末样本年龄均不超过 120 毫秒。换目标、控制代次变化或失去权限会作废，消费前复核观察授权与当前控制权。
- `UpdateCompanionAutonomy` 将一次有效停留交给 `CompanionContext`。这里的反馈只说明姿态曾对准目标。物体识别、手部接触与长时记忆仍需独立证据。研究播放器的行程重估与日用主线分开验收，见[首轮记录](../evidence/m22-integration.md)。

## 3. 传感器与反馈

| 信号 | 已有来源 | 小脑闭环仍需接入的状态 |
| --- | --- | --- |
| 桌面状态 | `WorldStateSnapshot` 记录时间戳、前台应用与可见窗口、任务栏和舞台几何、光标位置与驻留、鼠标和打字节律、剪贴板变化标记、心流、授权雷达热点与按需焦点摘要。`PerceptionStimulusPulse` 是一维唤起提示。 | 保留目标位置、方向、相对距离、强度和有效期，使模型能区分输入来源与可行姿态。单一刺激脉冲只用于调节活跃程度。 |
| 显式用户交互 | 本地呼唤、点击、抓取、松手经现有快路径和身体控制链进入。 | 结合中断前活动、实际支撑和已提交姿态，判断维持原动作、让位后接续或结束。 |
| 舞台与观察 | `DesktopGeometry` 映射屏幕、窗口和舞台，现有注意力可消费热点、分级观察和被呼唤打断。 | 在角色身后表达屏幕目标所在的空间平面。眼、头、躯干、脚根据当前朝向和支撑协调，可从余光到短暂背对仰望。全身背对观察与原活动接续仍需实机验收。 |
| 本体与真实接触 | `PoseFrame` / `BodyPoseCommit` 已能捕获和提交姿态。抓取与落地已有物理接触和交接。`PoseFrame.LeftHandSupport` / `RightHandSupport` 由现有栖息源提供几何目标，用于塑形。 | 统一发布已提交关节与根部速度、可达面、实际手脚与座面接触。手部首个切片至少读回接触位置、法线及接触起止或滑移，确实可测时再提供受力。视觉手部目标仅可用作目标，触觉观测须来自碰撞或物理约束。 |

每种输入的时钟、有效期、授权代次以及未知或缺失状态必须可区分。沿用 `WorldStateSnapshot` 的隐私封锁、心流让位和最小化原则。桌面像素按授权采样，在本地内存消费后丢弃。撤权时清除在途帧与热点并终止基于该权限的观察。开发日志与训练记录使用脱敏事件和必要的几何或动作数据，长期记忆只存适合持久化的摘要。

代码入口：[桌面快照](../../code/desktop_unity/Assets/Scripts/Core/Perception/WorldStateSnapshot.cs)、[感知线程](../../code/desktop_unity/Assets/Scripts/Core/Perception/DesktopPerceptionService.cs)、[注视与召回](../../code/desktop_unity/Assets/Scripts/Model3DRenderer.ScreenAttention.cs)、[身体姿态快照](../../code/desktop_unity/Assets/Scripts/Model3D/PoseFrame.cs)、[统一姿态提交](../../code/desktop_unity/Assets/Scripts/Model3D/BodyPoseCommit.cs)。

## 4. 全身与手在同一动作小脑内共同训练

- **共享时序主干。** 身体头和手部输出头读取同一个姿态历史、活动意图、场景几何和慢变风格。身体头输出重心、躯干、头与肩肘腕，手部头输出逐指局部运动和预期接触。首版由身体头唯一输出手腕，两头共同受腕和指尖位置、速度、接触时序与实际支撑的训练约束。允许用低维手部协同表示先学习共同屈伸，同时保留逐指调节能力。
- **反馈与实际动作一致。** 模型可预测接触和用力。运行时以实际可见姿态和物理接触作为下一段历史。头眼、表情、衣发等现有层继续按明确的所有权和顺序叠加。衣发二级物理保持在骨骼姿态生成范围之外。
- **训练数据可分阶段接入。** 复用人体预训练，用有时间对齐的全身、手指、场景几何与接触样本联合微调。缺手指或接触标签的样本给对应损失做缺失掩码。发布用数据保留来源和许可，按表演者和原始录制分组切分。在线条件只读当时能取得的信号，盲评或真值未来仅用于离线监督。
- **运行时通过现有动作入口。** 扩展版本化动作 schema 和联合输出，接入 `MotionCerebellum` → `IPoseSource` / `PoseFrame` → `BodyPoseCommit`。沿用本地异步推理、同一姿态提交与安全回退。将用户打断后的实际姿态和支撑状态作为接续种子，按活动或意图延续采样，避免每小块重抽风格。身体反馈走物理步与姿态提交时钟，呼唤和抓取由快路径处理。禁止为每个动作编写专用关键帧、硬连手型或接触脚本来代替联合学习。

**当前边界。** `motion_gen/schema.py` 的模型输出为 21 个主骨骼、骨盆位移、根速度及两脚接触，共 134 维，手的通道到腕为止。`MotionSynergyLayer` 的手型、`PerchPoseSource` 的手支撑目标以及已学习的手腕轨迹先验仍是现状。`MotionCerebellum.WritePose()` 在活跃栖息期间会由 `PerchPoseSource` 写姿态，随后才检查 `ActionChunk` 路径。后续候选必须在隔离 Player 中让联合输出真正持有目标活动的姿态来源，并检查程序化手部层是否覆盖其结果。全身与逐指联合训练、真实手部反馈和由模型决定坐姿变换均待实现。参见[动作数据契约](../../motion_gen/schema.py)、[小脑姿态入口](../../code/desktop_unity/Assets/Scripts/Model3D/MotionCerebellum.cs)与[现有手部层](../../code/desktop_unity/Assets/Scripts/Model3D/MotionSynergyLayer.cs)。

## 5. 首个垂直切片与验收

首个对照用「用手支撑在桌沿时被呼唤」。在隔离入口提供可测碰撞的支撑面，用同一上层意图组合不同起姿、左右手、桌沿高度及中断时机。应能看到手指预备、接触后身体重心调整，以及受到打断时保持支撑回眸或先卸力再回身等合理变化。记录真实接触、版本、姿态来源和打断去向，核对确实由联合模型输出。

接续验收补充无人输入的连续日常，以及同一屏幕热点在站立、坐姿和手承重状态下引出的不同观察。同一状态多轮比较动作之间的真实差异，关闭字幕观看角色表演与性格是否可读。近景查手腕、指尖、肩肘和承重，原尺寸查待机、转身、打断与恢复的连贯性。物理误差、推理延迟及测试用于定位问题，最终以真实 Player 连续录像验收。

## 参考研究

- Miall 等，人体小脑扰动实验与动作中的状态估计。[PLOS Biology](https://journals.plos.org/plosbiology/article?id=10.1371/journal.pbio.0050316)
- Davare 等，物体几何与抓握准备时的运动皮层协作。[Cortex 全文](https://pmc.ncbi.nlm.nih.gov/articles/PMC2730595/)
- Johansson 与 Westling，指端触觉和滑移对握力的快速调节。[PubMed](https://pubmed.ncbi.nlm.nih.gov/3582528/)
- Santello 等，手形的低维协同与保持个体手指差异。[Journal of Neuroscience 全文](https://pmc.ncbi.nlm.nih.gov/articles/PMC6793309/)
