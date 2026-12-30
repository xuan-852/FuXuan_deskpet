using System;
using System.Collections.Generic;

namespace FuXuanPet.Soul
{
    [Flags]
    public enum SoulPlannerAblation
    {
        None = 0,
        NoLedger = 1,
        NoWorldModel = 2,
        SingleStepOnly = 4,
        Impatient = 8,
        NoSpeechCoupling = 16,
        NoOpenThread = 32
    }

    public sealed class SoulPlanProposal
    {
        public SoulIntentOption First;
        public SoulIntentOption Second;
        public bool HasSecondStep;
        public double SequenceValue;
        public double ContinueValue;
        public string Explanation;
        public string TopAlternatives;
    }

    /// <summary>
    /// Model-based planner combining:
    /// 1) Geometric/topological BFS reachability gating on the real stage space;
    /// 2) Multi-step beam lookahead with learned calibrated outcome predictions;
    /// 3) Ledger habit posterior, satiation and failure/interrupt backoff;
    /// 4) Commitment hysteresis against premature single-sample abandonment.
    /// Emits continuous parameter goals only (never animation clip names).
    /// </summary>
    public sealed class SoulPlanner
    {
        internal bool TraceWork;
        // Hosts with explicit visibility must not interpret an absent, zeroed
        // cue coordinate as an object at the centre of the body.
        internal bool RequireVisibleCue;
        // Optional, body-local readback for a repeat of an already held
        // display. No actor type or scene belongs in the planner.
        internal Func<float,bool> OpeningAvailable;
        internal static bool SpontaneousDisplay(SoulIntentOption option) =>
            option.Family == SoulIntentFamily.ExpressAffect &&
            option.SuccessKind == SoulSuccessKind.HoldAttitude &&
            !option.FromLlmWish && !option.TargetsCue && option.Work == null;

        internal bool CanPresent(SoulIntentOption option) =>
            OpeningAvailable == null || !SpontaneousDisplay(option) || OpeningAvailable(option.Affect.Openness);
        internal string WorkScores;

        private const double Gamma = 0.78;
        private readonly double _bodyHeightMetres;

        public SoulPlanner(double bodyHeightMetres = 1.47)
        {
            _bodyHeightMetres = Math.Max(0.5, bodyHeightMetres);
        }

        public static void ComputeRoomBoundsHeights(SoulStimulus s, double bodyHeightMetres,
            out double minDeltaH, out double maxDeltaH)
        {
            // Convert real stage clearance metres into body-height bounds relative to current pos,
            // leaving a 0.12 m margin so locomotion never hits boundary clearance.
            double leftDeltaMetres = -Math.Max(0, s.RoomLeftMetres - 0.12);
            double rightDeltaMetres = Math.Max(0, s.RoomRightMetres - 0.12);
            // Convert from current stage offset to absolute home-frame bounds, then back to delta bounds:
            // clamp absolute position to [-3.0, +3.0] body heights to keep stage search bounded.
            double posH = s.StageOffsetHeights;
            double absMinH = Math.Max(-3.0, leftDeltaMetres / bodyHeightMetres + posH);
            double absMaxH = Math.Min(3.0, rightDeltaMetres / bodyHeightMetres + posH);
            if (absMaxH < absMinH) absMaxH = absMinH;
            minDeltaH = absMinH - posH;
            maxDeltaH = absMaxH - posH;
        }

        // Topological BFS reachability on a discretized stage rail with step-size limit
        // and optional blocked intervals. Pure geometry — deterministic and oracle-testable.
        public static bool IsTopologicallyReachable(double startH, double targetDelta, double minDeltaH,
            double maxDeltaH, double maxHopH, double stepH = 0.2, IList<Tuple<double, double>> blocked = null)
        {
            if (maxHopH <= 0 || maxDeltaH < minDeltaH) return false;
            double lo = minDeltaH, hi = maxDeltaH;
            Func<double, bool> valid = d =>
            {
                if (d < lo - 1e-6 || d > hi + 1e-6) return false;
                double world = d; // caller passes deltas relative to start; blocked intervals also relative to start
                if (blocked != null)
                    foreach (var seg in blocked)
                        if (world > seg.Item1 && world < seg.Item2) return false;
                return true;
            };
            if (!valid(0) || !valid(targetDelta)) return false;
            // BFS over integer grid steps from start (0)
            double targetSteps = Math.Round(targetDelta / stepH);
            int maxGrid = (int)Math.Ceiling((hi - lo) / stepH) + 4;
            var visited = new HashSet<int>();
            var q = new Queue<int>();
            visited.Add(0); q.Enqueue(0);
            int guard = 0;
            while (q.Count > 0 && guard++ < 20000)
            {
                int cur = q.Dequeue();
                if (Math.Abs(cur - targetSteps) < 0.51) return true;
                double curD = cur * stepH;
                // neighbors within maxHopH reachable in one hop on the graph edge model (1-step or multi-hop up to maxHop)
                // Edges connect positions separated by stepH (unit graph connectivity), so maxHopH doesn't restrict path connectivity
                // — maxHopH restricts a SINGLE locomotion command, handled by FindFirstHopDelta. Connectivity uses unit steps:
                int next = cur + 1;
                double nd = next * stepH;
                if (nd <= hi + 1e-6 && valid(nd) && visited.Add(next)) q.Enqueue(next);
                next = cur - 1;
                nd = next * stepH;
                if (nd >= lo - 1e-6 && valid(nd) && visited.Add(next)) q.Enqueue(next);
            }
            return false;
        }

        // Shortest-path BFS that returns the first comfortable hop delta toward targetDelta
        // (returns NaN when unreachable). Uses unit-step connectivity, bounded by room bounds.
        public static double FindFirstHopDelta(double startH, double targetDelta, double minDeltaH,
            double maxDeltaH, double maxComfortHopH, double stepH = 0.2, IList<Tuple<double, double>> blocked = null)
        {
            double lo = minDeltaH, hi = maxDeltaH;
            Func<double, bool> valid = d =>
            {
                if (d < lo - 1e-6 || d > hi + 1e-6) return false;
                if (blocked != null)
                    foreach (var seg in blocked)
                        if (d > seg.Item1 && d < seg.Item2) return false;
                return true;
            };
            if (!valid(0) || !valid(targetDelta) || maxComfortHopH <= 0.02) return double.NaN;

            int targetNode = (int)Math.Round(targetDelta / stepH);
            var parent = new Dictionary<int, int>();
            var q = new Queue<int>();
            parent[0] = 0; q.Enqueue(0);
            int foundNode = int.MinValue;
            while (q.Count > 0)
            {
                int cur = q.Dequeue();
                if (Math.Abs(cur - targetNode) <= 1) { foundNode = targetNode; break; }
                // Can step to any free grid cell within maxComfortHopH (a single locomotion command)
                int span = Math.Max(1, (int)Math.Floor(maxComfortHopH / stepH + 1e-6));
                for (int off = -span; off <= span; off++)
                {
                    if (off == 0) continue;
                    int next = cur + off;
                    if (parent.ContainsKey(next)) continue;
                    double nd = next * stepH;
                    if (!valid(nd)) continue;
                    parent[next] = cur;
                    q.Enqueue(next);
                }
            }
            if (foundNode == int.MinValue || !parent.ContainsKey(foundNode)) return double.NaN;
            // Walk back to the node whose parent is 0 (or direct 0->target)
            int node = foundNode;
            int guard = 0;
            while (parent[node] != 0 && guard++ < 1000) node = parent[node];
            double hop = node * stepH;
            return Math.Abs(hop) < 0.08 ? 0.0 : hop;
        }

        public SoulPlanProposal Propose(
            SoulStimulus s, SoulDriveState d, string contextBucket,
            SoulLedger ledger, SoulWorldModel wm,
            SoulPlannerAblation ablation,
            List<SoulIntentOption> extraWishes,
            SoulSpeechSemantics.TextProfile speechProfile,
            SoulIntentOption currentOption, bool hasCurrent, double currentStepElapsed,
            Random rng)
        {
            var candidates = new List<SoulIntentOption>();
            GenerateCandidates(s, d, contextBucket, ledger, ablation, rng, speechProfile, candidates);
            // Only the immediate choice sees the current measurement.
            // A future sequence may use the pose once the body relaxes.
            if (OpeningAvailable != null)
                for (int i = candidates.Count - 1; i >= 0; --i)
                    if (!CanPresent(candidates[i])) candidates.RemoveAt(i);

            if (extraWishes != null)
            {
                foreach (var w in extraWishes)
                    candidates.Add(w); // evaluated in the exact same arena, never force-run
            }

            // Score all first-step candidates
            var scores = new double[candidates.Count];
            for (int i = 0; i < candidates.Count; i++)
                scores[i] = ScoreOption(s, d, candidates[i], contextBucket, ledger, wm, ablation);

            if (TraceWork)
            {
                var trace = new System.Text.StringBuilder();
                for (int i = 0; i < candidates.Count; i++)
                {
                    var option = candidates[i];
                    trace.Append(option.Work == null ? option.Family.ToString() : "work@" + option.Work.EventId)
                         .Append(':').Append(scores[i].ToString("F4", System.Globalization.CultureInfo.InvariantCulture))
                         .Append(' ');
                }
                WorkScores = trace.ToString();
            }

            // Select diverse top-6 beam
            var beamIdx = new List<int>();
            while (beamIdx.Count < 7)
            {
                int best = -1; double bestSc = double.NegativeInfinity;
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (beamIdx.Contains(i)) continue;
                    bool similarExists = false;
                    if (beamIdx.Count < 5)
                    {
                        foreach (int bi in beamIdx)
                        {
                            if (candidates[bi].Family == candidates[i].Family &&
                                SoulBodyParam.Distance(candidates[bi].Body, candidates[i].Body) < 0.18)
                            { similarExists = true; break; }
                        }
                    }
                    double effective = scores[i] - (similarExists ? 0.06 : 0.0);
                    if (effective > bestSc) { bestSc = effective; best = i; }
                }
                if (best < 0) break;
                beamIdx.Add(best);
            }

            // Continuation value of currently executing option
            bool singleStep = (ablation & SoulPlannerAblation.SingleStepOnly) != 0;
            double continueVal = double.NegativeInfinity;
            if (hasCurrent)
            {
                double c1Now = ScoreOption(s, d, currentOption, contextBucket, ledger, wm, ablation);
                double c2After = double.NegativeInfinity;
                if ((ablation & SoulPlannerAblation.SingleStepOnly) == 0)
                {
                    SoulStimulus sCont = SimulateAfter(s, currentOption, d);
                    var candsCont = new List<SoulIntentOption>();
                    GenerateCandidates(sCont, d, contextBucket, ledger, ablation, rng, speechProfile, candsCont);
                    for (int j = 0; j < Math.Min(candsCont.Count, 24); j++)
                    {
                        double sc = ScoreOption(sCont, d, candsCont[j], contextBucket, ledger, wm, ablation) - 0.035;
                        if (sc > c2After) c2After = sc;
                    }
                }
                continueVal = double.IsNegativeInfinity(c2After) ? c1Now : (c1Now + Gamma * c2After);
            }
            double commitBonus = 0;
            if (hasCurrent && (ablation & SoulPlannerAblation.Impatient) == 0)
            {
                double expected = Math.Max(3.0, currentOption.ExpectedDuration);
                double remainFrac = Math.Max(0.0, 1.0 - currentStepElapsed / expected);
                commitBonus = 0.03 + 0.12 * remainFrac;
                if (currentOption.Family == SoulIntentFamily.SpeechEmbodied && s.UserSpeaking)
                {
                    // Speech gestures refresh gently (~2.8s cadence) rather than freezing one pose
                    commitBonus = currentStepElapsed < 2.6 ? 0.22 : 0.02;
                }
            }
            continueVal += commitBonus;

            double bestSeqVal = double.NegativeInfinity;
            SoulIntentOption bestFirst = default, bestSecond = default;
            bool hasSecond = false;

            foreach (int bi in beamIdx)
            {
                SoulIntentOption c1 = candidates[bi];
                double v1 = scores[bi];
                if (singleStep)
                {
                    if (v1 > bestSeqVal)
                    {
                        bestSeqVal = v1; bestFirst = c1; hasSecond = false;
                    }
                    continue;
                }

                // Simulate macro-state after step 1 and search best step 2 (and shallow 3rd step tail)
                SoulStimulus sNext = SimulateAfter(s, c1, d);
                double v2Best = double.NegativeInfinity;
                SoulIntentOption bestC2 = default;
                // Context-conditioned continuation: generate candidates for the simulated NEXT state sNext
                // so newly unlocked near-cue reaches (and faded novelty) are evaluated honestly.
                var candsNext = new List<SoulIntentOption>();
                GenerateCandidates(sNext, d, contextBucket, ledger, ablation, rng, speechProfile, candsNext);
                if (extraWishes != null) candsNext.AddRange(extraWishes);
                int evalCount = Math.Min(candsNext.Count, 24);
                for (int j = 0; j < evalCount; j++)
                {
                    SoulIntentOption c2 = candsNext[j];
                    if (c2.Work != null && c2.Work.Key == c1.Work?.Key) continue;
                    // Avoid immediately undoing a just-chosen posture for free without benefit
                    double sc2 = ScoreOption(sNext, d, c2, contextBucket, ledger, wm, ablation);
                    // Penalize repeating the exact same family as step 1 in a macro sequence
                    // (continuing the same goal is already represented by ContinueValue).
                    sc2 -= (c2.Family == c1.Family ? 0.16 : 0.035);
                    if (sc2 > v2Best) { v2Best = sc2; bestC2 = c2; }
                }
                double seqVal = v1 + Gamma * v2Best;
                if (seqVal > bestSeqVal)
                {
                    bestSeqVal = seqVal;
                    bestFirst = c1;
                    bestSecond = bestC2;
                    hasSecond = true;
                }
            }

            if (singleStep) bestSeqVal += 0;

            var sbTop = new System.Text.StringBuilder();
            foreach (int bi in beamIdx)
            {
                SoulIntentOption c1 = candidates[bi];
                SoulStimulus sx = SimulateAfter(s, c1, d);
                var cn = new List<SoulIntentOption>();
                GenerateCandidates(sx, d, contextBucket, ledger, ablation, rng, speechProfile, cn);
                double v2m = double.NegativeInfinity; string b2n = "none";
                for (int j = 0; j < Math.Min(cn.Count, 24); j++)
                {
                    double sc = ScoreOption(sx, d, cn[j], contextBucket, ledger, wm, ablation) - 0.035;
                    if (sc > v2m) { v2m = sc; b2n = cn[j].Family.ToString(); }
                }
                sbTop.Append(c1.Family).Append(":").Append(scores[bi].ToString("0.###"))
                     .Append("+v2(").Append(b2n).Append("=").Append((singleStep ? 0.0 : v2m).ToString("0.###")).Append(") => ")
                     .Append((singleStep ? scores[bi] : scores[bi] + Gamma * v2m).ToString("0.###")).Append(" | ");
            }
            return new SoulPlanProposal
            {
                TopAlternatives = sbTop.ToString(),
                First = bestFirst,
                Second = bestSecond,
                HasSecondStep = hasSecond && (bestFirst.Family != bestSecond.Family || bestFirst.TargetStageDelta != bestSecond.TargetStageDelta || SoulBodyParam.Distance(bestFirst.Body, bestSecond.Body) > 0.1f),
                SequenceValue = bestSeqVal,
                ContinueValue = continueVal,
                Explanation = "v1=" + bestSeqVal.ToString("0.###") + " cont=" + continueVal.ToString("0.###") +
                              (singleStep ? " single-step" : " 2-step")
            };
        }

        private SoulStimulus SimulateAfter(SoulStimulus s, SoulIntentOption c1, SoulDriveState d)
        {
            SoulStimulus sn = s;
            double cueHomeH = s.CueOffsetHeights + s.StageOffsetHeights;
            double newPosH = s.StageOffsetHeights + c1.TargetStageDelta;
            double bodyH = _bodyHeightMetres;
            // Clamp simulated position to room bounds
            double loAbs = (-Math.Max(0, s.RoomLeftMetres - 0.12) / bodyH) + s.StageOffsetHeights;
            double hiAbs = (Math.Max(0, s.RoomRightMetres - 0.12) / bodyH) + s.StageOffsetHeights;
            if (newPosH < loAbs) newPosH = loAbs;
            if (newPosH > hiAbs) newPosH = hiAbs;
            sn.StageOffsetHeights = (float)newPosH;
            sn.CueOffsetHeights = (float)(cueHomeH - newPosH);
            if (c1.Family == SoulIntentFamily.AttendStimulus || c1.Family == SoulIntentFamily.InvestigateReach || c1.Family == SoulIntentFamily.ShareWonder)
                sn.NoveltyCue = s.NoveltyCue * 0.5f;
            if (c1.Family == SoulIntentFamily.AttendStimulus)
                sn.VisualGain = 0; // never count a single prediction twice
            sn.M17Declined = false;
            sn.BodyStable = true;
            sn.M17Operation = "hold";
            return sn;
        }

        private void GenerateCandidates(SoulStimulus s, SoulDriveState d, string contextBucket,
            SoulLedger ledger, SoulPlannerAblation ablation, Random rng,
            SoulSpeechSemantics.TextProfile speechProfile, List<SoulIntentOption> outList)
        {
            Func<float, float> jit = span => (float)(rng.NextDouble() * 2.0 - 1.0) * span;

            // Helper to apply learned habit preference pull to continuous parameters
            Action<SoulIntentOption> applyHabit = opt =>
            {
                if ((ablation & SoulPlannerAblation.NoLedger) != 0) { ApplyHabitToList(outList, opt); return; }
                ApplyHabitToList(outList, opt, ledger, contextBucket, d, rng);
            };

            // 1. QuietPresence variants (always available; stillness is valid)
            for (int i = 0; i < 2; i++)
            {
                var aff = SoulAffectParam.Calm();
                aff.LeanForwardDeg = 1f + d.RestNeed * 3f;
                aff.HeadNodDeg = d.RestNeed * 3f + jit(0.8f);
                aff.HeadTiltRollDeg = (float)(rng.NextDouble() - 0.5) * 3.5f;
                aff.GazeX = jit(0.25f); aff.GazeY = -0.05f + jit(0.1f);
                aff.EffortTime = 0.18f; aff.EffortWeight = 0.18f; aff.EffortFlow = 0.6f;
                aff.ExpressionKey = d.RestNeed > 0.62f ? "sleepy" : (d.Valence > 0.3f ? "happy" : "neutral");
                outList.Add(new SoulIntentOption
                {
                    Family = SoulIntentFamily.QuietPresence,
                    Body = default,
                    Affect = aff.Sanitize(),
                    SuccessKind = SoulSuccessKind.HoldAttitude,
                    ExpectedDuration = 8f + (float)rng.NextDouble() * 8f,
                    ReasonTag = "quiet_presence"
                });
            }

            // 2. SpeechEmbodied variants when speaking or user engaged
            if ((ablation & SoulPlannerAblation.NoSpeechCoupling) == 0 && (s.UserSpeaking || s.UserEngaged))
            {
                for (int i = 0; i < 4; i++)
                {
                    SoulIntentOption sp = SoulSpeechSemantics.SampleSpeechCandidate(speechProfile, d, rng, "speech_coupling");
                    applyHabit(sp);
                    outList.Add(sp);
                }
            }

            // 3. AttendStimulus toward real cue
            bool hasCue = !RequireVisibleCue || s.NoveltyCue > .02f;
            if (hasCue && (s.NoveltyCue > 0.04f || s.CuriosityCueHint(d) || d.Curiosity > 0.55f))
            {
                for (int i = 0; i < 2; i++)
                {
                    var aff = SoulAffectParam.Calm();
                    float bearing = SoulMath.Clamp(s.CueBearing + jit(0.15f), -1f, 1f);
                    aff.GazeX = SoulMath.Clamp(bearing * 0.85f, -0.95f, 0.95f);
                    aff.GazeY = SoulMath.Clamp(-s.CueHeight * 0.55f + jit(0.08f), -0.8f, 0.8f);
                    aff.ChestTwistDeg = bearing * (10f + 8f * i) + jit(3f);
                    aff.LeanForwardDeg = 2.5f + 3f * d.Curiosity + jit(1.5f);
                    aff.HeadTiltRollDeg = -bearing * 4.5f + jit(2f);
                    aff.EffortTime = 0.45f + 0.3f * d.Arousal;
                    aff.ExpressionKey = "neutral";
                    SoulBodyParam b = i == 0 ? default : new SoulBodyParam
                    {
                        Side = bearing >= 0 ? -1 : 1, Reach = 0.12f + (float)rng.NextDouble() * 0.08f,
                        Lift = 0.05f, Spread = 0.05f, Incline = 0.1f, Depth = 0.12f
                    }.Sanitize();
                    outList.Add(new SoulIntentOption
                    {
                        Family = SoulIntentFamily.AttendStimulus,
                        Body = b, Affect = aff.Sanitize(),
                        SuccessKind = SoulSuccessKind.OrientGaze,
                        ExpectedDuration = 4.5f + (float)rng.NextDouble() * 4f,
                        TargetsCue = true,
                        ReasonTag = "attend_cue"
                    });
                }
            }

            // 4. InvestigateReach variants — cue-directed and self-exploration
            float[] absCueDist = { Math.Abs(s.CueOffsetHeights) };
            for (int i = 0; i < 4; i++)
            {
                bool cueDirected = hasCue && !s.VisualOnlyCue && s.VisualId == 0 && i < 2 && (s.NoveltyCue > 0.05f || absCueDist[0] < 0.35f);
                // An isolated resident has neither a listener to gesture
                // toward nor an unobserved object in its hand. Work and
                // contact have their own measured proposals.
                if (s.UserAbsent && !cueDirected) continue;
                float dir = cueDirected ? Math.Sign(s.CueOffsetHeights == 0 ? (i % 2 == 0 ? 1 : -1) : s.CueOffsetHeights) : (rng.NextDouble() < 0.5 ? 1f : -1f);
                float reach = cueDirected
                    ? 0.50f + 0.38f * (float)rng.NextDouble()   // arm extension fraction toward cue
                    : 0.42f + 0.48f * (float)rng.NextDouble(); // free workspace exploration
                // Region-covering sampling across distinct workspace sectors (continuous random inside each sector,
                // never fixed coordinates): outward high wave, central aperture, cross-body/lower reach, wide lateral.
                float liftS, spreadS;
                if (i == 0) { liftS = 0.55f + 0.37f * (float)rng.NextDouble(); spreadS = 0.50f + 0.35f * (float)rng.NextDouble(); }
                else if (i == 1) { liftS = 0.35f + 0.40f * (float)rng.NextDouble(); spreadS = -0.15f + 0.30f * (float)rng.NextDouble(); }
                else if (i == 2) { liftS = -0.05f + 0.40f * (float)rng.NextDouble(); spreadS = -0.40f + 0.38f * (float)rng.NextDouble(); }
                else { liftS = 0.25f + 0.35f * (float)rng.NextDouble(); spreadS = 0.35f + 0.35f * (float)rng.NextDouble(); }
                var body = new SoulBodyParam
                {
                    Side = dir > 0 ? 1 : -1,
                    Reach = Math.Max(reach, i == 0 || i == 3 ? 0.52f : 0.38f),
                    Lift = liftS,
                    Spread = spreadS,
                    Pair = (i == 1 && rng.NextDouble() < 0.45) ? (0.2f + 0.3f * (float)rng.NextDouble()) : 0f,
                    Depth = 0.05f + 0.3f * (float)rng.NextDouble(),
                    Bend = 0.05f + 0.16f * (float)rng.NextDouble(),
                    Incline = 0.08f + 0.2f * (float)rng.NextDouble(),
                    Brace = 0f
                }.Sanitize();
                // Cue-directed reach toward right side: Side semantics — use positive x body target toward cue bearing
                var aff = SoulAffectParam.Calm();
                aff.GazeX = cueDirected ? SoulMath.Clamp(s.CueBearing * 0.8f, -0.9f, 0.9f) : jit(0.3f);
                aff.GazeY = jit(0.25f) + 0.15f;
                aff.LeanForwardDeg = 3.5f + 4f * reach;
                aff.ChestTwistDeg = body.Side * body.Reach * 7f;
                aff.Openness = 0.35f; aff.EffortTime = 0.4f + 0.3f * (float)rng.NextDouble();
                aff.ExpressionKey = "neutral";
                SoulIntentOption opt = new SoulIntentOption
                {
                    Family = SoulIntentFamily.InvestigateReach,
                    Body = body, Affect = aff.Sanitize(),
                    SuccessKind = SoulSuccessKind.WristReach,
                    TargetWristProgress = 0.12f + 0.26f * reach,
                    ExpectedDuration = 5.5f + (float)rng.NextDouble() * 4f,
                    TargetsCue = cueDirected,
                    ReasonTag = cueDirected ? "reach_to_cue" : "reach_explore"
                };
                applyHabit(opt);
            }

            // 5. ExpressAffect & SelfSoothe
            for (int i = 0; i < 3; i++)
            {
                float open = SoulMath.Clamp(d.Valence * 0.6f + 0.2f, -0.6f, 0.8f);
                bool bilateral = i == 2 && d.Tension < 0.45f;
                var body = new SoulBodyParam
                {
                    Side = rng.NextDouble() < 0.5 ? 1 : -1,
                    Reach = bilateral ? (0.58f + 0.3f * (float)rng.NextDouble()) : (0.32f + 0.42f * (float)rng.NextDouble()),
                    Lift = bilateral ? (0.35f + 0.32f * (float)rng.NextDouble()) : (0.2f + 0.45f * open + jit(0.1f)),
                    Spread = bilateral ? (0.08f + jit(0.12f)) : (0.1f + 0.35f * open),
                    Pair = bilateral ? (0.62f + 0.28f * (float)rng.NextDouble()) : (d.Tension > 0.4f ? 0.25f + 0.2f * (float)rng.NextDouble() : 0f),
                    Incline = 0.06f + 0.1f * d.Energy,
                    Bend = d.Valence < 0 ? -d.Valence * 0.12f : 0f
                }.Sanitize();
                var aff = SoulAffectParam.Calm();
                aff.Openness = open; aff.HeadTiltRollDeg = jit(6f);
                aff.LeanForwardDeg = 2f + open * 3f; aff.GazeX = jit(0.35f);
                aff.EffortFlow = SoulMath.Clamp01(0.65f - d.Tension * 0.3f);
                aff.ExpressionKey = d.Valence > 0.2f ? "happy" : (d.Valence < -0.25f ? "sad" : "neutral");
                outList.Add(new SoulIntentOption
                {
                    Family = SoulIntentFamily.ExpressAffect,
                    Body = body, Affect = aff.Sanitize(),
                    SuccessKind = SoulSuccessKind.HoldAttitude,
                    ExpectedDuration = 5f + (float)rng.NextDouble() * 5f,
                    ReasonTag = bilateral ? "express_aperture_two_hand" : "express_inner_affect"
                });
            }

            if (d.Tension > 0.24f || ledger.BackoffPenalty(SoulIntentFamily.InvestigateReach, s.TimeSec) > 0.1f)
            {
                var body = new SoulBodyParam
                {
                    Side = 1, Reach = 0.2f + (float)rng.NextDouble() * 0.1f, Lift = 0.04f,
                    Spread = -0.08f, Pair = 0.38f + 0.2f * (float)rng.NextDouble(), Incline = 0.06f
                }.Sanitize();
                var aff = SoulAffectParam.Calm();
                aff.Openness = -0.2f; aff.EffortFlow = 0.72f; aff.EffortWeight = 0.2f; aff.HeadNodDeg = 2.5f;
                aff.ExpressionKey = "neutral";
                outList.Add(new SoulIntentOption
                {
                    Family = SoulIntentFamily.SelfSoothe, Body = body, Affect = aff.Sanitize(),
                    SuccessKind = SoulSuccessKind.HoldAttitude, ExpectedDuration = 6f + (float)rng.NextDouble() * 4f,
                    ReasonTag = "self_soothe_after_stress"
                });
            }

            // 5b. ShareWonder (novel finding worth sharing aloud) & ApproachUser (warm gentle greeting inclination)
            if (!s.UserAbsent && !s.VisualOnlyCue && s.VisualId == 0 && s.NoveltyCue > 0.35f && s.UserFlow < 0.4f && d.Energy > 0.45f)
            {
                for (int i = 0; i < 2; i++)
                {
                    var body = new SoulBodyParam
                    {
                        Side = s.CueOffsetHeights >= 0 ? 1 : -1,
                        Reach = 0.42f + 0.3f * (float)rng.NextDouble() + i * 0.05f,
                        Lift = 0.3f + 0.3f * (float)rng.NextDouble(),
                        Spread = 0.08f + 0.12f * (float)rng.NextDouble(),
                        Pair = 0f, Depth = 0.12f, Bend = 0.06f, Incline = 0.12f
                    }.Sanitize();
                    var aff = SoulAffectParam.Calm();
                    aff.GazeX = SoulMath.Clamp(s.CueBearing * 0.7f, -0.85f, 0.85f);
                    aff.GazeY = SoulMath.Clamp(-s.CueHeight * 0.35f, -0.6f, 0.6f);
                    aff.HeadTiltRollDeg = (i == 0 ? -1f : 1f) * (3f + (float)rng.NextDouble() * 3f);
                    aff.LeanForwardDeg = 4f; aff.Openness = 0.55f; aff.ExpressionKey = "happy";
                    aff.EffortTime = 0.55f;
                    outList.Add(new SoulIntentOption
                    {
                        Family = SoulIntentFamily.ShareWonder, Body = body, Affect = aff.Sanitize(),
                        SuccessKind = SoulSuccessKind.WristReach, TargetWristProgress = 0.13f + 0.2f * body.Reach,
                        ExpectedDuration = 6.5f, TargetsCue = true, ReasonTag = "share_wonder"
                    });
                }
            }
            if (!s.UserAbsent && d.Social > 0.56f && d.Warmth > 0.42f && s.UserFlow < 0.35f)
            {
                var body = new SoulBodyParam
                {
                    Side = 1, Reach = 0.3f + 0.2f * (float)rng.NextDouble(),
                    Lift = 0.24f + 0.2f * (float)rng.NextDouble(), Spread = 0.12f, Pair = 0f, Incline = 0.1f
                }.Sanitize();
                var aff = SoulAffectParam.Calm();
                aff.HeadTiltRollDeg = 5.5f + jit(1.5f); aff.GazeX = jit(0.12f); aff.GazeY = 0.04f;
                aff.LeanForwardDeg = 3.5f; aff.Openness = 0.5f; aff.ExpressionKey = "smile";
                outList.Add(new SoulIntentOption
                {
                    Family = SoulIntentFamily.ApproachUser, Body = body, Affect = aff.Sanitize(),
                    SuccessKind = SoulSuccessKind.HoldAttitude, ExpectedDuration = 6f + (float)rng.NextDouble() * 3f,
                    ReasonTag = "approach_warm_presence"
                });
            }

            // 6. RestSettle when fatigued or restful
            if (d.Energy < 0.72f || d.RestNeed > 0.38f)
            {
                var body = new SoulBodyParam
                {
                    Side = rng.NextDouble() < 0.5 ? 1 : -1,
                    Reach = 0.16f + 0.1f * (float)rng.NextDouble(),
                    Lift = -0.22f + 0.12f * (float)rng.NextDouble(),
                    Spread = -0.04f, Pair = 0.22f + 0.25f * (float)rng.NextDouble(),
                    Bend = 0.14f + 0.14f * (float)rng.NextDouble(),
                    Incline = 0.12f + 0.14f * (float)rng.NextDouble()
                }.Sanitize();
                var aff = SoulAffectParam.Calm();
                aff.HeadNodDeg = 3f + d.RestNeed * 3f; aff.EffortTime = 0.12f; aff.EffortWeight = 0.18f;
                aff.EffortFlow = 0.75f; aff.Openness = -0.25f; aff.ExpressionKey = "sleepy";
                outList.Add(new SoulIntentOption
                {
                    Family = SoulIntentFamily.RestSettle, Body = body, Affect = aff.Sanitize(),
                    SuccessKind = SoulSuccessKind.HoldAttitude, ExpectedDuration = 10f + (float)rng.NextDouble() * 8f,
                    ReasonTag = "rest_homeostasis"
                });
            }

            // A measured view has its own route planner. A projected
            // horizontal coordinate is not a destination on the ground.
            if (s.VisualId > 0) return;

            // 7. Spatial Reposition candidates — bounded by real room geometry & BFS topological reachability
            ComputeRoomBoundsHeights(s, _bodyHeightMetres, out double minDH, out double maxDH);
            double cueDeltaTarget = s.CueOffsetHeights; // move toward cue's horizontal position
            double[] desiredDeltas =
            {
                Math.Abs(cueDeltaTarget) > 0.22f ? SoulMath.Clamp(cueDeltaTarget, minDH, maxDH) : 0,
                SoulMath.Clamp(-0.75f + jit(0.3f), (float)minDH, (float)maxDH),
                SoulMath.Clamp(0.75f + jit(0.3f), (float)minDH, (float)maxDH),
                SoulMath.Clamp(s.CueBearing * 0.55f, (float)minDH, (float)maxDH)
            };
            foreach (double rawDelta in desiredDeltas)
            {
                double delta = Math.Max(minDH, Math.Min(maxDH, rawDelta));
                if (Math.Abs(delta) < 0.24) continue;
                // Topological BFS reachability check on free stage (blocked intervals empty here; boundaries explicit)
                if (!IsTopologicallyReachable(0, delta, minDH, maxDH, 0.45, 0.1)) continue;
                double hop = FindFirstHopDelta(0, delta, minDH, maxDH, 0.65, 0.1);
                if (double.IsNaN(hop) || Math.Abs(hop) < 0.22) continue;
                var aff = SoulAffectParam.Calm();
                aff.GazeX = SoulMath.Clamp(Math.Sign(hop) * 0.45f, -0.8f, 0.8f);
                aff.LeanForwardDeg = 3f; aff.ExpressionKey = "neutral"; aff.EffortTime = 0.38f;
                outList.Add(new SoulIntentOption
                {
                    Family = SoulIntentFamily.Reposition,
                    Body = default,
                    Affect = aff.Sanitize(),
                    SuccessKind = SoulSuccessKind.RelocateStage,
                    TargetStageDelta = (float)hop,
                    ExpectedDuration = 5f + Math.Abs((float)hop) * 6f,
                    ReasonTag = Math.Abs(delta - hop) > 0.12 ? "reposition_first_hop_of_detour" : "reposition_near_cue"
                });
            }
        }

        private static void ApplyHabitToList(List<SoulIntentOption> list, SoulIntentOption opt,
            SoulLedger ledger = null, string bucket = null, SoulDriveState d = default, Random rng = null)
        {
            if (ledger != null && opt.Family != SoulIntentFamily.QuietPresence && opt.Family != SoulIntentFamily.SpeechEmbodied)
            {
                int visits;
                SoulBodyParam pref;
                ledger.HabitQuality(bucket, opt.Family, out visits, out pref);
                if (visits >= 2)
                    opt.Body = SoulBodyParam.Interpolate(opt.Body, pref, (float)Math.Min(0.22, 0.04 * visits)).Sanitize();
            }
            list.Add(opt);
        }

        public double ScoreOption(SoulStimulus s, SoulDriveState d, SoulIntentOption opt,
            string contextBucket, SoulLedger ledger, SoulWorldModel wm, SoulPlannerAblation ablation)
        {
            SoulWorldModel.Prediction pred;
            if ((ablation & SoulPlannerAblation.NoWorldModel) != 0)
            {
                pred = new SoulWorldModel.Prediction { ExpectedProgress = 0.68, ExpectedCost = 0.2, BlockRisk = 0.08, Uncertainty = 0.5 };
            }
            else
            {
                pred = wm.Predict(s, opt, d.Energy);
            }

            // A verified palm work targets the measured palm, not the cursor. Ordinary
            // investigation and room locomotion still reason about the desktop cue.
            double cueAbs = Math.Abs(opt.Work != null ? s.WorkPalmOffsetHeights ?? s.CueOffsetHeights : s.CueOffsetHeights);
            // Horizontal wrist reach envelope in body heights (~0.32 body heights comfortably reachable)
            float rangeFactor = SoulMath.Clamp01((0.62f - (float)cueAbs) / 0.32f);
            double intrinsic;
            switch (opt.Family)
            {
                case SoulIntentFamily.QuietPresence:
                    intrinsic = 0.34 + 0.42 * s.UserFlow + 0.24 * d.RestNeed + 0.16 * (1 - d.Energy)
                                - 0.2 * d.Curiosity - 0.14 * d.Social - 0.24 * s.NoveltyCue;
                    break;
                case SoulIntentFamily.AttendStimulus:
                    intrinsic = 0.2 + 0.5 * s.NoveltyCue + 0.2 * d.Curiosity - 0.2 * s.UserFlow;
                    if (s.VisualId > 0) intrinsic += d.Curiosity * Math.Min(.5,4 * s.VisualGain);
                    break;
                case SoulIntentFamily.InvestigateReach:
                    intrinsic = 0.16 + 0.4 * d.Curiosity + 0.2 * s.NoveltyCue
                                - 0.3 * (1 - d.Energy) - 0.25 * s.UserFlow;
                    break;
                case SoulIntentFamily.Reposition:
                    intrinsic = 0.06 + 0.08 * d.Curiosity - 0.22 * s.UserFlow + 0.04 * Math.Min(1.0, cueAbs);
                    break;
                case SoulIntentFamily.ApproachUser:
                    intrinsic = 0.18 + 0.35 * d.Social + 0.2 * d.Warmth - 0.2 * s.UserFlow;
                    break;
                case SoulIntentFamily.ExpressAffect:
                    intrinsic = 0.2 + 0.24 * d.Arousal + 0.16 * Math.Abs(d.Valence) - 0.15 * s.UserFlow;
                    break;
                case SoulIntentFamily.SelfSoothe:
                    intrinsic = 0.16 + 0.42 * d.Tension + 0.2 * d.RestNeed;
                    break;
                case SoulIntentFamily.RestSettle:
                    intrinsic = 0.12 + 0.42 * d.RestNeed + 0.42 * (1 - d.Energy) - 0.16 * d.Curiosity;
                    break;
                case SoulIntentFamily.ShareWonder:
                    // Sharing wonder is proportional to how genuinely novel the current cue still is.
                    intrinsic = 0.06 + 0.52 * s.NoveltyCue + 0.22 * d.Social * s.NoveltyCue - 0.32 * s.UserFlow;
                    break;
                case SoulIntentFamily.SpeechEmbodied:
                    intrinsic = (s.UserSpeaking || s.UserEngaged) ? 0.74 + 0.16 * d.Arousal : 0.06;
                    break;
                default:
                    intrinsic = 0.2;
                    break;
            }

            // If cue is geometrically unreachable even with reposition (outside bounds), gate unreachable locomotion:
            if (opt.Family == SoulIntentFamily.Reposition && opt.TargetStageDelta != 0)
            {
                ComputeRoomBoundsHeights(s, _bodyHeightMetres, out double minDH, out double maxDH);
                double targetAfter = opt.TargetStageDelta;
                if (targetAfter < minDH - 1e-4 || targetAfter > maxDH + 1e-4) intrinsic = -1.0;
            }

            double costW = 0.42 + 0.7 * (1 - d.Energy) + 0.3 * d.RestNeed;
            double riskW = 0.55 + 0.5 * d.Tension;
            // Geometric/spatial affordance is gated by topology and measured geometry, not by arm-progress prior:
            // - cue-directed reach bonus scales with remaining gap within wrist envelope;
            // - reposition toward out-of-reach cue is rewarded by real gap closed toward reach envelope.
            double spatialTerm = 0.0;
            if (opt.Family == SoulIntentFamily.InvestigateReach && opt.TargetsCue)
                spatialTerm += 0.62 * rangeFactor - 0.34 * (1.0 - rangeFactor);
            else if (opt.Family == SoulIntentFamily.Reposition)
            {
                double cAbs = Math.Abs(s.CueOffsetHeights);
                double afterAbs = Math.Abs(s.CueOffsetHeights - opt.TargetStageDelta);
                double closed = Math.Max(0.0, cAbs - afterAbs);
                bool towardCue = cAbs > 0.15 && Math.Sign(opt.TargetStageDelta) == Math.Sign(s.CueOffsetHeights);
                if (towardCue) spatialTerm += 0.95 * closed * (0.35 + 0.65 * d.Curiosity) * (0.4 + 0.6 * s.NoveltyCue);
            }
            double net = intrinsic * (0.4 + 0.6 * pred.ExpectedProgress)
                         - pred.ExpectedCost * costW - pred.BlockRisk * riskW + spatialTerm;

            if ((ablation & SoulPlannerAblation.NoLedger) == 0)
            {
                int visits;
                SoulBodyParam pref;
                double hq = ledger.HabitQuality(contextBucket, opt.Family, out visits, out pref);
                net += (hq - 0.5) * 0.32;
                // One exposure can be visible in both channels. Charge it
                // once and leave work, contact and looking unaffected.
                float sat = ledger.Satiation(opt.Body, s.TimeSec);
                if (opt.SuccessKind == SoulSuccessKind.HoldAttitude && opt.Work == null)
                    sat = Math.Max(sat,ledger.OpeningSatiation(opt.Affect.Openness, s.TimeSec));
                net -= sat * 0.26;
                net -= ledger.BackoffPenalty(opt.Family, s.TimeSec) * 0.5;

                // Active commitments from promises modify utility softly (not hardcoded switch)
                foreach (var c in ledger.Commitments)
                {
                    if (c.Fulfilled || c.ExpiresSec <= s.TimeSec) continue;
                    if (c.ConditionKind == "QuietFlowStay" && s.UserFlow > 0.45f)
                    {
                        if (opt.Family == SoulIntentFamily.QuietPresence) net += 0.32;
                        else if (opt.Family == SoulIntentFamily.Reposition || opt.Family == SoulIntentFamily.InvestigateReach) net -= 0.2;
                    }
                    else if (c.ConditionKind == "GentleCompany" && !s.UserSpeaking)
                    {
                        if (opt.Family == SoulIntentFamily.ExpressAffect || opt.Family == SoulIntentFamily.AttendStimulus) net += 0.12;
                    }
                }
            }

            net += 0.06 * pred.Uncertainty * d.Curiosity * (1 - s.UserFlow);
            net += opt.OpenThreadScoreBonus; // bounded open-loop pull from real unfinished progress; never forces selection
            // Preserve the existing SubmitWish tie-break for locally offered work too.
            if (opt.FromLlmWish || opt.Work != null) net += 0.03;
            return net;
        }
    }

    public static class SoulStimulusExt
    {
        public static bool CuriosityCueHint(this SoulStimulus s, SoulDriveState d) => s.NoveltyCue > 0.12f && d.Curiosity > 0.35f;
    }
}
