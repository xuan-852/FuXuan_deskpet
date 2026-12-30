#if UNITY_EDITOR || FX_DAILY
using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M4;
using FuXuanPet.StarArray;
using H = UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    StarArrayHost _starArray;

    // Isolated FX_DAILY Player entry only: explicit FX_STAR_ARRAY=1, test mode,
    // and directory strictly matching the isolated FU_XUAN_DATA profile in scratch.
    void AttachStarArrayStage()
    {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        try
        {
            if (Environment.GetEnvironmentVariable("FX_STAR_ARRAY") != "1" ||
                !DataPathConfig.IsTestMode || _bodyPoseCommit == null) return;
            string dir = Environment.GetEnvironmentVariable("FX_STAR_ARRAY_DIR");
            if (string.IsNullOrWhiteSpace(dir)) return;
            string full = Path.GetFullPath(dir);
            if (!full.StartsWith(@"E:\FuXuanLab\scratch\", StringComparison.OrdinalIgnoreCase)) return;
            if (!string.Equals(full, DailyMotion.Profile, StringComparison.OrdinalIgnoreCase)) return;
            for (var d = new DirectoryInfo(full); d != null; d = d.Parent)
                if ((d.Attributes & FileAttributes.ReparsePoint) != 0) return;
            if (_starArray != null) return;
            _starArray = new StarArrayHost(this, full);
            _bodyPoseCommit.RegisterLayer(_starArray, FxPose.Role.StarArray);
        }
        catch (Exception err)
        {
            Debug.LogWarning("[StarArray] stage unavailable: " + err);
            _starArray = null;
        }
#endif
    }

    void TickStarArray(float dt)
    {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        _starArray?.Tick(dt);
#endif
    }

    void DisposeStarArray()
    {
#if UNITY_EDITOR || FX_DAILY
        if (_starArray == null) return;
        try { _bodyPoseCommit?.UnregisterLayer(_starArray); } catch { }
        _starArray.Dispose();
        _starArray = null;
#endif
    }

    sealed partial class StarArrayHost : IPoseLayer
    {
        readonly Model3DRenderer r;
        readonly StarArraySwarmEngine engine;
        readonly StarArrayRenderer view;
        readonly string inputPath, ackPath, csvPath;
        readonly UTF8Encoding utf8NoBom = new UTF8Encoding(false);

        long lastEpoch = -1, lastReadSeq, ackSeq = -1;
        int lastAckRevision = -1;
        string lastAckRow;
        DateTime observedStamp;
        double nextPoll, nextCsv, nextLog;
        float leftWeight, rightWeight, clock;
        long lastReportedEpoch = -1;
        string lastReportedCode;

        public int Order => 14;

        public StarArrayHost(Model3DRenderer owner, string dir)
        {
            r = owner;
            long initialEpoch = owner._screenAttention != null ? owner._screenAttention.CurrentControl.Epoch : 0;
            engine = new StarArraySwarmEngine(initialEpoch);
            view = new StarArrayRenderer(FuXuan3DDefaults.ModelLayer);
            inputPath = Path.Combine(dir, "array.json");
            ackPath = Path.Combine(dir, "stage.txt");
            csvPath = Path.Combine(dir, "star-array-telemetry.csv");
            try
            {
                File.WriteAllText(csvPath,
                    "t,epoch,seq,revision,phase,motif,palette,kindle,weave,coreReveal,active,target,spread,maxStep," +
                    "palmDx,palmDy,palmDz,engaged,visible,holdHandBack,preempts,withdrawAborts,fcX,fcY,fcZ\n", utf8NoBom);
            }
            catch (Exception e) { Debug.LogWarning("[StarArray] csv init failed " + e.GetType().Name); }
            InitNamePose();
            lastEpoch = initialEpoch;
            Report(initialEpoch, engine.Revision, view.Ready ? "READY" : "NO_SHADER", 0);
        }

        void Report(long epoch, int revision, string code, long seq)
        {
            long useSeq = seq > 0 ? seq : engine.LastSeq;
            string row = string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} {3}", epoch, useSeq, revision, code);
            lastReportedEpoch = epoch;
            lastReportedCode = code;
            ackSeq = useSeq;
            lastAckRevision = revision;
            if (string.Equals(row, lastAckRow, StringComparison.Ordinal)) return;
            lastAckRow = row;
            try { File.WriteAllText(ackPath, row); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Debug.Log($"[StarArray] {row} at={Time.realtimeSinceStartupAsDouble:F3}");
        }

        void ReadInput(double now, long epoch, bool busy)
        {
            if (!File.Exists(inputPath)) return;
            DateTime stamp = File.GetLastWriteTimeUtc(inputPath);
            if (stamp == observedStamp) return;
            StarArrayCommand p;
            string raw;
            using (var stream = new FileStream(inputPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (stream.Length < 2 || stream.Length > StarArrayContract.MaxPacketBytes)
                { observedStamp = stamp; return; }
                using var reader = new StreamReader(stream, Encoding.UTF8);
                raw = reader.ReadToEnd();
                p = JsonUtility.FromJson<StarArrayCommand>(raw);
            }
            observedStamp = stamp;
            if (p == null || p.seq <= lastReadSeq || (busy && p.action != "flow-on")) return;
            long ms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (p.stamp < ms - 3000 || p.stamp > ms + 300)
            { lastReadSeq = p.seq; Report(epoch, engine.Revision, "STALE", p.seq); return; }
            if (NameCommand(p, raw, epoch, now)) return;
            if (ReadLifeCommand(p, epoch, now)) return;
            if (ReviewWorkCommand(p, epoch, now)) return;
            lastReadSeq = p.seq;

            if (p.action == "recall")
            {
                if (!BeginRecall(p, epoch, now, out string rejection))
                    Report(epoch, engine.Revision, rejection, p.seq);
                return;
            }
            if (!engine.ApplyCommand(p, epoch, now, out string code))
            { Report(epoch, engine.Revision, code, p.seq); return; }

            if (p.action != "touch") { interrupted = null; StopRecall(null); }
            Report(epoch, engine.Revision, "OK", p.seq);
        }

        public void Tick(float rawDt)
        {
            float dt = Mathf.Clamp(rawDt, 0.0005f, 0.055f);
            double now = Time.realtimeSinceStartupAsDouble;
            clock += dt;

            if (r._screenAttention == null || !r.M17Active)
            {
                ClearName("INTERRUPTED");
                StopRecall("INTERRUPTED");
                if (r._animator != null)
                    engine.Step(dt, MeasureHand(false), now,
                        r._screenAttention != null ? r._screenAttention.CurrentControl.Epoch : engine.Epoch);
                return;
            }

            var token = r._screenAttention.CurrentControl;
            bool busy = token.Authority != ControlAuthority.Autonomous || UserOccupied() ||
                r._pet.isDragging || r._motion.HasPhysicalControl;

            if (token.Epoch != lastEpoch)
            {
                OnControlChange(token.Authority, now);
                lastEpoch = token.Epoch;
                engine.Preempt(token.Epoch, now);
                Report(token.Epoch, engine.Revision, "PREEMPT", engine.LastSeq);
            }

            if (busy || r._pet.isPaused || !view.Ready) StopRecall("INTERRUPTED");
            if ((!busy || lifeRequested) && view.Ready && now >= nextPoll)
            {
                nextPoll = now + 0.04;
                try { ReadInput(now, token.Epoch, busy); }
                catch (IOException) { }
                catch (ArgumentException) { Report(token.Epoch, engine.Revision, "INVALID_JSON", engine.LastSeq); }
                catch (UnauthorizedAccessException) { }
            }

            PollLife(now, token.Epoch, busy);
            PollRecall(now);
            StarHandState hand = MeasureHand(!busy);
            PollName(now, busy, hand);
            engine.Step(dt, hand, now, token.Epoch);
            Vector3 viewDir = r._overlayCamera != null ? r._overlayCamera.transform.forward : Vector3.forward;
            view.Render(engine, viewDir, dt, DepartingLine(now));
            RecordName(now, hand);
            RecordInkMotion(now, hand);
            if (liveRecall != null && !engine.ShowingMemory) StopRecall("WITHDRAWN");

            var s = engine.State;
            if (busy && s.Phase != StarArrayPhase.Idle)
            {
                if (lastReportedCode != "BUSY" || lastReportedEpoch != token.Epoch)
                    Report(token.Epoch, engine.Revision, "BUSY", engine.LastSeq);
            }
            else if (!busy && view.Ready && lastReportedCode == "BUSY" && s.Phase != StarArrayPhase.Idle)
            {
                Report(token.Epoch, engine.Revision, "RESUME", engine.LastSeq);
            }

            if (now >= nextCsv)
            {
                nextCsv = now + 0.1;
                WriteCsv(now, hand, busy);
                RecordRecall(now, hand);
            }
            if (now >= nextLog)
            {
                nextLog = now + 0.5;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "[StarArray] t={0:F2} phase={1} motif={2} kindle={3:F2} weave={4:F2} active={5} spread={6:F3} core={7:F2} lift={8:F3} eng={9} epoch={10} rev={11}",
                    now, s.Phase, s.Motif, s.KindleCharge, s.WeaveProgress, s.ActiveCount, s.MeanSpread,
                    s.CoreReveal, hand.Palm.y - hand.Chest.y, hand.Engaged, token.Epoch, engine.Revision));
            }
        }

        StarHandState MeasureHand(bool allowEngaged)
        {
            var anim = r._animator;
            if (anim == null)
                return new StarHandState { Visible = false, Engaged = false };
            Vector3 chest = anim.GetBoneTransform(H.Chest).position;
            Vector3 head = anim.GetBoneTransform(H.Head).position;
            Vector3 wristL = anim.GetBoneTransform(H.LeftHand).position;
            Vector3 wristR = anim.GetBoneTransform(H.RightHand).position;
            M21Hand left = M21Hand.Read(anim, Vector3.zero, wristL, true);
            M21Hand right = M21Hand.Read(anim, Vector3.zero, wristR, false);
            Vector3 palm = left.Active ? Vector3.Lerp(wristL, left.Knuckle, 0.84f) : wristL;
            float lift = palm.y - chest.y;
            // Same measured engagement criterion as PalmStudy: palm lifted above hanging sleeve and in front of chest.
            bool engaged = allowEngaged && left.Active && lift > -0.235f && palm.z < chest.z - 0.09f;
            Transform indexDistal = anim.GetBoneTransform(H.RightIndexDistal);
            Vector3 indexTip = right.Active ? right.Index : (indexDistal != null ? indexDistal.position : wristR + Vector3.back * 0.04f);
            bool visible = !SystemTrayManager.LifeHidden && r._overlayDrawRect.width > 1f;
            return new StarHandState
            {
                Chest = chest, Head = head, Palm = palm, IndexTip = indexTip,
                Engaged = engaged, Visible = visible
            };
        }

        void WriteCsv(double now, StarHandState h, bool busy)
        {
            var s = engine.State;
            var ic = CultureInfo.InvariantCulture;
            string row = string.Format(ic,
                "{0:F3},{1},{2},{3},{4},{5},{6},{7:F4},{8:F4},{9:F4},{10},{11},{12:F4},{13:F5},{14:F4},{15:F4},{16:F4},{17},{18},{19},{20},{21},{22:F4},{23:F4},{24:F4}\n",
                now, s.Epoch, s.LastSeq, s.Revision, (int)s.Phase, (int)s.Motif, (int)s.Palette,
                s.KindleCharge, s.WeaveProgress, s.CoreReveal, s.ActiveCount, s.TargetCount, s.MeanSpread, s.MaxMoteStep,
                h.Palm.x - h.Chest.x, h.Palm.y - h.Chest.y, h.Palm.z - h.Chest.z,
                h.Engaged ? 1 : 0, (h.Visible && !busy) ? 1 : 0, engine.HoldHandBack ? 1 : 0,
                s.PreemptCount, s.WithdrawalAbortedCount,
                s.FormationCenter.x, s.FormationCenter.y, s.FormationCenter.z);
            try { File.AppendAllText(csvPath, row, utf8NoBom); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public void ApplyPose(PoseFrame f)
        {
            if (f == null || r._screenAttention == null) return;
            float dt = Mathf.Clamp(Time.deltaTime, 0.0005f, 0.055f);
            var token = r._screenAttention.CurrentControl;
            bool canPose = r.M17Active && !r._pet.isDragging && !r._motion.HasPhysicalControl &&
                token.Authority == ControlAuthority.Autonomous;

            if (ApplyNamePose(f, canPose, token.Authority, dt)) return;
            var phase = engine.Phase;
            float targetLeft = 0f, targetRight = 0f;
            if (canPose && phase != StarArrayPhase.Idle && phase != StarArrayPhase.Releasing && phase != StarArrayPhase.Preempted)
            {
                targetLeft = engine.HoldHandBack ? 0f : (phase == StarArrayPhase.Sustaining ? 0.90f : 0.96f);
                targetRight = 0.86f;
            }
            leftWeight = Mathf.MoveTowards(leftWeight, targetLeft, dt * 1.55f);
            rightWeight = Mathf.MoveTowards(rightWeight, targetRight, dt * 1.55f);
            if (rightWeight < 0.01f || !canPose) followingInk = false;
            if ((leftWeight < 0.01f && rightWeight < 0.01f) || !canPose) return;
            if (!f.HasBone(H.LeftUpperArm) || !f.HasBone(H.RightUpperArm)) return;

            Vector3 P(H b) => f.WorldMatrix(b).GetColumn(3);
            Vector3 chest = P(H.Chest);
            Vector3 leftSupportGoal = chest + new Vector3(0.235f, -0.015f + 0.008f * Mathf.Sin(clock * 1.6f), -0.295f);

            if (leftWeight > 0.01f)
            {
                float w = Mathf.SmoothStep(0f, 1f, leftWeight);
                // Palm cupped upward/inward beneath the floating mandala (PalmStudy along convention)
                SolveArm(f, true, leftSupportGoal, new Vector3(0.82f, 0.18f, -0.54f).normalized, w);
            }

            if (rightWeight > 0.01f)
            {
                Vector3 goal;
                float weaveP = engine.State.WeaveProgress;
                if (phase == StarArrayPhase.Kindling)
                {
                    goal = leftSupportGoal + new Vector3(-0.055f, 0.078f, -0.035f);
                }
                else if (phase == StarArrayPhase.Condensing)
                {
                    goal = leftSupportGoal + new Vector3(-0.045f, 0.13f + 0.02f * Mathf.Sin(clock * 2f), -0.05f);
                }
                else if (engine.Motif == StarMotif.AstralSpire)
                {
                    // Vertical conductor sweep rising with the spire growth
                    float u = phase == StarArrayPhase.Weaving ? weaveP : (0.5f + 0.5f * Mathf.Sin(clock * 0.8f));
                    goal = engine.FormationCenter + new Vector3(0.07f, Mathf.Lerp(-0.06f, 0.12f, u) - 0.08f, 0.05f);
                }
                else
                {
                    // Gesture phase coupled to weave progress, tracing the inner-left rim of the mandala
                    float angle = phase == StarArrayPhase.Weaving
                        ? weaveP * Mathf.PI * 3.2f + 0.6f
                        : clock * 0.95f + 2.2f;
                    Vector3 center = engine.FormationCenter;
                    float rimR = Mathf.Max(0.12f, engine.WorldRadius * 0.74f);
                    goal = new Vector3(center.x - rimR, center.y, center.z) +
                        new Vector3(Mathf.Cos(angle) * 0.055f, Mathf.Sin(angle) * 0.105f, 0.045f);
                }
                goal = FollowInkGoal(goal, chest, dt);
                float w = Mathf.SmoothStep(0f, 1f, rightWeight);
                Vector3 along = (goal - chest + new Vector3(0f, 0.04f, -0.08f)).normalized;
                SolveArm(f, false, goal, along, w);
            }

            // Gentle head/chest gaze toward formation focus (same axis convention as StarView.Orient).
            float gazeGain = Mathf.Max(leftWeight, rightWeight);
            if (gazeGain > 0.05f && f.HasBone(H.Head) && f.HasBone(H.Neck))
            {
                Vector3 headPos = P(H.Head);
                Vector3 direction = engine.FormationCenter - headPos;
                if (direction.sqrMagnitude > 1e-4f)
                {
                    Vector3 headAxis = f.WorldRotation(H.Head) * Vector3.back;
                    Vector3 actual = f.WorldRotation(H.Head) * Vector3.back;
                    float desiredYaw = Mathf.Clamp(Mathf.Atan2(-direction.x, -direction.z) * Mathf.Rad2Deg, -30f, 30f);
                    float heading = Mathf.Atan2(-actual.x, -actual.z) * Mathf.Rad2Deg;
                    float elevation = Mathf.Asin(Mathf.Clamp(direction.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
                    float tilt = Mathf.Asin(Mathf.Clamp(headAxis.y, -1f, 1f)) * Mathf.Rad2Deg;
                    float yaw = Mathf.Clamp(Mathf.DeltaAngle(heading, desiredYaw) * 0.45f, -20f, 20f) * gazeGain;
                    float pitch = Mathf.Clamp((elevation * 0.4f - tilt * 0.5f) * 0.5f, -10f, 10f) * gazeGain;
                    f.AddWorldRotation(H.Chest, Vector3.up, yaw * 0.22f);
                    f.AddWorldRotation(H.Neck, Vector3.up, yaw * 0.25f);
                    f.AddWorldRotation(H.Head, Vector3.up, yaw * 0.36f);
                    f.AddWorldRotation(H.Head, Quaternion.Euler(0f, heading + yaw, 0f) * Vector3.right, pitch * 0.35f);
                }
            }
        }

        void SolveArm(PoseFrame f, bool left, Vector3 point, Vector3 desiredAlong, float weight)
        {
            H arm = left ? H.LeftUpperArm : H.RightUpperArm;
            H elbow = left ? H.LeftLowerArm : H.RightLowerArm;
            H wrist = left ? H.LeftHand : H.RightHand;
            H finger = left ? H.LeftMiddleProximal : H.RightIndexDistal;
            if (!f.HasBone(finger)) return;
            Vector3 P(H b) => f.WorldMatrix(b).GetColumn(3);
            Vector3 start = P(arm), joint = P(elbow), end = P(wrist);
            Vector3 ray = P(finger) - end;
            if (!left) ray += 0.5f * (P(finger) - P(H.RightIndexIntermediate));
            else ray *= 0.84f;
            if (ray.sqrMagnitude < 1e-6f) return;
            Quaternion q = Quaternion.FromToRotation(ray, desiredAlong);
            if (left && f.HasBone(H.LeftLittleProximal))
            {
                var fan = q * (P(H.LeftIndexProximal) - P(H.LeftLittleProximal));
                var up = Vector3.Cross(desiredAlong, fan);
                if (up.sqrMagnitude > 1e-6f)
                {
                    up.Normalize();
                    float twist = Mathf.Clamp(Vector3.SignedAngle(up, Vector3.up, desiredAlong), -50f, 50f);
                    q = Quaternion.AngleAxis(twist * 0.6f, desiredAlong) * q;
                }
            }
            float span = (start - joint).magnitude + (joint - end).magnitude;
            Vector3 goal = start + Vector3.ClampMagnitude(point - q * ray - start, 0.965f * span);
            Quaternion wristRot = Quaternion.Slerp(f.WorldRotation(wrist), q * f.WorldRotation(wrist), weight * (left ? 0.92f : 0.78f));
            Vector3 pole = new Vector3(left ? 0.42f : -0.42f, -1f, 0.12f);
            f.SolveTwoBone(arm, elbow, wrist, goal, pole, weight, wristRot);
        }

        public void Dispose()
        {
            StopRecall(null);
            try { view.Dispose(); } catch { }
        }
    }
}
#endif
