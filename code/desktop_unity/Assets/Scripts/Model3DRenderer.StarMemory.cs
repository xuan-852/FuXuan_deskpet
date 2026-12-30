#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FuXuanPet.Core.M0;
using FuXuanPet.StarArray;
using Newtonsoft.Json.Linq;
using UnityEngine;

public partial class Model3DRenderer
{
    // Upper layers may select an existing event, never push target geometry.
    // A pause discards the selection. Resuming requires a fresh epoch/identity check.
    public bool TryShowPalmMemory(string role, int characterEpoch, string eventId, string receipt, long controlEpoch)
    {
        return _starArray != null &&
            _starArray.SelectMemory(role, characterEpoch, eventId, receipt, controlEpoch);
    }

    public void PausePalmMemory() => _starArray?.DismissWork();

    // Session-local, offered only after a direct call interrupted a verified display.
    // A planner may decline or ignore it. The reference grants no read or display rights.
    public sealed class PalmWorkReference
    {
        public readonly string Role, EventId, Receipt;
        public readonly int CharacterEpoch;
        internal readonly double Until;

        internal PalmWorkReference(StarArrayCommand c, double until)
        {
            Role = c.characterId;
            CharacterEpoch = c.characterEpoch;
            EventId = c.eventId;
            Receipt = c.receipt;
            Until = until;
        }
    }

    public PalmWorkReference InterruptedPalmWork => _starArray?.Interrupted;
    public bool TryResumePalmMemory(PalmWorkReference work, long controlEpoch) =>
        work != null && work == InterruptedPalmWork &&
        TryShowPalmMemory(work.Role, work.CharacterEpoch, work.EventId, work.Receipt, controlEpoch);

    sealed partial class StarArrayHost
    {
        StarArrayCommand pendingRecall, liveRecall, departingRecall;
        PalmWorkReference interrupted;

        public PalmWorkReference Interrupted
        {
            get
            {
                if (interrupted != null && (Time.realtimeSinceStartupAsDouble >= interrupted.Until ||
                    PetMemory.Instance == null || !PetMemory.Instance.IsWritebackCurrent(
                        interrupted.Role, interrupted.CharacterEpoch))) interrupted = null;
                return interrupted;
            }
        }

        public void DismissWork()
        {
            interrupted = null;
            CancelLife();
            StopRecall("PAUSED");
        }

        void OnControlChange(ControlAuthority authority, double now)
        {
            if (authority == ControlAuthority.UserDirectCall && liveRecall != null &&
                pendingRecall == null && now < expires && engine.ShowingMemory)
                interrupted = new PalmWorkReference(liveRecall, now + 15);
            else if (authority == ControlAuthority.UserGrab)
                interrupted = null;
            ClearName("PREEMPT");
            SuspendLife(authority, now);
            StopRecall("PREEMPT");
        }

        // Private command adapter for the same control arbiter and the public re-selection API.
        bool ReviewWorkCommand(StarArrayCommand p, long epoch, double now)
        {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (!recordInkMotion || !LifeReview.Empty ||
                (p.action != "call" && p.action != "resume" && p.action != "decline")) return false;
            string status = "STALE_SELECTION";
            if (p.epoch == epoch && p.basis == engine.Revision && p.seq == lastReadSeq + 1)
            {
                if (p.action == "call")
                {
                    bool acquired = r._screenAttention.TryBeginIdleDialogue(now, "palm_review");
                    if (acquired)
                    {
                        // Withdraw synchronously. Tick observes this epoch next frame.
                        OnControlChange(r._screenAttention.CurrentControl.Authority, now);
                    }
                    status = acquired ? "CALLED" : "UNAVAILABLE";
                }
                else
                {
                    var work = Interrupted;
                    status = "NO_INTEREST";
                    if (work != null && work.Role == p.characterId && work.CharacterEpoch == p.characterEpoch &&
                        work.EventId == p.eventId && work.Receipt == p.receipt)
                    {
                        if (p.action == "decline") { r.PausePalmMemory(); status = "DECLINED"; }
                        else if (r.TryResumePalmMemory(work, epoch)) return true;
                        else status = "UNAVAILABLE";
                    }
                }
            }
            lastReadSeq = p.seq;
            Report(epoch, engine.Revision, status, p.seq);
            return true;
#else
            return false;
#endif
        }

        double changedAt;
        bool followingInk;
        Vector3 inkGoal, inkVelocity;
        double expires, nextCheck;
        bool checking;
        OpenClawBridge.Phase2Connection reviewConnection;

        public bool SelectMemory(string role, int characterEpoch, string eventId, string receipt, long controlEpoch)
        {
            if (lifeRequested && !plannerHandoff) return false;
            return BeginRecall(new StarArrayCommand {
                action = "recall", characterId = role, characterEpoch = characterEpoch,
                eventId = eventId, receipt = receipt, epoch = controlEpoch, basis = engine.Revision,
                seq = Math.Max(lastReadSeq, engine.LastSeq) + 1
            }, controlEpoch, Time.realtimeSinceStartupAsDouble, out _);
        }

        bool CanDisplay(StarArrayCommand c)
        {
            return r != null && r._screenAttention != null && view.Ready && r.M17Active &&
                r._screenAttention.CurrentControl.Authority == ControlAuthority.Autonomous &&
                r._screenAttention.CurrentControl.Epoch == c.epoch && !UserOccupied(c) &&
                !r._pet.isDragging && !r._pet.isPaused && !r._motion.HasPhysicalControl &&
                !SystemTrayManager.LifeHidden && PetMemory.Instance != null &&
                PetMemory.Instance.IsWritebackCurrent(c.characterId, c.characterEpoch);
        }

        bool BeginRecall(StarArrayCommand c, long epoch, double now, out string status)
        {
            status = "STALE_EPOCH";
            if (c.epoch != epoch || c.epoch != engine.Epoch) return false;
            if (c.basis != engine.Revision || c.seq <= engine.LastSeq) { status = "STALE_SELECTION"; return false; }
            interrupted = null;
            status = "UNAVAILABLE";
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (!LifeReview.Empty || Environment.GetEnvironmentVariable("FX_STAR_MEMORY") != "1" ||
                !CanDisplay(c) || !Guid.TryParseExact(c.eventId, "N", out _) || c.receipt?.Length != 64)
            { StopRecall(null); return false; }
            // Allow a direct handover only within the same unexpired role and control epoch.
            bool handover = liveRecall != null && now < expires && CanDisplay(liveRecall) &&
                engine.ShowingMemory && engine.Phase == StarArrayPhase.Sustaining &&
                liveRecall.characterId == c.characterId && liveRecall.characterEpoch == c.characterEpoch;
            if (!handover) StopRecall(null);
            if (!ConnectReview()) return false;
            pendingRecall = c;
            lastReadSeq = c.seq;
            checking = false;
            if (!handover) expires = now + 2.25;
            nextCheck = now;
            status = "CHECKING";
            Report(epoch, engine.Revision, status, c.seq);
            return true;
#else
            return false;
#endif
        }

        bool ConnectReview()
        {
            if (reviewConnection == null)
            {
                string secret = Environment.GetEnvironmentVariable("FX_STAR_EPHEMERAL");
                if (!Guid.TryParseExact(secret, "N", out _) ||
                    !int.TryParse(Environment.GetEnvironmentVariable("FX_STAR_PORT"), out int port) ||
                    port < 1024 || port > 65535 || port == 19876 || port == 18789) return false;
                reviewConnection = new OpenClawBridge.Phase2Connection("http://127.0.0.1:" + port, secret);
            }
            return true;
        }

        public void StopRecall(string reason)
        {
            var command = pendingRecall ?? liveRecall;
            if (command == null) return;
            pendingRecall = liveRecall = departingRecall = null;
            checking = false;
            if (engine.ShowingMemory)
            {
                engine.WithdrawMemory();
                view.Render(engine, Vector3.forward, 0f);
            }
            if (reason != null) Report(engine.Epoch, engine.Revision, reason, command.seq);
        }

        void PollRecall(double now)
        {
            var command = pendingRecall ?? liveRecall;
            if (command == null) return;
            if (!CanDisplay(command)) { StopRecall("INTERRUPTED"); return; }
            if (now >= expires) { StopRecall("EXPIRED"); return; }
            if (checking || now < nextCheck) return;
            checking = true;
            nextCheck = now + 0.25;
            r.StartCoroutine(CheckMemory(command));
        }

        IEnumerator CheckMemory(StarArrayCommand command)
        {
            // A pending selection may have been withdrawn while its snapshot was in flight.
            // Confirm the revision after receipt, before importing anything or starting the
            // weave. Live monitoring stays single-read. This is not a lease on future writes.
            JObject reply = null;
            string revision = null;
            int reads = pendingRecall == command ? 2 : 1;
            for (int i = 0; i < reads; i++)
            {
                JObject snapshot = null;
                yield return reviewConnection.Request("GET", "/v1/runtime/memory", null, (status, body) =>
                {
                    if (status == 200) snapshot = body;
                });
                if ((pendingRecall ?? liveRecall) != command)
                {
                    if (lifeRequested && snapshot != null)
                        Debug.Log($"[StarArray] ignored late OK epoch={command.epoch} seq={command.seq} at={Time.realtimeSinceStartupAsDouble:F3}");
                    yield break;
                }
                if (snapshot == null || !CanDisplay(command) || Time.realtimeSinceStartupAsDouble >= expires)
                { StopRecall("EXPIRED"); yield break; }
                if (reads == 2)
                {
                    if (!JToken.DeepEquals(snapshot["characterId"], new JValue(command.characterId)) ||
                        !JToken.DeepEquals(snapshot["characterEpoch"], new JValue(command.characterEpoch)))
                    { StopRecall("ROLE_CHANGED"); yield break; }
                    string current = (snapshot["revision"] as JValue)?.Value as string;
                    if (string.IsNullOrEmpty(current) || (i > 0 && current != revision))
                    { StopRecall("REVOKED"); yield break; }
                    revision = current;
                }
                reply = snapshot;
            }
            checking = false;
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            double now = Time.realtimeSinceStartupAsDouble;
            if (!CanDisplay(command) || now >= expires || reply == null)
            { StopRecall("EXPIRED"); yield break; }
            var memory = PetMemory.Instance;
            try
            {
                if (!memory.AcceptStarReviewSnapshot(reply, command.characterId, command.characterEpoch))
                { StopRecall("ROLE_CHANGED"); yield break; }
                if (engine.Phase == StarArrayPhase.Sustaining) departingRecall = null;
                var previous = pendingRecall == command ? liveRecall : departingRecall;
                if (previous != null && !memory.TryRecallStar(previous.characterId, previous.characterEpoch,
                    previous.eventId, previous.receipt, out _))
                { StopRecall("REVOKED"); yield break; }
                if (pendingRecall == command)
                {
                    if (!engine.TryWeaveMemory(command, memory, command.epoch, now, out string code))
                    { StopRecall(code); yield break; }
                    departingRecall = liveRecall;
                    changedAt = now;
                    liveRecall = command;
                    pendingRecall = null;
                    Report(command.epoch, engine.Revision, "OK", command.seq);
                }
                else if (!memory.TryRecallStar(command.characterId, command.characterEpoch, command.eventId,
                    command.receipt, out _))
                { StopRecall("REVOKED"); yield break; }
                expires = now + 1.0;
            }
            catch (Exception e) when (e is ArgumentException || e is FormatException ||
                e is InvalidCastException || e is OverflowException || e is Newtonsoft.Json.JsonException)
            {
                StopRecall("BAD_MEMORY");
            }
#endif
        }

        float DepartingLine(double now) => departingRecall == null || !engine.ShowingMemory ? 0f :
            1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((float)(now - changedAt) / 0.32f));

        // Filter only the IK target in chest space. PoseFrame remains the sole pose writer.
        Vector3 FollowInkGoal(Vector3 goal, Vector3 chest, float dt)
        {
            if (!engine.ShowingMemory)
            {
                if (followingInk && (engine.Phase == StarArrayPhase.Releasing || engine.Phase == StarArrayPhase.Idle ||
                    engine.Phase == StarArrayPhase.Preempted)) return chest + inkGoal;
                followingInk = false;
                return goal;
            }
            Vector3 target = goal - chest;
            target.x = Mathf.Max(0.14f, target.x);
            target.y = Mathf.Clamp(target.y, 0.055f, 0.15f);
            if (!followingInk)
            {
                inkGoal = target;
                inkVelocity = Vector3.zero;
                followingInk = true;
            }
            inkGoal = Vector3.SmoothDamp(inkGoal, target, ref inkVelocity, 0.18f, 0.54f, dt);
            return chest + inkGoal;
        }

        readonly bool recordInkMotion = Environment.GetEnvironmentVariable("FX_STAR_MEMORY") == "1";

        void RecordInkMotion(double now, StarHandState hand)
        {
            if (!recordInkMotion || r._animator == null) return;
            var elbow = r._animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            if (elbow == null) return;
            Vector3 index = hand.IndexTip - hand.Chest;
            Vector3 forearm = elbow.position - hand.Chest;
            string row = string.Format(CultureInfo.InvariantCulture,
                "{0:F5},{1},{2},{3:F5},{4:F5},{5:F5},{6:F5},{7:F5},{8:F5},{9:F4},{10:F4}\n",
                now, engine.LastSeq, engine.Phase, index.x, index.y, index.z, forearm.x, forearm.y, forearm.z,
                rightWeight, DepartingLine(now));
            try { File.AppendAllText(Path.Combine(Path.GetDirectoryName(csvPath), "palm-motion.csv"), row, utf8NoBom); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        void RecordRecall(double now, StarHandState hand)
        {
            if (liveRecall == null || !engine.ShowingMemory) return;
            // Compare the actual simulated motes to the verified plan, not to a named motif.
            float sum = 0f;
            int arrived = 0;
            var samples = new System.Text.StringBuilder(1100);
            for (int i = 0; i < engine.Plan.Count; i++)
            {
                Vector3 local = (engine.Positions[i] - engine.FormationCenter) / engine.WorldRadius;
                sum += (local - engine.Plan.Positions[i]).sqrMagnitude;
                samples.AppendFormat(CultureInfo.InvariantCulture, ",{0:F6},{1:F6},{2:F6}", local.x, local.y, local.z);
                if (engine.Arrivals[i] >= .9f && engine.Alphas[i] > .9f) arrived++;
            }
            string row = string.Format(CultureInfo.InvariantCulture,
                "{0:F3},{1},{2},{3},{4},{5:F5},{6}{7}\n", now, liveRecall.eventId,
                engine.Phase, hand.Engaged ? 1 : 0, arrived, Mathf.Sqrt(sum / engine.Plan.Count), liveRecall.seq, samples);
            try { File.AppendAllText(Path.Combine(Path.GetDirectoryName(csvPath), "palm.csv"), row, utf8NoBom); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
#endif
