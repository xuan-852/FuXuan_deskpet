# 三维动作标定与 V3 数据准入

日期：2026-12-04。这里维护机械完整性、盲评、镜像和训练准入的可复跑入口。所有原始素材、图片、NPZ 和投票位于本地忽略目录，代码不会把骨架初筛等同于符玄实模验收。

`curated_v1/candidate_manifest.json` 的 `accepted` 是机械筛选状态。历史 `pilot_batch_01` 和 `expressive_batch_02` 的 110 行是独立截取的 BVH 窗口，不能用 `403 - 110` 计算未评数量。先按源文件 SHA-256 和精确帧区间审计：

```powershell
python -B motion_gen/curation/audit_candidate_coverage.py --batches logs/motion_curation/pilot_batch_01 logs/motion_curation/expressive_batch_02 --output logs/build/goal_audit/coverage.json
```

`exact_previewed` 与 `exact_three_judge_reviewed` 分开统计。部分区间重叠只计入 `partial_overlap_only`，不会继承整条动作的视觉结论。

从现有数据构建独立预览批次：

```powershell
python -B motion_gen/curation/build_expansion_batch.py --include-candidates --max-extra 100 --out logs/motion_curation/expansion_330
python -B motion_gen/curation/build_expansion_batch.py --raw-accad --max-extra 40 --out logs/motion_curation/expansion_330_accad_raw
```

第一条对 accepted 候选走官方骨架的物理重定向，并从 V2 配对的数据与来源报告补切表达/坐立窗口。原 `curated_v1` 是 23 骨骼源格式，不能通过别名替换成 21 骨骼目标格式。第二条验证本地 ACCAD ZIP 及切片内容的 SHA-256，保留 Male1=train、Male2=validation、Female1=test。所有输出检查完整 21 骨骼的单帧跳变（上限 45°）、有限数值、旋转基和接触范围；失败片段写入 `integrity_report.json`。

每条动作分别输出 `sheets/` 的六个时间点和 `views/` 的同一中间姿态六视角，两张 PNG 都逐格检查非空。源哈希与起止帧缓存于 `bindings/`，切片更换后重新渲染。渲染仍是骨架预览，不能证明衣袖不穿模或手指形状正确。

盲评入口默认从用户配置的 `vlm-judges.json` 读凭据，不打印或复制密钥：

```powershell
python -B motion_gen/curation/run_vlm_judges.py logs/motion_curation/expansion_330 --models gemini-2.5-flash glm-5.3-flash deepseek-v4.1-flash-1017 hy4 --workers 4
python -B motion_gen/curation/aggregate_votes.py logs/motion_curation/expansion_330 --judges gemini-2.5-flash glm-5.3-flash deepseek-v4.1-flash-1017 hy4
```

2026-12-04 服务目录中 `gemini-flash` 已返回 404，应使用探测通过的实际模型 ID。HY4 使用 `hy4`、关闭思考输出并给 4096 token 预算；只接受最终 `content` 中的 JSON，不把 `reasoning_content` 当答案。分数必须为请求的 1–5 尺度。遇到 HTTP 400/401/402/403/404/429 时停止该通道本轮的排队，保留错误并继续下一路；其他错误有限重试。新批次投票缓存绑定两张图的字节哈希。

聚合要求至少三个独立裁判，有四路文件时至少三票同语义簇；任一明确拒绝或伪影均剔除。缺票条目仍保留在分母与淘汰原因统计中，重复裁判或同一裁判的重复条目会报错。结果是 `skeleton_screened`，后续还需符玄实模连续渲染复筛。

镜像和最终准入入口：

```powershell
python -B motion_gen/curation/build_v3_admission.py logs/motion_curation/expansion_330 --out logs/motion_curation/expansion_330/admission
```

镜像在官方绑定姿态下反射世界变形、交换左右骨骼并重新局部化，避免左右手臂绑定轴不对称导致错误。根侧向速度、偏航速度和足接触一起镜像。原始和镜像保留同一 source hash、表演者分组及 split，不增加独立 take 数。

没有实模复筛时输出明确标记为 `provisional`。`--character-review` 接收独立复筛 JSON，格式为 `{"clips":[{"clip_id":"...","passed":true,"source_sha256":"...","normalized_npz_sha256":"..."}]}`。证据必须绑定原始切片与规范 NPZ；`__mirror` 需要自己的实模证据，不能继承原动作的视觉结论。`admission.json` 分开报告骨架初筛、镜像样本、可发布独立片段和实模通过数量；只有可发布独立动作不少于 40、实模通过表达增强样本不少于 160，且 train/validation/test 都存在时，`ready_for_v3_training` 才为 true。

### 站姿与表达动作的实模复筛

`prepare_staystill.py` 可从已有 StayStill 来源清单重算一批独立候选。它按发布记录核对数据压缩包，在原始来源哈希与许可校验通过后，使用同一表演者的待机片段校准。它保留原始帧区间、演员分组、官方数据分区和归属信息。 [StayStill 数据集发布记录](https://zenodo.org/records/18741736)

```powershell
python -B motion_gen/curation/prepare_staystill.py logs/motion_curation/staystill_batch_04 --out logs/motion_curation/staystill-expressive --preserve-elbow-flexion
```

在表达重定向模式中，上臂受袖片间距修正时带动前臂，保留原始屈肘角度。前臂和手腕沿关节链传递转轴，避免经过正前方时突然翻滚。输出仍过完整骨骼的 45° 单帧跳变校验，并标为待复筛。原有走位库继续使用默认重定向模式。

```powershell
python -B motion_gen/curation/prepare_character_review.py logs/motion_curation/staystill-expressive/provenance.json --clip b04_072 --clip b04_047 --out logs/motion_curation/character_review --stride 2
$env:FU_XUAN_MESH_REVIEW = (Resolve-Path 'logs/motion_curation/character_review').Path
$env:FU_XUAN_CHECK_SLEEVES = '0'
# 使用本机团结 Editor，以两个逻辑核运行以下参数。
# -batchmode -quit -projectPath code/desktop_unity -executeMethod StayStillMeshReview.Render
```

准备脚本核对原文件和切片区间，将源文件、规范 NPZ 和渲染输入的 SHA-256 写入 `review-inputs.json`。编辑器独立实例化官方模型，按 30Hz 提交人体姿态，经现有袖根补偿后推进衣发二级物理，再逐帧烘焙蒙皮。输出固定正面与左右斜侧图。上例每两帧导出一张，播放时按 15fps；衣发仍以 30Hz 连续推进。该入口用于站姿和表达动作证据，完整桌宠走位、渲染和动态交互需在 Player 复核。

将 `FU_XUAN_CHECK_SLEEVES` 设为 `1` 并以 `-nographics` 重跑相同输入，可导出采样帧的 `sleeve-crossings.csv` 与 `sleeve-contact-points.csv`。后者记录每个材质内部去重后，每条袖片边与衣身的首个交点、材质对及模型局部坐标。两轮分别写出 `joints-render.csv` 与 `joints-contacts.csv`，供核对渲染与接触采样用了同一帧关节姿态。肩口搭接、袖片与下裙交叉需要对照各自位置和连续画面判读。工具只产出证据，复筛裁决仍由独立评审填写。

相关验证：

```powershell
$env:PYTHONPATH = "$PWD/motion_gen/.venv/site-packages"
python -B -m unittest discover -s motion_gen/tests
```

此环境的 GPU 与 ONNX 依赖位于上述 `site-packages`；失效的旧虚拟环境启动器不能作为缺少 GPU 的证据。阶段一运行时回归、数据产量与 V3 的真实遗留项见仓库 `docs/evidence/rtos-curation-v3-admission-20261204.md`。
