# M4.1 本地动作管线

需要 Python 3.10+、NumPy、团结引擎 2022.3.62t7 和项目中的官方符玄 Humanoid Prefab。

```powershell
python -m pip install -r tools/motion_pipeline/requirements.txt
.\tools\motion_pipeline\run.ps1 -UnityExe 'D:\Unity\editor\2022.3.62t7\Editor\Tuanjie.exe'
```

脚本默认从固定的上游 Git 提交下载四段 BVH，并按标准化为 LF 的文件内容校验 SHA-256。已有数据副本可传 `-DatasetRoot <克隆目录>`，也可加 `-UseStagedOnly` 读取已经暂存的 BVH。单独补齐源文件可运行 `python tools/motion_pipeline/scripts/fetch_samples.py --download`。

| 位置 | 产物 |
|---|---|
| `raw_bvh/` | 固定版本的 BVH 输入 |
| `processed_npz/` | 四段 60 fps 特征和来源、帧范围、哈希清单 `manifest.json` |
| `exported_anim/` | 四份逐帧 JSON 和 Unity 导出的四个 `.anim` |
| `Assets/MotionPipeline/M4/MotionClips/` | Unity 中同批导出的切片，更新时保留资源 GUID |
| `Build/M41RetargetVerifyV2/` | 播放四段切片的独立验证程序 |

## 样本来源

Bandai Namco Research 数据集中没有独立的 Idle 标签。待机用 `dataset-1_bow_masculinity_001` 第 57–69 帧，选取鞠躬已经结束、双手下垂并平视的站立部分。慢走用 `dataset-2_walk_feminine_004` 第 86–153 帧，选取直线行走中脊柱直立、步伐与摆臂克制的一段，以源速的 0.78 倍播放。左右转沿用各自的行走转身原片。仓库记录选样和校验配置，原始素材与派生切片保存于本地供非商业验证。[官方仓库及许可](https://github.com/BandaiNamcoResearchInc/Bandai-Namco-Research-Motiondataset#license)

## 骨架与输出

- 全部数据按 `1/60` 秒采样，采用 Unity 左手坐标，Y 朝上、正面为 +Z。头部使用静止站姿基准下的源骨旋转差，经坐标基变换传递到符玄绑定姿态。脊柱和颈部分别保留目标角色的站姿和源动作的躯干变化。
- 骨盆相对站姿基准的高度和源平面位移按目标腿长与源腿长的比值缩放。离线解算从该骨盆位置定位脚掌，维持支撑脚贴地所需的关节伸展。脚接触由源脚踝、脚尖速度和离地高度判定。支撑校正前的平面轨迹单独保存在 `root_source_translation`，`leg_scale` 和 `source_hip_height` 用于追溯缩放。
- 上臂、前臂和手腕分别用绑定姿态的解剖轴补偿。手指使用符玄左右掌面和指节局部轴生成微曲手型。导出白名单包含 21 根身体骨骼与 30 根手指骨骼，Unity 逐条按 `CharacterRigProfile` 验证绑定路径。衣发继续由项目的二级物理驱动。
- `local_quaternions` 按 `human_names` 排列，采用 xyzw。6D 表示由旋转矩阵的前两列拼接。待机与慢走循环，转身单次。Unity 切片的高度基准为 Feet。慢走和两段转身可放入 `WalkLoopClip`、`TurnLeftClip` 和 `TurnRightClip`，待机供独立预览。
- `run.ps1` 在忽略提交的生成目录临时装载离线 Editor 桥接与近景相机，生成独立播放器后移除临时脚本。验证场景在构建后恢复为原有相机。

## 验证

```powershell
$env:PYTHONPATH = (Resolve-Path 'tools/motion_pipeline/scripts').Path
python -m unittest discover -s tools/motion_pipeline/tests -v
python tools/motion_pipeline/scripts/validate.py
```

运行独立播放器时，`-m41capture <目录>` 导出实机画面，`-m41view front` 显示正面头、肩臂与手，`-m41view side` 显示侧面全身和地面，`-m41view hands` 近看手型。姿态验收以正面和侧面实际播放为准。
