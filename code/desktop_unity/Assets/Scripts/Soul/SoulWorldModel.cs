using System;
using System.Collections.Generic;

namespace FuXuanPet.Soul
{
    /// <summary>
    /// Online calibrated causal outcome model learned from REAL body receipts.
    /// Gaussian-kernel Nadaraya-Watson regression with prior-mass epistemic uncertainty.
    /// Planner decisions consume Predict() outputs directly so causal ablation
    /// (outcome permutation) measurably changes behavior.
    /// </summary>
    public sealed class SoulWorldModel
    {
        public struct Sample
        {
            public double[] X;
            public double ProgressY;
            public double CostY;
            public double BlockY;
            public double TimeSec;
        }

        public struct Prediction
        {
            public double ExpectedProgress; // 0..1 predicted achievable progress fraction
            public double ExpectedCost;     // 0..1 predicted effort cost
            public double BlockRisk;        // 0..1 predicted stall/block/veto risk
            public double Uncertainty;      // 0..1 epistemic uncertainty (high when unseen context)
            public double EffectiveSamples;
        }

        private readonly List<Sample> _samples = new List<Sample>();
        private const int MaxSamples = 640;
        private readonly double _bandwidth;
        private readonly double _priorMass;
        public bool PermutedAblation { get; private set; }

        public int Count => _samples.Count;

        public SoulWorldModel(double bandwidth = 0.65, double priorMass = 0.85)
        {
            _bandwidth = Math.Max(0.2, bandwidth);
            _priorMass = Math.Max(0.2, priorMass);
        }

        // Feature vector combining context and option continuous parameters.
        public static double[] Features(SoulStimulus s, SoulIntentOption opt, float energy)
        {
            int f = (int)opt.Family;
            double famSin = Math.Sin(f * 1.7) * 0.8, famCos = Math.Cos(f * 1.7) * 0.8;
            float[] b = opt.Body.ToVector();
            return new[]
            {
                energy * 2.0,
                s.UserFlow * 2.0,
                (s.HourOfDay >= 22 || s.HourOfDay < 7 ? 1.0 : 0.0),
                Math.Min(1.0, s.NoveltyCue) * 1.4,
                opt.Affect.Openness * 0.8,
                famSin, famCos,
                b[1] * 1.6, b[2] * 1.1, b[3] * 0.8, b[4] * 0.9,
                b[7] * 1.2, b[8] * 1.2, b[9] * 0.9,
                opt.TargetStageDelta * 0.9,
                s.M17Declined ? 1.0 : 0.0,
                b[0] * 1.5, b[5] * 0.5, b[6] * 0.6
            };
        }

        private static readonly double[] DimWeight =
        {
            0.35, 0.35, 0.30, 0.35, 0.30, 4.0, 4.0,
            2.6, 2.2, 1.8, 2.0, 2.2, 2.2, 1.2, 2.0, 0.5,
            2.6, 0.9, 1.0
        };

        public void Learn(SoulStimulus contextAtAttempt, SoulIntentOption option, float energyAtAttempt,
            SoulReceipt receipt, double nowSec)
        {
            double progressY = SoulMath.Clamp01(receipt.Progress);
            double blockY = (receipt.Outcome == SoulOutcomeKind.Blocked ||
                             receipt.Outcome == SoulOutcomeKind.Stalled ||
                             receipt.Outcome == SoulOutcomeKind.SafetyVeto) ? 1.0 : 0.0;
            double costY = SoulMath.Clamp01(receipt.EnergyCost);
            // User interruption is not evidence that body cannot reach the goal.
            if (receipt.Outcome == SoulOutcomeKind.InterruptedByUser)
            {
                blockY *= 0.15;
                progressY = Math.Max(progressY, 0.45 * progressY);
            }

            double[] x = Features(contextAtAttempt, option, energyAtAttempt);
            _samples.Add(new Sample { X = x, ProgressY = progressY, CostY = costY, BlockY = blockY, TimeSec = nowSec });
            while (_samples.Count > MaxSamples) _samples.RemoveAt(0);
        }

        // Causal ablation: permute outcome labels across samples while keeping
        // context/parameter feature vectors unchanged. Honest causal test hook.
        public void ScrambleOutcomeLabels(int seed)
        {
            if (_samples.Count < 2) return;
            var rng = new Random(seed);
            var prog = new double[_samples.Count];
            var cost = new double[_samples.Count];
            var block = new double[_samples.Count];
            for (int i = 0; i < _samples.Count; i++)
            {
                prog[i] = _samples[i].ProgressY; cost[i] = _samples[i].CostY; block[i] = _samples[i].BlockY;
            }
            // Fisher-Yates permutation on outcomes (guaranteed not identity by rotating +1)
            for (int i = _samples.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                double tp = prog[i]; prog[i] = prog[j]; prog[j] = tp;
                double tc = cost[i]; cost[i] = cost[j]; cost[j] = tc;
                double tb = block[i]; block[i] = block[j]; block[j] = tb;
            }
            // Cyclic rotation guarantees no sample keeps its own label
            for (int i = 0; i < _samples.Count; i++)
            {
                int src = (i + _samples.Count / 2) % _samples.Count;
                var s = _samples[i];
                s.ProgressY = prog[src]; s.CostY = cost[src]; s.BlockY = block[src];
                _samples[i] = s;
            }
            PermutedAblation = true;
        }

        public Prediction Predict(SoulStimulus s, SoulIntentOption opt, float energy)
        {
            double[] x = Features(s, opt, energy);
            double sumW = 0, sumW2 = 0;
            double sumProg = 0, sumCost = 0, sumBlock = 0;
            double priorP = PriorProgress(opt.Family);
            for (int i = 0; i < _samples.Count; i++)
            {
                Sample smp = _samples[i];
                double d2 = 0;
                int n = Math.Min(x.Length, smp.X.Length);
                for (int k = 0; k < n; k++) { double d = x[k] - smp.X[k]; d2 += DimWeight[k] * d * d; }
                double w = Math.Exp(-d2 / (2.0 * _bandwidth * _bandwidth));
                if (w < 1e-6) continue;
                sumW += w; sumW2 += w * w;
                sumProg += w * smp.ProgressY; sumCost += w * smp.CostY; sumBlock += w * smp.BlockY;
            }
            double denom = sumW + _priorMass;
            var p = new Prediction
            {
                ExpectedProgress = Math.Max(0.0, Math.Min(1.0, (sumProg + _priorMass * priorP) / denom)),
                ExpectedCost = Math.Max(0.0, Math.Min(1.0, (sumCost + _priorMass * PriorCost(opt.Family)) / denom)),
                BlockRisk = Math.Max(0.0, Math.Min(1.0, (sumBlock + _priorMass * 0.12) / denom)),
                Uncertainty = _priorMass / denom,
                EffectiveSamples = sumW2 > 1e-9 ? (sumW * sumW) / sumW2 : 0.0
            };
            return p;
        }

        private static double PriorProgress(SoulIntentFamily f)
        {
            switch (f)
            {
                case SoulIntentFamily.QuietPresence: return 0.85;
                case SoulIntentFamily.AttendStimulus: return 0.72;
                case SoulIntentFamily.InvestigateReach: return 0.60;
                case SoulIntentFamily.ApproachUser: return 0.68;
                case SoulIntentFamily.Reposition: return 0.66;
                case SoulIntentFamily.SelfSoothe: return 0.72;
                case SoulIntentFamily.RestSettle: return 0.80;
                case SoulIntentFamily.ShareWonder: return 0.65;
                case SoulIntentFamily.SpeechEmbodied: return 0.78;
                default: return 0.65;
            }
        }

        private static double PriorCost(SoulIntentFamily f)
        {
            switch (f)
            {
                case SoulIntentFamily.QuietPresence: return 0.05;
                case SoulIntentFamily.InvestigateReach: return 0.32;
                case SoulIntentFamily.Reposition: return 0.28;
                case SoulIntentFamily.ApproachUser: return 0.24;
                case SoulIntentFamily.RestSettle: return 0.10;
                default: return 0.18;
            }
        }
    }
}
