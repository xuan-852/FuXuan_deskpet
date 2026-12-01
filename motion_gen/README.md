# N1 训练数据准备

现有的 `fuxuan_m4.npz` 和 `fuxuan_cfm_v0` 用于复现早期实验。新训练从通过数据检查的真实 BVH 片段构建数据包。工具需要 Python、NumPy 和通过 M4.1 生成的本地符玄骨架 `tools/motion_pipeline/config/fuxuan_rig.json`。

## 小样复现

从 [100STYLE 官方数据页](https://www.ianxmason.com/100style/) 下载 `Neutral_ID.bvh`、`Neutral_FW.bvh`、`ArmsBySide_ID.bvh`、`ArmsBySide_FW.bvh` 到 `tools/motion_pipeline/raw_bvh/100style-pilot/`。清单也保留了各文件的下载地址、SHA-256 与署名。原始数据遵循 CC BY 4.0，署名为 The 100STYLE Dataset - Ian Mason。

```powershell
python -B motion_gen/prepare_training_data.py --manifest motion_gen/config/100style_pilot.json --output motion_gen/data/fuxuan_n1_pilot.npz
```

这套清单用于验证数据管线。它覆盖四段真实待机和步行，按原始采集组划分训练和验证，尚缺正式数据集所需的转向、起步、停步和独立留出测试组。

## 接收 Gemini 的批次

- 用小样清单格式记录真实片段。每段的路径相对于清单，`trim_start` / `trim_end` 为从 0 开始且包含两端的源帧编号。截自同一个原始 take 的所有片段共享 `group_id`。片名不同但文件哈希相同也只能出现在同一个划分。
- 每个骨架类型指定一段训练组内的真实静置作为站姿校准。支持 `100style` 与 `bandai` 的厘米制骨骼命名。授权不同的原始数据分别建包。
- `intent` 为审阅后确定的平面速度和偏航速度指令，格式为 `[vx, vz, yaw_rate]`，单位是米每秒和弧度每秒。待机与停步的指令为零。每帧观测速度使用后向差分。规划器从当前观测和指令出发，预测 0.2、0.4、0.6 秒处的 `[x, z, sin(yaw), cos(yaw)]`。
- 每个片段重采样到 30 Hz，保留连续帧、人体局部旋转、骨盆、根速度和双脚触地信号。短于一个完整训练窗口、脚踝角跳变超出清单阈值、缺少待机样本或来源元数据不全都会报出具体片段。归一化统计来自训练组。
- `train.py` 使用训练组的窗口，条件读取历史最后观察帧。模型输入通道数从数据包读取。旧的无版本 NPZ 不能用于新训练。

同名 JSON 旁车保存来源、帧范围、关节连续性指标和规划参数。原始 BVH、派生 NPZ 和权重都留在本地。
