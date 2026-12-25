# R07 · 小型预测器跨环境对照

12 月 24 日 01:25:57 先在统一工坊约定判断方式。主结果 01:27:25，补充检查 01:27:55，同种子重跑 01:28:23，两个汇总 JSON 分别逐字节一致。结论只覆盖候选复查，不证明意图生成、长期兴趣、身体表现或真人体验。

[场景与训练](../../scripts/daily/choice_transfer.py) · [b5 调度](../../scripts/daily/ChoiceTransfer.cs) · [结果](file:///E:/FuXuanLab/scratch/20261224-transfer/results.json) · [分层复核](file:///E:/FuXuanLab/scratch/20261224-transfer/check.json)

四组共用 12 月 23 日 20:52:17 的 b5 程序集，SHA256 为 FC906E4E63524E4D3411BBC5E6B32DC51266D38A5FEC138B81FE559982EFD9F3。离线调用 RoomBalance。每组同布局、疲劳、昼夜、30 秒预热和理想注视。释放控制后 5 秒内，首个目标在释放时仍有变化算命中，无选择也算漏。若所有变化均失效，任何选择计误追，包括基线原本会做的观察。没有模拟她忙碌时的实际行动或前景窗口，历史是外部生成的。这里的变化能否持续只是复查价值的一种代理。

- A 只送当下的脉冲。B 按物件保留强度，12 秒指数衰减。C、D 均能使用来源、时间、幅度、同一位置前 12 次确认结果。C 依相似度加权并平滑，D 用 9 输入、16 隐层、1 输出的 177 参数网络。二者概率达到 0.5 才额外给选择器提示，统一乘 0.91。B 至 D 的提示随后按同一速度衰减。没有直接指定目标。
- 用 8000 个合成场景共 32000 个候选训练，测试种子独立。测试历史是新环境内的既往样本，模型不更新。候选无物件名、坐标、序号或环境标签。新布局从 4 处增至 7 处，长延迟由 0–9 秒变 10–20 秒，反转组将幅度与持续时间的相关性反转。独立留出均由同一模拟器生成。固定 1 个训练种子，只估场景不确定度。
- 预定扩大门槛为三种留出各净胜至少 5 个百分点、配对 95% 区间下界大于 0、误追增幅各不超过 2 点。未通过。下表均为百分数，区间按 3000 次场景配对重采样计算。

| 条件 | 有效场景 / 总数 | A | B | C | D | D 减 C 的区间（百分点） | 全无效时 C / D 选择次数 |
|---|---:|---:|---:|---:|---:|---:|---:|
| 同分布 |923/1000|14.4|73.7|75.2|87.9|10.4 至 15.1|40 / 43，共 77|
| 新布局 |982/1000|24.3|70.5|78.3|88.4|7.6 至 12.5|14 / 16，共 18|
| 长延迟 |463/1000|7.3|41.5|68.7|25.9|−47.7 至 −37.8|385 / 118，共 537|
| 反转 |928/1000|14.8|42.5|76.8|76.4|−3.4 至 2.6|39 / 48，共 72|

补充诊断不替换主判据。长延迟下若强制选择最高分，有效场景的 C / D 为 75.8% / 77.1%，接入选择器后放弃选择为 4.8% / 60.0%。概率、阈值与选择器联合作用值得分开验证。反转后强制排序为 84.8% / 81.9%。因新布局只有 18 个全无效样本，冻结模型后另取每类 500 个全无效和 500 个有效场景。全无效时四类 C / D 误追依次为 62% / 59%、70% / 70.6%、75% / 23.8%、60% / 73%。两种方案均不宜直接触发身体动作。

下一步先用相同追看预算比较排序，并在真实书阁校验观察回执、物件消失和用户抢占。规则作可解释基线，模型暂不升级。

## 复跑

Windows PowerShell 在主仓运行，需 NumPy，使用新的已登记 scratch，含 MANIFEST。b5 和原始输出均有保留期限。复跑需同哈希程序集。

```powershell
$d=$env:FX_PROBE_SCRATCH
if (!$d -or !(Test-Path "$d/MANIFEST.json") -or (Test-Path "$d/probe.exe")) {throw 'Use a fresh scratch'}
$m='E:\FuXuanLab\scratch\20261223-r07-seat\b5\DesktopPet_Data\Managed';$ed='D:\Unity\editor\2022.3.62t7\Editor\Data';$mono="$ed\MonoBleedingEdge\bin\mono.exe";$env:MONO_PATH=$m; $env:TEMP=$env:TMP=$d;
$ErrorActionPreference='Stop';$env:DOTNET_CLI_HOME=$d; & "$ed\NetCoreRuntime\dotnet.exe" "$ed\DotNetSdkRoslyn\csc.dll" /nologo /noconfig /nostdlib /optimize+ "/out:$d\probe.exe" "/r:$m\mscorlib.dll" "/r:$m\System.dll" "/r:$m\System.Core.dll" "/r:$m\UnityEngine.CoreModule.dll" "/r:$m\netstandard.dll" "/r:$m\Assembly-CSharp.dll" scripts/daily/ChoiceTransfer.cs; if($LASTEXITCODE){throw "compile"}
$env:OPENBLAS_NUM_THREADS=1;python -B scripts/daily/choice_transfer.py $d $mono "$d/probe.exe"
```
