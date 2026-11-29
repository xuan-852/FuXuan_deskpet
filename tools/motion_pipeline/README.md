# M4.1 本地动作管线

Python 3.10+、NumPy 和本项目使用的团结引擎 2022.3.62t7。Unity 项目需已有可加载的官方符玄 Humanoid Prefab。

```powershell
python -m pip install -r tools/motion_pipeline/requirements.txt
.\tools\motion_pipeline\run.ps1 -UnityExe 'D:\Unity\editor\2022.3.62t7\Editor\Tuanjie.exe'
```

默认从固定 Git 提交下载配置中的四段 BVH，并按原始 Git 的 LF 行尾校验 SHA-256。已有官方数据副本时，可加 `-DatasetRoot <克隆目录>`。加 `-UseStagedOnly` 可只读 `raw_bvh/` 中已校验的文件。单独验证或补齐原始数据可运行 `python tools/motion_pipeline/scripts/fetch_samples.py --download`。无需安装 Blender、训练框架或启动桌宠主程序。

| 目录 | 产物 |
|---|---|
| `raw_bvh/` | 固定版本的 BVH 输入 |
| `processed_npz/` | 60 fps 特征及记录来源、裁剪帧号、哈希、接触比例和转角的 `manifest.json` |
| `exported_anim/` | Python 至 Unity 的逐帧 JSON，以及 Unity 导出的 `.anim` |
| `Assets/MotionPipeline/M4/MotionClips/` | Unity 内可直接引用的同一批切片 |
| `Build/M41RetargetVerify/` | 播放四段切片的独立验证程序 |

数据来自 Bandai Namco Research Inc. 上游以 CC BY-NC 4.0 提供动作数据。仓库保存取样和校验配置，原始素材及派生动作保存在本地，供非商业验证。数据集没有独立 Idle 标签，本批待机取自 `call_normal_001` 的安静站立尾段。两段转身取自带走动的转身原片。[官方仓库及许可](https://github.com/BandaiNamcoResearchInc/Bandai-Namco-Research-Motiondataset#license)

## 特征和动作槽

- 时间严格按 `1/60` 秒采样。转换采用 Unity 左手坐标，Y 朝上、正面 +Z，根平移和速度以米和米每秒记录，偏航和角速度以弧度和弧度每秒记录。角速度与根平面轨迹独立于人体局部姿态。根轨迹按连续支撑脚校正水平滑动，原始平移另存为 `root_source_translation`。慢走采用配置中的 0.72 倍源速后重采样，其他样本沿用源速。
- `local_quaternions` 按 `human_names` 排列，四元数顺序为 xyzw。`local_rotations_6d` 由旋转矩阵前两列拼接。左右脚的接触是布尔标签，脚踝与脚尖使用同一地面估计和各自的速度。导出用目标骨架重新计算鞋跟与鞋尖的贴地偏移。
- `.anim` 只含官方 `CharacterRigProfile` 所解析的身体骨骼；Unity 导入时逐条核对语义角色与变换路径。根平面运动另存，骨盆保留竖直校正。待机和慢走循环，转身单次。Unity 高度设置使用 Feet。
- 三段走位切片对应 `LocomotionProfile` 的 `WalkLoopClip`、`TurnLeftClip`、`TurnRightClip`。`Idle` 切片供独立预览和后续动作系统使用，当前 Profile 没有待机槽。批导入复用已有 asset 的 GUID，验证程序只引用隔离场景内的产物。

## 原提交审查

| 问题 | 修正 |
|---|---|
| 把目标角色的正面判成 −Z，并把偏航弧度传入 Unity 欧拉角接口 | 固定重力方向并转换左右手坐标，播放器转成度，同时展示左右转向 |
| 以世界关节角外推骨架，每只脚用自己的最低高度做地面基准 | 局部变换插值后执行 FK，按关节方向适配目标比例，左右脚共用地面，转到目标骨架后校正鞋底 |
| 为闭合步态复制第一帧的根位移，新导入会删除旧资产 | 仅闭合身体姿态，保留累计位移，更新动画时保留 GUID |
| 用关键词猜测衣发骨骼，人物背对镜头且缺少地面参照 | 使用 Humanoid 角色和完整路径的白名单，独立播放器增加带尺度的地面并启用项目衣发物理 |

```powershell
$env:PYTHONPATH = (Resolve-Path 'tools/motion_pipeline/scripts').Path
python -m unittest discover -s tools/motion_pipeline/tests -v
python tools/motion_pipeline/scripts/validate.py
```
