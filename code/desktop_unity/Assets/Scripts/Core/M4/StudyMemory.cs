#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Generic per-slot exploration memory without object names or scene timers.
    public sealed class StudyMemory
    {
        const float ChangeThreshold = 0.15f;
        const float ClarityThreshold = 0.5f;
        const float MaxStudyStepDt = 0.35f;
        const float SatisfiedHoldSeconds = 60f;
        const float MaxTickDt = 120f;

        struct Entry
        {
            public bool Seen, Complete, Invalidated;
            public float Value, Progress, Confidence, SatisfiedAge, Aversion;
            public float SessionGain, ClearTime, UnclearTime;
        }

        readonly Entry[] _entries;

        public StudyMemory(int count) => _entries = count > 0 ? new Entry[count] : Array.Empty<Entry>();
        public void Forget(int id)
        {
            if (!Invalid(id)) _entries[id] = default;
        }

        public void Clear() => Array.Clear(_entries, 0, _entries.Length);

        public void Tick(float dt)
        {
            if (!IsPositiveFinite(dt)) return;
            float step = Mathf.Min(dt, MaxTickDt);
            float aversionDecay = Mathf.Exp(-step / 40f);
            float progressDecay = Mathf.Exp(-step / 240f);
            for (int i = 0; i < _entries.Length; i++)
            {
                ref Entry e = ref _entries[i];
                if (e.Complete) e.SatisfiedAge += step;
                else if (e.Progress > 0f)
                {
                    e.Progress = e.Progress * progressDecay < 1e-4f ? 0f : e.Progress * progressDecay;
                    e.Confidence = Mathf.Min(e.Confidence, BaseConfidence(e));
                }
                if (e.Aversion > 0f)
                    e.Aversion = e.Aversion * aversionDecay < 1e-4f ? 0f : e.Aversion * aversionDecay;
            }
        }

        public float Want(int id, float curiosity, float absorption, float rest)
        {
            if (Invalid(id)) return 0f;
            float cur = Clamp01Safe(curiosity), abs = Clamp01Safe(absorption), rst = Clamp01Safe(rest);
            ref Entry e = ref _entries[id];
            if (e.Complete)
            {
                if (e.SatisfiedAge < SatisfiedHoldSeconds) return 0f;
                // A settled belief can get stale. Permit a cheap glance after
                // enough uncertainty accrues, never automatically repeat the work.
                float refresh = Mathf.Clamp01((e.SatisfiedAge - SatisfiedHoldSeconds) / 240f);
                return Mathf.Clamp01(refresh * (.52f+.64f*cur+.13f*abs) * (1f-.62f*rst));
            }
            float novelty = (!e.Seen || e.Invalidated) ? 1f : 0f;
            float unfinished = e.Progress > 0f ? 0.35f + 0.65f * e.Progress : 0f;
            float desire = 0.50f + (0.36f + 0.16f * novelty) * cur
                + (0.10f + 0.32f * unfinished) * abs + 0.14f * unfinished - 0.38f * rst;
            return Mathf.Clamp01(desire * (1f - 0.88f * e.Aversion));
        }

        public void Discover(int id, float value)
        {
            if (Invalid(id) || float.IsNaN(value) || float.IsInfinity(value)) return;
            ref Entry e = ref _entries[id];
            if (!e.Seen)
            {
                e.Seen = true;
                e.Value = value;
                e.Confidence = Mathf.Max(e.Confidence, 0.25f);
                return;
            }
            if (Mathf.Abs(value - e.Value) > ChangeThreshold)
            {
                e.Value = value;
                e.Complete = false;
                e.Invalidated = true;
                e.Progress = e.SatisfiedAge = e.Aversion = 0f;
                e.SessionGain = e.ClearTime = e.UnclearTime = 0f;
                e.Confidence = 0.15f;
            }
            else if (e.Complete) e.SatisfiedAge = 0;
            else e.Confidence = Mathf.Max(e.Confidence, 0.25f);
        }

        public void Study(int id, float dt, float clarity, float absorption)
        {
            if (Invalid(id) || !IsPositiveFinite(dt)) return;
            ref Entry e = ref _entries[id];
            if (!e.Seen || e.Complete) return;
            float step = Mathf.Min(dt, MaxStudyStepDt);
            float clr = Clamp01Safe(clarity);
            if (clr <= ClarityThreshold) { e.UnclearTime += step; return; }
            float abs = Clamp01Safe(absorption);
            float gain = (0.30f + 0.08f * abs) * (0.35f + 0.65f * ((clr - ClarityThreshold) * 2f)) * step;
            e.Progress = Mathf.Clamp01(e.Progress + gain);
            e.SessionGain += gain;
            e.ClearTime += step;
            e.Aversion = Mathf.Max(0f, e.Aversion - 0.5f * gain);
            e.Confidence = Mathf.Max(e.Confidence, BaseConfidence(e));
            if (e.Progress >= 1f - 1e-4f)
            {
                e.Progress = 1f;
                e.Complete = true;
                e.Invalidated = false;
                e.SatisfiedAge = e.Aversion = e.SessionGain = e.ClearTime = e.UnclearTime = 0f;
                e.Confidence = 1f;
            }
        }

        public float Progress(int id) => Invalid(id) ? 0f : _entries[id].Progress;
        public bool Complete(int id) => !Invalid(id) && _entries[id].Complete;
        public float Confidence(int id) => Invalid(id) ? 0f : _entries[id].Confidence;

        public void Leave(int id)
        {
            if (Invalid(id)) return;
            ref Entry e = ref _entries[id];
            if (e.Complete) { e.SessionGain = e.ClearTime = e.UnclearTime = 0f; return; }
            bool lowYield = e.Progress < 0.15f || e.SessionGain < 0.08f || e.UnclearTime > e.ClearTime + 0.25f;
            e.Progress = e.Progress > 0f ? e.Progress * (lowYield ? 0.60f : 0.80f) : 0f;
            if (e.Progress < 1e-4f) e.Progress = 0f;
            e.Aversion = Mathf.Clamp01(e.Aversion + (lowYield ? 0.60f : 0.18f));
            if (lowYield) e.Invalidated = false;
            e.Confidence = Mathf.Min(e.Confidence, BaseConfidence(e));
            e.SessionGain = e.ClearTime = e.UnclearTime = 0f;
        }

        bool Invalid(int id) => (uint)id >= (uint)_entries.Length;
        static bool IsPositiveFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v) && v > 0f;
        static float Clamp01Safe(float v) => float.IsNaN(v) || float.IsInfinity(v) ? 0f : Mathf.Clamp01(v);
        static float BaseConfidence(in Entry e) => Mathf.Clamp01((e.Seen ? 0.25f : 0f) + 0.75f * e.Progress);
    }
}
#endif
