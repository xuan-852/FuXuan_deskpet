# G3 Step9E 原地转身实验

继承 Step9D 的 model_1910.pt。仅供隔离的平地仿真，尚未通过基模验收。部署或评测必须使用相同的 cadence 相位积分。纯转身减弱 70% 相位接触引导，足底超过 4 cm 才产生抬高代价。骨盆到头部的轴线和胸部均有倾角容差。各阈值都是待验证的实验参数。

## 复现

在独立 scratch 根准备 research/g3_step9d 和 research/g3_step9e 源码、已审核 robot_mjwarp.xml 及 model_1910.pt，使用已安装 mjlab 的 WSL 环境。每次使用新目录，保留 MANIFEST.json。

```bash
source research/g3_step9e/env.sh
CLOCKS=original python research/g3_step9e/probe.py clock.json model_1910.pt
python research/g3_step9e/guard.py smoke
python research/g3_step9e/probe.py pilot.json model_1910.pt smoke_verified/checkpoints/model_10.pt
timeout -k 35s 7200s python -u research/g3_step9e/guard.py formal
```

## 已验证的短测

2048 环境共 491520 步，更新 actor 和 critic，无数值溢出。seed 42 的 64 环境 10 秒探针中，调整时钟下初始权重和第 10 轮都为 0 跌倒、16/16 刹停。正负 0.4 rad/s 指令下，胸部均值从 21.0° / 18.9° 到 19.8° / 18.0°。足底高度 P95 仍约 7 cm，世界朝向速度 +0.066 / -0.245 rad/s，跟踪不足。抬脚数按足底上穿 1.5 cm 计数，回落到 0.6 cm 以下才重新计数。接触中的踝速只是滑移代理。

## 长训待验

每百轮保存一次。创建 formal/STOP 可请求停止。连续两次 GPU 温度达到 80°C 会停止。计划单种子筛查后对候选运行三种子复测和四段视频解码检查。selection.json 仅供复核，diagnostic_only 表示筛查全未通过。VERIFIED 仅标记流程完成。仍须审查转向跟踪、支撑滑移、刹停、步态和连续录像，禁止自动替换正式模型。
