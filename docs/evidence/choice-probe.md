# R07 后续方向实验 · 改变结果会改变下一步吗

2026-12-24 01:16:47，离线模拟，非 Player 实录。直接调用 12 月 23 日 20:52:17 b5 的 Assembly-CSharp.dll，SHA256 为 FC906E4E63524E4D3411BBC5E6B32DC51266D38A5FEC138B81FE559982EFD9F3。未改运行时代码或自启。

[实验源码](../../scripts/daily/ChoiceProbe.cs) · [逐条件 CSV](file:///E:/FuXuanLab/scratch/20261224-choice-probe/trace.csv)（临时证据 12 月 31 日到期）

## 控制与口径

四个可见表面，布局由种子决定，昼夜和初始疲劳分层。同一布局内完全相同的第一分钟，随后对第一次重新看清且已解决的目标做干预。时间步长 0.25 秒，每次 7200 步，前 48 个种子作探索，后 48 个新种子仅复核 1、2、8、16。共 1296 次，每次 30 分钟模拟时间。注视由理想眼头输入产生，经过实际 Receipt。身体固定稳定站立，未运行坐姿、行走、渲染、独立休息注意层或语言模型。所有组打开 RestAttentionOwnsChanges。没有设置下一目标。

trace 记录决策步=目标，-1 表示无目标。at 是首次干预步，anchor 是原目标，linked 是事先按种子从其他已解决目标里选出的一个。比较 at 起首个切换至非负目标的编号，允许先停下再选回原目标。30 秒内复查定义为 0 < verifiedAt - at < 120。未干预组和遮挡组的缺失值为 -1。

## 结果

- 1 对 2，原目标读数由 0 变 1，相对不变组，96 组下一目标均相同，当前目标剩余停留时间的配对差中位数增加 2.25 秒。前三次选择有 6 组发生分歧。
- 4、5 同时开放一个新位置，无论旧读数是否变化，探索组 48 次都先选新位置。6 给原物件重开问题，48 次重新解决，下一目标均未改变。3 全遮后 48 次均未新增观察目标。此结论仅限 RoomBalance。
- 8 对 16，原物变化时另一处熟悉表面也变化，强度均为 0.35。只改线索指数衰减时间常数（1 秒和 12 秒），均在确认或 30 秒后清零。30 秒内确认另一处的次数，探索组 14/48 到 47/48，复核组 11/48 到 45/48。下一目标改变分别为 26 和 29 组。种子 49 第 414 步干预，确认延迟从 53 秒到 2.75 秒。
- 7–10 是不同强度短线索，11–14 是原处线索，15–18 是慢衰减，19–22 是限时不衰减，强度依次为 0.15、0.35、0.65、1。最高档属压力测试。0 是撤去后续读数的诊断组。

## 结论边界

1 秒是合成对照，并非对真实渲染器峰值持续时间的测量。慢衰减增加累计刺激，可能连无关变化也追。不能据此认定存在自主兴趣、用户可读的表演，或应把参数统一改成 12 秒。下一步在隔离 Player 中对照短刺激、等强度无关干扰和与原动作有关的结果。按目标记录待确认变化，目标消失或用户撤销应作废，必须经真实观察才结算。看是否在完成手头事务后选择性回看，同时检查抢占和重复。

## 重跑

在主仓 PowerShell 中，将输出目录换成带有效 MANIFEST 的新 scratch，保留原证据。脚本仅用引擎自带编译器及 Mono。

```powershell
$m='E:\FuXuanLab\scratch\20261223-r07-seat\b5\DesktopPet_Data\Managed'
$ed='D:\Unity\editor\2022.3.62t7\Editor\Data'
$env:MONO_PATH=$m
$d=$env:FX_PROBE_SCRATCH
if (!$d -or !(Test-Path "$d/MANIFEST.json") -or (Test-Path "$d/trace.csv")) {throw 'Use a fresh scratch'}
& "$ed\NetCoreRuntime\dotnet.exe" "$ed\DotNetSdkRoslyn\csc.dll" /nologo /noconfig /nostdlib /optimize+ "/out:$d\probe.exe" "/r:$m\mscorlib.dll" "/r:$m\System.dll" "/r:$m\System.Core.dll" "/r:$m\UnityEngine.CoreModule.dll" "/r:$m\netstandard.dll" "/r:$m\Assembly-CSharp.dll" scripts/daily/ChoiceProbe.cs
if ($LASTEXITCODE) { throw 'Compilation failed' }
& "$ed\MonoBleedingEdge\bin\mono.exe" "$d\probe.exe" | Set-Content "$d/trace.csv" -Encoding UTF8
```
