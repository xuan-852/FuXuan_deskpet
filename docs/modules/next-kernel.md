# Next 独立组件内核

## 作用

P0 固定 R51 基线并界定复用边界。P1 验证脱离 Unity 后的装配、调度、时效、运行报告及替换成本。入口见 [操作说明](../../FuXuanNext/README.md)、[实际 RMCS 对照](../../FuXuanNext/architecture/p0.md)、[盘点清单](../../FuXuanNext/architecture/inventory.md)和[验收记录](../../FuXuanNext/architecture/verification.md)。[P2](../../FuXuanNext/architecture/p2.md)迁移 R51 八项活动估价与选择器，使用合成闭环和既有隔离记录验证。正式配置见[日用装配](component-runtime.md)，接线和权威来源见[组件职责表](../generated/next-components.md)。

## 接入整机与隔离验证

[开发与核验](../governance/next-development.md)区分不依赖 Unity 的离线检查和本地发布所需的完整证据。`NEXT_PORTABLE` 以本次打包源文件再次分族编译，隔离编译通过后才合成单 DLL。`Tests` 同时验证独立程序集与日用配置的决策。

[九阶段与真实对照](../../FuXuanNext/architecture/host.md)记录完整入口、同拍旁观和逐帧查询。Unity 清单选 executor.phased，Next.Runtime.PhaseExecutor 负责具名类型接线和多时钟执行，ResidentController 为各角色创建独立的决策图。运行时不引用角色和引擎。M17 运动模型及表现后端复用原实现。工作区优先，身体最终写入仍经 BodyPoseCommit。以实际提交后的观测判断是否兑现，撤权和重建必须终止旧票。诊断只旁观，不提升权限。

## 架构

- `Runtime` 管理导出、组图、端口、时钟、生命周期、隔离和宿主提交。`Contracts` 只声明领域值。两者分别编译，只依赖框架。各 `Components/<族>` 单独编译，引用这两层。`Cli` 通过构建时生成的名录载入组件，只引用运行时。
- [组图](../../FuXuanNext/Runtime/AssemblyPlan.cs)先汇总导出与端口，再匹配通道或显式来源，拒绝缺必需、重复来源、重复端口、坏类型、当拍环与缺种子的反馈环。实例名只给独立节点稳定排序。显式重映射优先，报告保留声明通道、实际通道与来源。
- [端口](../../FuXuanNext/Runtime/Component.cs)只接受 unmanaged 值。构造时声明，Tick 内读写。单输出单拍最多写一次，组件正常返回后才发布。显式采样时间须单调递增且不能超前。年龄按全局拍数计算，等于 maxAge 仍有效。值为零也是合法观测，缺测须用可用性表达。
- [执行器](../../FuXuanNext/Runtime/RuntimeGraph.cs)从第 0 拍开始，按整数周期分频。上一拍值在每拍开始前冻结，慢源可在有效期内复用。必需口缺失或过期就跳过该消费者，可选口交给组件决定。首拍反馈需允许缺失或具有另一路有效初值。
- 首次 Step 顺序 Start，结束或异常逆序 Stop。Start 失败的实例也必须能清理部分资源。未配置故障域的节点抛错时停图，已提交的内部状态不回滚，故障拍禁止回放。具名故障域按下述 P3.5 规则处理。组图、运行、检查和销毁使用同一线程。

## P2 活动与查询

- 用 `Collect<TRequest, TResult>` 收集同一组静态函数，组件构造时声明，消费者按自己的时钟调用。候选只读值，不直接写消费者端口。组件名录不需要版本分支。诊断中 `QueryOnly` 的执行次数为实际调用次数。
- `requireSource: true` 与 `optional: true` 可共用。前者要求接线，后者允许首拍没有历史值。回执校验必须保留两类来源，并把观测与核准结果封成同一份 ActivityFrame。
- `-AuditR51` 单独编译原选择器做源码对照。`-ActivityTrace` 只接受隔离测试目录内指定的活动轨迹。回放历史输入不会执行新模拟呈现链，二者验收范围见 [P2 对照说明](../../FuXuanNext/architecture/p2.md)。

## P3 桌面观测与工作区

- [桌面](../../FuXuanNext/Profiles/desktop.yaml)与[匿名矩形](../../FuXuanNext/Profiles/geometry.yaml)共享工作区、注意力、活动投影和 P2 选择器。替换采样来源保留强类型通道。接入几何适配器时只允许一个 `/source/desktop` 发布者。
- `ObservationKey` 绑定角色、种子、控制代次和时间。来源须接线，断流时要撤回旧目标。移动建议、接收回执和实测站稳分别验证。仅上一拍有权且已呈现的同票反馈可用于维持私人行程或扣除注视冷却。
- 见 [P3 验证](../../FuXuanNext/architecture/p3.md)。`-AuditR51` 包含输入节奏与工作区的旧源码对照。`-WithBodyTrace` 配合 `-ActivityTrace` 额外比对五个原始测量可重建的字段。完整活动输入与手势呈现仍需实机证据。

## P3.5 故障与提交

- [新清单](../../FuXuanNext/Profiles/guarded.yaml)保留原工作区和活动决策。来源给 `BodyFacts`，传感器输出 `MeasuredBody`。坐标转换显式区分格子、归一化位置、像素、米和角度。更新契约后重新编译组件。
- 可选的 `domain` 将共同失效的节点分组。查询提供者跟随调用者，耗时算在调用方。`budget_us` 只在 Tick 返回后检查。慢任务用 `SlowJob`，明确身份、时限、样本年龄、权限丢失和替换条件。
- 只有宿主持有适配器。`Propose` 在整拍结束后才能提交。`Dispatched` 只提供上一拍成功接收的提案。行为完成还需要独立测量。用未绑定、未执行、假回执、撤权和组件失效做负对照。见[验证与限制](../../FuXuanNext/architecture/p35.md)。

## 迭代

先写上游提供什么、谁唯一消费或有权发命令、有效期、缺测和撤回的后果。新算法独立导出，保留旧版本，换清单验证。保持 Runtime 无角色、场景、业务 ID、Unity、旧宿主和服务依赖。禁止从旁观者绕过端口发指令或用静态可变对象共享跨角色状态。源码新增后重新构建。接口变化时加上失败案例和对照。

用独立脚本 `FuXuanNext/build.ps1 -OutputRoot <任务目录> -Verify -AuditR51`，检查实际来源和成功读取、请求和反馈、断流与恢复。更新 R51 对照前先解释基线改变的原因。同步修改受影响的文档。

## 注意

合成值和隔离记录回放都不能证明实机已应用。调度器不负责桌面捕获、授权、存储、网络、逐帧骨骼和回退入口。当前无进程间通信或不可信插件隔离。后台任务不能访问端口和宿主。旧版整机 YAML 和新内核格式独立。禁止把编译探针生成的 DLL 当成已迁移组件或放进日用目录。隔离整机之外的发布、安装、换日用和真实服务接入按[项目硬约束](../governance/AGENT_CONSTRAINTS.md)分别核验。
