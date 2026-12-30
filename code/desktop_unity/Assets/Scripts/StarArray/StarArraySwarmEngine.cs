using System;
using UnityEngine;

namespace FuXuanPet.StarArray
{
    public struct StarHandState
    {
        public Vector3 Chest;
        public Vector3 Head;
        public Vector3 Palm;        // 实测左手掌心（来自已提交骨架）
        public Vector3 IndexTip;    // 实测右手食指尖
        public bool Engaged;        // 实测左手抬起、在胸前净空区且手层有效
        public bool Visible;        // 画面未被遮挡/隐藏
    }

    // Pure deterministic particle flight & choreography engine. Zero GameObjects, zero per-frame GC,
    // zero file/network access. Hand timing gates progress: hand withdrawn or occluded pauses weave.
    public sealed class StarArraySwarmEngine
    {
        public const float BaseWorldRadius = 0.23f;
        public const float MaxFlightSpeed = 2.6f;

        readonly Vector3[] positions = new Vector3[StarArrayContract.MaxParticles];
        readonly Vector3[] velocities = new Vector3[StarArrayContract.MaxParticles];
        readonly Vector3[] flightVel = new Vector3[StarArrayContract.MaxParticles];
        readonly Vector3[] flightStart = new Vector3[StarArrayContract.MaxParticles];
        readonly Vector3[] repelOffset = new Vector3[StarArrayContract.MaxParticles];
        readonly float[] delays = new float[StarArrayContract.MaxParticles];
        readonly float[] durations = new float[StarArrayContract.MaxParticles];
        readonly float[] arcs = new float[StarArrayContract.MaxParticles];
        readonly float[] swirlSign = new float[StarArrayContract.MaxParticles];
        readonly float[] alphas = new float[StarArrayContract.MaxParticles];
        readonly float[] arrivals = new float[StarArrayContract.MaxParticles];
        readonly float[] weightsCache = new float[StarArrayContract.MaxParticles];
        readonly Vector3[] localScratch = new Vector3[StarArrayContract.MaxParticles];
        readonly StarArrayStateSnapshot snapshot = new StarArrayStateSnapshot();

        StarFormationPlan plan;
        int activeTargetCount;
        double clock;
        float engageBlend;
        float withdrawGraceSec;
        bool kindleStarted;
        float weaveClock, weaveTotalDuration;
        float groupSpin0, groupSpin1, groupSpin2, wholeSpin;
        float releaseTimer;
        float pulseTime = 99f;
        Vector3 formationVel;
        Vector3 coreWorld;
        Vector3 lastPalm, lastIndexTip;
        internal Vector3 MeasuredPalm => lastPalm;
        bool firstStep = true;
        StarMotif pendingKindleMotif;

        public StarArrayPhase Phase { get; private set; } = StarArrayPhase.Idle;
        public StarMotif Motif { get; private set; } = StarMotif.BaguaMandala;
        public StarPalette Palette { get; private set; } = StarPalette.AstralJade;
        public float RadiusScale { get; private set; } = 1f;
        public float SpinRate { get; private set; } = 1f;
        public long Epoch { get; private set; }
        public long LastSeq { get; private set; }
        public int Revision { get; private set; }
        public bool HoldHandBack { get; private set; }
        public bool ShowingMemory { get; private set; }
        internal bool ShowingName { get; private set; }
        internal float NameYaw { get; private set; }

        internal bool WeaveName(StarFormationPlan glyphs, long seq, int basis, long epoch, double now)
        {
            if (glyphs == null || glyphs.Count <= 0 || glyphs.Count > StarArrayContract.MaxParticles ||
                epoch != Epoch || ShowingMemory) return false;
            var command = new StarArrayCommand {
                action = "weave", seq = seq, epoch = epoch, basis = basis,
                radiusScale = 1.35f, spinRate = 0, palette = 1, verifiedMemoryPlan = glyphs
            };
            if (!ApplyCommand(command, epoch, now, out _)) return false;
            ShowingName = true;
            return true;
        }
        public float WorldRadius => BaseWorldRadius * RadiusScale * (Phase == StarArrayPhase.Condensing ? 0.62f : 1f);

        public Vector3[] Positions => positions;
        public Vector3[] Velocities => velocities;
        public float[] Alphas => alphas;
        public float[] Arrivals => arrivals;
        public int ActiveTargetCount => activeTargetCount;
        public StarFormationPlan Plan => plan;
        public Vector3 CoreWorldPosition => coreWorld;
        public StarArrayStateSnapshot State => snapshot;

        public StarArraySwarmEngine(long initialEpoch = 0)
        {
            Epoch = initialEpoch;
            plan = StarFormationLibrary.Generate(Motif, 520, 11);
            activeTargetCount = plan.Count;
        }

        public float WeightOf(int i) => (i >= 0 && i < activeTargetCount && i < plan.Weights.Length) ? plan.Weights[i] : 0.8f;

        static float Hash01(int seed, int index, int salt)
        {
            unchecked
            {
                uint h = (uint)(seed * 374761393 + index * 668265263 + salt * 2147483647);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFFu) / 16777216f;
            }
        }

        // The normal sequence/epoch/revision gate remains the only way to start weaving.
        // The proof is resolved in PetMemory; the command never supplies a shape.
        public bool TryWeaveMemory(StarArrayCommand request, PetMemory memory, long epoch, double now, out string code)
        {
            code = "INVALID_RECALL";
            if (request == null || request.action != "recall" ||
                !StarFormationLibrary.TryRecallPlan(memory, request.characterId, request.characterEpoch,
                    request.eventId, request.receipt, out var verified)) return false;
            var packet = new StarArrayCommand {
                action = "weave", seq = request.seq, epoch = request.epoch, basis = request.basis,
                seed = request.seed, palette = request.palette, radiusScale = request.radiusScale,
                spinRate = 0f, holdHandBack = request.holdHandBack, verifiedMemoryPlan = verified
            };
            return ApplyCommand(packet, epoch, now, out code);
        }

        public void WithdrawMemory()
        {
            if (ShowingMemory) BeginRelease(StarArrayPhase.Releasing);
        }

        public bool ApplyCommand(StarArrayCommand c, long currentEpoch, double nowSeconds, out string code)
        {
            if (!StarArrayContract.IsValidCommandNumbers(c, out code)) return false;
            // Epoch check precedes seq so a higher-seq packet from an old epoch can never overwrite.
            if (c.epoch != currentEpoch) { code = "STALE_EPOCH"; return false; }
            if (c.seq <= LastSeq) { code = "STALE_SEQ"; return false; }
            if (c.basis != Revision) { code = "WRONG_BASE"; return false; }

            LastSeq = c.seq;
            Revision++;
            switch (c.action)
            {
                case "clear":
                case "release":
                case "cancel":
                    BeginRelease(StarArrayPhase.Releasing);
                    code = "OK";
                    return true;

                case "touch":
                    // Ripple originates from real measured fingertip mapped into formation space.
                    pulseTime = 0f;
                    code = "OK";
                    return true;

                case "condense":
                {
                    Palette = (StarPalette)c.palette;
                    SpinRate = c.spinRate;
                    RadiusScale = c.radiusScale;
                    HoldHandBack = false;
                    ShowingMemory = false;
                    pendingKindleMotif = StarMotif.CondenseHalo;
                    plan = StarFormationLibrary.Generate(StarMotif.CondenseHalo,
                        StarArrayContract.TargetCountFor(c.density, StarMotif.CondenseHalo), c.seed);
                    activeTargetCount = plan.Count;
                    CacheWeights();
                    Phase = StarArrayPhase.Condensing;
                    withdrawGraceSec = 0f;
                    releaseTimer = 0f;
                    if (activeTargetCount > 0)
                    {
                        // Ensure currently invisible motes emerge from palm rather than origin.
                        for (int i = 0; i < StarArrayContract.MaxParticles; i++)
                            if (alphas[i] < 0.02f && i < activeTargetCount)
                            {
                                positions[i] = lastPalm + (HashOffset(i) * 0.015f);
                                flightVel[i] = Vector3.zero;
                            }
                    }
                    code = "OK";
                    return true;
                }

                case "weave":
                {
                    Palette = (StarPalette)c.palette;
                    RadiusScale = c.radiusScale;
                    SpinRate = c.spinRate;
                    HoldHandBack = c.holdHandBack;
                    ShowingMemory = c.verifiedMemoryPlan != null;
                    Motif = (StarMotif)c.motif;
                    pendingKindleMotif = Motif;
                    plan = c.verifiedMemoryPlan ?? StarFormationLibrary.Generate(Motif,
                        StarArrayContract.TargetCountFor(c.density, Motif), c.seed);
                    activeTargetCount = plan.Count;
                    CacheWeights();
                    ComputeFlightParams(c.seed);
                    releaseTimer = 0f;

                    if (Phase == StarArrayPhase.Idle || Phase == StarArrayPhase.Releasing || Phase == StarArrayPhase.Preempted)
                    {
                        // Fresh weave starts at the palm: kindle first, expand only once hand lifts.
                        Phase = StarArrayPhase.Kindling;
                        KindleCharge = 0f;
                        CoreReveal = Mathf.Min(CoreReveal, 0.05f);
                        weaveClock = 0f;
                        withdrawGraceSec = 0f;
                        kindleStarted = false;
                        for (int i = 0; i < activeTargetCount; i++)
                        {
                            if (alphas[i] < 0.02f)
                            {
                                positions[i] = lastPalm + HashOffset(i) * 0.02f;
                                flightVel[i] = Vector3.zero;
                            }
                        }
                    }
                    else
                    {
                        // Morph from existing formation directly into the new formation using live positions.
                        for (int i = 0; i < activeTargetCount; i++)
                            flightStart[i] = positions[i];
                        weaveClock = 0f;
                        if (Phase != StarArrayPhase.Kindling)
                            Phase = StarArrayPhase.Weaving;
                        // If still kindling, remaining kindle will transition with the newly chosen plan.
                    }
                    code = "OK";
                    return true;
                }

                default:
                    code = "BAD_ACTION";
                    return false;
            }
        }

        public float KindleCharge { get; private set; }
        public float CoreReveal { get; private set; }
        public int PreemptCount { get; private set; }

        public void Preempt(long newEpoch, double nowSeconds)
        {
            Epoch = newEpoch;
            PreemptCount++;
            BeginRelease(StarArrayPhase.Preempted);
        }

        void BeginRelease(StarArrayPhase releasePhase)
        {
            if (ShowingMemory)
            {
                // No residual line or readable trail after the event is revoked.
                Array.Clear(alphas, 0, alphas.Length);
                Array.Clear(arrivals, 0, arrivals.Length);
                activeTargetCount = 0;
                if (ShowingName)
                {
                    Array.Clear(plan.Positions, 0, plan.Positions.Length);
                    Array.Clear(positions, 0, positions.Length);
                    Array.Clear(flightStart, 0, flightStart.Length);
                    Array.Clear(localScratch, 0, localScratch.Length);
                    ShowingName = false;
                }
                ShowingMemory = false;
            }
            Phase = releasePhase;
            HoldHandBack = false;
            releaseTimer = 0f;
            pendingKindleMotif = Motif;
            // Surplus fade handled in Step; keep positions continuous.
        }

        void CacheWeights()
        {
            for (int i = 0; i < StarArrayContract.MaxParticles; i++) weightsCache[i] = WeightOf(i);
        }

        void ComputeFlightParams(int seed)
        {
            weaveTotalDuration = 0f;
            for (int i = 0; i < StarArrayContract.MaxParticles; i++)
            {
                Vector3 p = i < plan.Count ? plan.Positions[i] : Vector3.zero;
                float rNorm = Mathf.Clamp01(p.magnitude / 1.3f);
                delays[i] = 0.04f + 0.62f * rNorm + 0.26f * Hash01(seed, i, 1);
                durations[i] = 0.95f + 0.5f * Hash01(seed, i, 2);
                arcs[i] = 0.4f + 0.6f * Hash01(seed, i, 3);
                swirlSign[i] = ((i & 1) == 0) ? 1f : -1f;
                float total = delays[i] + durations[i];
                if (i < activeTargetCount && total > weaveTotalDuration) weaveTotalDuration = total;
            }
            if (weaveTotalDuration < 0.5f) weaveTotalDuration = 1.5f;
        }

        static Vector3 HashOffset(int i)
        {
            float a = i * 2.39996f;
            return new Vector3(Mathf.Cos(a), ((i % 7) - 3f) * 0.2f, Mathf.Sin(a));
        }

        public void Step(float rawDt, StarHandState hand, double nowSeconds, long currentEpoch)
        {
            lastPalm = hand.Palm;
            lastIndexTip = hand.IndexTip;
            float dt = StarArrayContract.IsFinite(rawDt) ? Mathf.Clamp(rawDt, 0f, 0.055f) : 0f;

            if (currentEpoch != Epoch)
            {
                Epoch = currentEpoch;
                PreemptCount++;
                BeginRelease(StarArrayPhase.Preempted);
            }

            if (ShowingMemory && (!hand.Visible || (!hand.Engaged &&
                (Phase == StarArrayPhase.Sustaining || Phase == StarArrayPhase.Weaving))))
                WithdrawMemory();
            snapshot.IsOccludedHold = !hand.Visible;
            snapshot.MaxMoteStep = 0f;

            // Occlusion contract: never fabricate unobserved progress, never jump on reveal.
            if (!hand.Visible)
            {
                for (int i = 0; i < StarArrayContract.MaxParticles; i++) velocities[i] = Vector3.zero;
                UpdateSnapshotMetrics();
                firstStep = false;
                return;
            }

            clock += dt;
            engageBlend = Mathf.MoveTowards(engageBlend, hand.Engaged ? 1f : 0f, dt * 3.2f);

            // Formation center: during Condensing hugs the palm-top tightly so halo cradles the core.
            Vector3 targetAnchor = StarArrayContract.ComputeSafeAnchor(hand.Chest, hand.Head, hand.Palm,
                BaseWorldRadius * RadiusScale, engageBlend);
            if (ShowingName)
            {
                // Allow for the parallax of the front surface and the head ornament.
                targetAnchor.x = Mathf.Max(targetAnchor.x, hand.Head.x + WorldRadius + .193f);
                targetAnchor.y -= .054f;
            }
            if (Phase == StarArrayPhase.Condensing)
            {
                Vector3 palmTop = hand.Palm + new Vector3(0.02f, 0.11f, -0.03f);
                float minHeadX = hand.Head.x + 0.16f;
                if (palmTop.x < minHeadX) palmTop.x = minHeadX;
                targetAnchor = palmTop;
            }
            if (firstStep) formationCenterInternal = targetAnchor;
            else formationCenterInternal = Vector3.SmoothDamp(formationCenterInternal, targetAnchor,
                ref formationVel, 0.2f, 1.8f, dt);
            coreWorld = formationCenterInternal;

            // Phase-specific transitions and timing clocks
            if (Phase == StarArrayPhase.Kindling)
            {
                if (hand.Engaged)
                {
                    withdrawGraceSec = 0f;
                    KindleCharge = Mathf.Min(1f, KindleCharge + dt * 0.92f);
                    if (KindleCharge >= 0.12f) kindleStarted = true;
                }
                else
                {
                    withdrawGraceSec += dt;
                    KindleCharge = Mathf.Max(0f, KindleCharge - dt * 0.18f);
                    // Distinguish "hand not raised yet" (patiently wait in palm nebula) from
                    // "began weaving light and then withdrew" (abort without contact effects).
                    if (withdrawGraceSec > 0.32f && kindleStarted && KindleCharge < 0.99f)
                    {
                        snapshot.WithdrawalAbortedCount++;
                        kindleStarted = false;
                        BeginRelease(StarArrayPhase.Releasing);
                    }
                }
                if (Phase == StarArrayPhase.Kindling && KindleCharge >= 1f)
                {
                    // Hand earned the expansion: all active motes now originate from live palm positions.
                    for (int i = 0; i < activeTargetCount; i++)
                    {
                        if (alphas[i] < 0.05f) positions[i] = hand.Palm + HashOffset(i) * 0.018f;
                        flightStart[i] = positions[i];
                        flightVel[i] = Vector3.zero;
                    }
                    weaveClock = 0f;
                    Phase = StarArrayPhase.Weaving;
                }
            }
            else if (Phase == StarArrayPhase.Weaving)
            {
                if (hand.Engaged) weaveClock = Mathf.Min(weaveTotalDuration, weaveClock + dt * 1.02f);
                if (weaveClock >= weaveTotalDuration - 1e-4f) Phase = StarArrayPhase.Sustaining;
            }

            // Rotation clocks only advance in visible states (never while occluded)
            if (Phase != StarArrayPhase.Idle)
            {
                groupSpin0 += dt * plan.GroupSpinMultipliers[0] * SpinRate * Mathf.Max(0f, engageBlend);
                groupSpin1 += dt * plan.GroupSpinMultipliers[1] * SpinRate * Mathf.Max(0.25f, engageBlend);
                groupSpin2 += dt * plan.GroupSpinMultipliers[2] * SpinRate * Mathf.Max(0.25f, engageBlend);
                wholeSpin += dt * plan.WholeSpinSpeed * SpinRate;
            }
            if (pulseTime < 50f) pulseTime += dt;

            Quaternion qWhole = plan.WholeSpinAxis.sqrMagnitude > 0.001f
                ? Quaternion.AngleAxis(wholeSpin * Mathf.Rad2Deg, plan.WholeSpinAxis)
                : Quaternion.Euler(6f * Mathf.Sin((float)clock * 0.6f), 10f * Mathf.Sin((float)clock * 0.43f), 4f * Mathf.Sin((float)clock * 0.5f));

            if (ShowingName)
            {
                // The whole volume turns. Depth is projected by the actual overlay camera.
                NameYaw = 22f * Mathf.Sin((float)clock * 1.14f);
                qWhole = Quaternion.Euler(5f * Mathf.Cos((float)clock * 1.14f), NameYaw, 0);
            }
            else if (ShowingMemory) qWhole = Quaternion.identity; // Preserve the recorded plane and axes.
            Quaternion qg0 = Quaternion.AngleAxis(groupSpin0 * Mathf.Rad2Deg, plan.GroupAxes[0]);
            Quaternion qg1 = Quaternion.AngleAxis(groupSpin1 * Mathf.Rad2Deg, plan.GroupAxes[1]);
            Quaternion qg2 = Quaternion.AngleAxis(groupSpin2 * Mathf.Rad2Deg, plan.GroupAxes[2]);

            float worldR = WorldRadius;
            for (int i = 0; i < StarArrayContract.MaxParticles; i++)
            {
                Vector3 local = Vector3.zero;
                if (i < activeTargetCount && i < plan.Count)
                {
                    int g = plan.Groups[i];
                    if (g == 1) local = qg1 * plan.Positions[i];
                    else if (g == 2) local = qg2 * plan.Positions[i];
                    else if (Motif == StarMotif.OrbitalRings) local = qg0 * plan.Positions[i];
                    else local = plan.Positions[i];
                    local = qWhole * local;
                    localScratch[i] = local;
                }
                Vector3 targetWorld = formationCenterInternal + local * worldR;
                Vector3 prev = positions[i];
                Vector3 nextPos = prev;
                float targetAlpha = alphas[i];
                float maxSpeed = 2.4f;

                switch (Phase)
                {
                    case StarArrayPhase.Idle:
                        targetAlpha = Mathf.MoveTowards(alphas[i], 0f, dt * 2.2f);
                        break;

                    case StarArrayPhase.Kindling:
                    {
                        // Small event strokes seed exactly their own points at the measured palm.
                        int poolCount = ShowingMemory ? activeTargetCount : Mathf.Clamp(activeTargetCount / 2, 90, 260);
                        if (i < poolCount)
                        {
                            float a = (float)clock * (2.6f + (i % 5) * 0.18f) + i * 2.39996f;
                            float rr = (0.016f + 0.036f * (1f - KindleCharge)) * (0.45f + 0.55f * ((i % 13) / 12f));
                            Vector3 swirl = new Vector3(Mathf.Cos(a) * rr, Mathf.Sin(a * 1.3f) * rr * 0.7f, Mathf.Sin(a) * rr);
                            Vector3 kindleGoal = hand.Palm + Vector3.up * 0.022f + swirl;
                            float uGoal = Mathf.MoveTowards(0f, 1f, KindleCharge) * 0.22f;
                            kindleGoal = Vector3.Lerp(kindleGoal, formationCenterInternal, uGoal);
                            nextPos = Vector3.SmoothDamp(prev, kindleGoal, ref flightVel[i], 0.07f, 1.8f, dt);
                            targetAlpha = Mathf.MoveTowards(alphas[i], 1f, dt * 3.4f);
                        }
                        else
                        {
                            nextPos = Vector3.SmoothDamp(prev, hand.Palm, ref flightVel[i], 0.08f, 1.8f, dt);
                            targetAlpha = Mathf.MoveTowards(alphas[i], 0f, dt * 4f);
                        }
                        break;
                    }

                    case StarArrayPhase.Weaving:
                    {
                        if (i < activeTargetCount)
                        {
                            float u = Mathf.Clamp01((weaveClock - delays[i]) / durations[i]);
                            float s = u * u * (3f - 2f * u);
                            Vector3 st = flightStart[i];
                            Vector3 mid = (st + targetWorld) * 0.5f;
                            Vector3 d = targetWorld - st;
                            Vector3 perp = Vector3.Cross(d, Vector3.up);
                            if (perp.sqrMagnitude < 1e-5f) perp = Vector3.right;
                            perp.Normalize();
                            Vector3 ctrl = mid + perp * (swirlSign[i] * 0.12f * arcs[i]) +
                                Vector3.up * (0.05f * arcs[i]) + (formationCenterInternal - mid) * 0.22f;
                            float it = 1f - s;
                            Vector3 curve = st * (it * it) + ctrl * (2f * it * s) + targetWorld * (s * s);
                            nextPos = Vector3.SmoothDamp(prev, curve, ref flightVel[i], 0.045f, MaxFlightSpeed, dt);
                            targetAlpha = Mathf.MoveTowards(alphas[i], 1f, dt * 2.8f);
                            arrivals[i] = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.7f, 1f, u));
                        }
                        else
                        {
                            nextPos = Vector3.SmoothDamp(prev, hand.Palm, ref flightVel[i], 0.1f, 2f, dt);
                            targetAlpha = Mathf.MoveTowards(alphas[i], 0f, dt * 3f);
                            arrivals[i] = 0f;
                        }
                        break;
                    }

                    case StarArrayPhase.Sustaining:
                    case StarArrayPhase.Condensing:
                    {
                        if (i < activeTargetCount)
                        {
                            Vector3 extra = Vector3.zero;
                            if (pulseTime < 3f)
                            {
                                Vector3 rad = targetWorld - formationCenterInternal;
                                float dist = rad.magnitude;
                                float waveR = pulseTime * 0.55f;
                                float band = Mathf.Exp(-Mathf.Pow((dist - waveR) / 0.045f, 2f)) * Mathf.Exp(-pulseTime * 1.8f);
                                if (dist > 1e-4f) extra += (rad / dist) * (band * 0.05f);
                            }
                            if (hand.Engaged && !ShowingName)
                            {
                                Vector3 fromTip = prev - hand.IndexTip;
                                float tipDist = fromTip.magnitude;
                                const float R = 0.115f;
                                Vector3 repelTarget = Vector3.zero;
                                if (tipDist < R && tipDist > 1e-4f)
                                    repelTarget = (fromTip / tipDist) * ((1f - tipDist / R) * (1f - tipDist / R) * 0.09f);
                                repelOffset[i] = Vector3.Lerp(repelOffset[i], repelTarget, 1f - Mathf.Exp(-dt * 12f));
                            }
                            else repelOffset[i] = Vector3.Lerp(repelOffset[i], Vector3.zero, 1f - Mathf.Exp(-dt * 6f));

                            float smoothT = Phase == StarArrayPhase.Condensing ? 0.22f : 0.11f;
                            nextPos = Vector3.SmoothDamp(prev, targetWorld + extra + repelOffset[i], ref flightVel[i], smoothT, 2.4f, dt);
                            targetAlpha = Mathf.MoveTowards(alphas[i], 1f, dt * 3f);
                            arrivals[i] = Mathf.MoveTowards(arrivals[i], 1f, dt * 2.5f);
                        }
                        else
                        {
                            nextPos = Vector3.SmoothDamp(prev, formationCenterInternal, ref flightVel[i], 0.12f, 2.4f, dt);
                            targetAlpha = Mathf.MoveTowards(alphas[i], 0f, dt * 3.5f);
                            arrivals[i] = 0f;
                        }
                        break;
                    }

                    case StarArrayPhase.Releasing:
                    case StarArrayPhase.Preempted:
                    {
                        Vector3 home = hand.Palm + HashOffset(i) * 0.012f;
                        nextPos = Vector3.SmoothDamp(prev, home, ref flightVel[i], 0.16f, 2.6f, dt);
                        targetAlpha = Mathf.MoveTowards(alphas[i], 0f, dt * 1.55f);
                        arrivals[i] = Mathf.MoveTowards(arrivals[i], 0f, dt * 3f);
                        break;
                    }
                }

                // Hard speed-cap guard per frame: eliminates any teleport under large dt spikes.
                Vector3 stepDelta = nextPos - prev;
                float cap = 2.8f * Mathf.Max(dt, 0.0001f);
                if (stepDelta.sqrMagnitude > cap * cap) nextPos = prev + stepDelta.normalized * cap;

                positions[i] = nextPos;
                alphas[i] = Mathf.Clamp01(targetAlpha);
                Vector3 instVel = dt > 1e-5f ? (nextPos - prev) / dt : Vector3.zero;
                velocities[i] = Vector3.Lerp(velocities[i], instVel, 0.45f);
                float stepLen = (nextPos - prev).magnitude;
                if (alphas[i] > 0.05f && stepLen > snapshot.MaxMoteStep) snapshot.MaxMoteStep = stepLen;
            }

            if (Phase == StarArrayPhase.Releasing || Phase == StarArrayPhase.Preempted)
            {
                releaseTimer += dt;
                CoreReveal = Mathf.MoveTowards(CoreReveal, 0f, dt * 2.8f);
                if (releaseTimer > 1.5f)
                {
                    for (int i = 0; i < StarArrayContract.MaxParticles; i++) { alphas[i] = 0f; velocities[i] = Vector3.zero; }
                    Phase = StarArrayPhase.Idle;
                    KindleCharge = 0f;
                    weaveClock = 0f;
                }
            }
            else if (Phase == StarArrayPhase.Condensing)
            {
                if (hand.Engaged) CoreReveal = Mathf.Min(1f, CoreReveal + dt * 0.72f);
                else CoreReveal = Mathf.Max(0f, CoreReveal - dt * 0.65f);
            }
            else if (Phase != StarArrayPhase.Sustaining)
            {
                CoreReveal = Mathf.MoveTowards(CoreReveal, 0f, dt * 2.2f);
            }

            UpdateSnapshotMetrics();
            firstStep = false;
        }

        Vector3 formationCenterInternal;
        public Vector3 FormationCenter => formationCenterInternal;

        void UpdateSnapshotMetrics()
        {
            int active = 0;
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < StarArrayContract.MaxParticles; i++)
                if (alphas[i] > 0.03f) { active++; sum += positions[i]; }
            Vector3 centroid = active > 0 ? sum / active : formationCenterInternal;
            float spread = 0f;
            if (active > 0)
            {
                for (int i = 0; i < StarArrayContract.MaxParticles; i++)
                    if (alphas[i] > 0.03f) spread += Vector3.Distance(positions[i], centroid);
                spread /= active;
            }
            float weaveP = weaveTotalDuration > 0f ? Mathf.Clamp01(weaveClock / weaveTotalDuration) : 0f;
            if (Phase == StarArrayPhase.Sustaining || Phase == StarArrayPhase.Condensing) weaveP = 1f;

            snapshot.Phase = Phase;
            snapshot.Motif = Motif;
            snapshot.Palette = Palette;
            snapshot.Epoch = Epoch;
            snapshot.LastSeq = LastSeq;
            snapshot.Revision = Revision;
            snapshot.ActiveCount = active;
            snapshot.TargetCount = activeTargetCount;
            snapshot.KindleCharge = KindleCharge;
            snapshot.WeaveProgress = weaveP;
            snapshot.CoreReveal = CoreReveal;
            snapshot.PreemptCount = PreemptCount;
            snapshot.FormedRatio = Phase == StarArrayPhase.Sustaining || Phase == StarArrayPhase.Condensing
                ? 1f : (Phase == StarArrayPhase.Weaving ? weaveP : 0f);
            snapshot.MeanSpread = spread;
            snapshot.FormationCenter = formationCenterInternal;
            snapshot.KindleCenter = lastPalm;
        }
    }
}
