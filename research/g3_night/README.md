# G3 平地动作基模离线候选 2026-12-13

08:49:58 保存的 relay/candidate/policy.pt 对应 stage02 第 1200 轮。使用 g3_step9e 的 9e-v1 相位时钟。冻结原始动力学 XML 和本机 mjlab 环境后，在独立实验目录 source research/g3_step9e/env.sh，再执行 python research/g3_night/stride.py 9e-v1 holdout.py relay/candidate/policy.pt retest.json。

三组 10 秒配对测试通过，48/48 刹停。60 秒连续测试 64 个实例无跌倒，停车全部通过，侧移 63/64。转身仍约 23 次抬脚每 10 秒。未进行 Unity 接管验收。watch.py 和 finish.py 是当次限时实验记录，含绝对截止时间和前序检查，不可直接重启。低步频第二轮中断，未获验收。
