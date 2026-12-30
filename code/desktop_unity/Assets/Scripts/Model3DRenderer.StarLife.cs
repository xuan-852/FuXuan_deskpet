#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections;
using System.IO;
using FuXuanPet.Core.M0;
using FuXuanPet.Soul;
using FuXuanPet.StarArray;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

public partial class Model3DRenderer
{
    sealed partial class StarArrayHost
    {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        // One ephemeral suggestion, no cue injection and no stored permission to replay.
        readonly bool lifeRequested = Environment.GetEnvironmentVariable("FX_STAR_LIFE") == "1";
        readonly bool discoverOrigin = Environment.GetEnvironmentVariable("FX_STAR_ORIGIN") == "1";
        bool lookedForOrigin;
        StarArrayCommand offer;
        long verifiedEpoch = -1;
        double offerUntil, verifyUntil, nextVerify;
        bool submitted, selecting, verifying, flowTest, plannerHandoff;
        int generation;

        bool ReadLifeCommand(StarArrayCommand p, long epoch, double now)
        {
            if (!lifeRequested || p.action == "call") return false;
            string result = "DENIED";
            if (recordInkMotion && LifeReview.Empty && r.SoulBridgeEnabled &&
                p.epoch == epoch && p.basis == engine.Revision && p.seq == lastReadSeq + 1)
            {
                if (p.action == "offer" && !discoverOrigin && offer == null && CanDisplay(p) &&
                    Guid.TryParseExact(p.eventId, "N", out _) && p.receipt?.Length == 64 && ConnectReview())
                {
                    offer = p;
                    offerUntil = now + 15; // same safety limit as InterruptedPalmWork
                    submitted = false;
                    result = "OFFER_CHECK";
                }
                else if (p.action == "flow-on" || p.action == "flow-off")
                {
                    // Explicit isolation-only negative control. Never lower sensed activity.
                    flowTest = p.action == "flow-on";
                    if (flowTest) ParkLife("BUSY");
                    result = flowTest ? "BUSY" : "FLOW_RELEASED";
                }
            }
            lastReadSeq = p.seq;
            Report(epoch, engine.Revision, result, p.seq);
            return true; // no scripted recall/resume/decline in this mode
        }

        void CancelLife()
        {
            lookedForOrigin = true;
            if (offer != null) EndLife("PAUSED");
        }

        void SuspendLife(ControlAuthority authority, double now)
        {
            if (offer == null) return;
            if (authority == ControlAuthority.UserGrab || now >= offerUntil) EndLife("CANCELLED");
            else ParkLife("PREEMPT");
        }

        void ParkLife(string reason)
        {
            generation++;
            verifying = selecting = false;
            verifiedEpoch = -1;
            verifyUntil = nextVerify = 0;
            StopRecall(reason);
        }

        void EndLife(string reason)
        {
            offer = null;
            interrupted = null;
            ParkLife(reason);
            Report(engine.Epoch, engine.Revision, reason, lastReadSeq);
        }

        bool LocalMatch(string role, int roleEpoch, string id, string receipt)
        {
            return offer != null && offer.characterId == role && offer.characterEpoch == roleEpoch &&
                offer.eventId == id && offer.receipt == receipt && PetMemory.Instance != null &&
                PetMemory.Instance.IsWritebackCurrent(role, roleEpoch) &&
                PetMemory.Instance.TryRecallStar(role, roleEpoch, id, receipt, out _);
        }

        bool Authorized(long epoch)
        {
            if (offer == null || flowTest || verifiedEpoch != epoch || !CanDisplay(offer) ||
                !MeasureHand(true).Visible) return false;
            double now = Time.realtimeSinceStartupAsDouble;
            return now < offerUntil && (selecting ? (pendingRecall ?? liveRecall) != null &&
                now < expires : now < verifyUntil);
        }

        // One opt-in observation per isolated visit. The harness can start a
        // visit but cannot give us a work, its ID, a receipt, or a drawing.
        void LookForOrigin(double now, long epoch)
        {
            if (!lifeRequested || !discoverOrigin || lookedForOrigin || !recordInkMotion ||
                !LifeReview.Empty || !r.SoulBridgeEnabled || !view.Ready || flowTest ||
                Environment.GetEnvironmentVariable("FX_STAR_MEMORY") != "1" ||
                _lifeCapture == null || !ReferenceEquals(_lifeCapture.Owner, r) ||
                _lifeCapture.Seen == 0 || _lifeCapture.Closing) return;
            var pack = CharacterPackLoader.Shared;
            var candidate = new StarArrayCommand {
                characterId = pack.ActivePackId, characterEpoch = pack.CharacterEpoch, epoch = epoch
            };
            if (!CanDisplay(candidate)) return;
            lookedForOrigin = true;
            if (!ConnectReview()) return;
            offer = candidate;
            offerUntil = now + 15;
            Report(epoch, engine.Revision, "ORIGIN_CHECK", lastReadSeq);
        }

        // Resolve only the authenticated first meeting. Never fall back to
        // the latest entry. LocalMatch also checks uniqueness, ink and receipt.
        bool MatchOrigin(JObject response)
        {
            if (!(response["data"] is JObject data) || !(data["firstMeeting"] is JObject meeting) ||
                !JToken.DeepEquals(meeting["completed"], new JValue(true)) ||
                meeting["eventId"]?.Type != JTokenType.String || !(data["entries"] is JArray entries))
                return false;
            string id = (string)meeting["eventId"];
            if (!Guid.TryParseExact(id, "N", out _)) return false;
            if (offer.eventId != null) return offer.eventId == id;
            foreach (var entry in entries)
            {
                if (!(entry is JObject item) || !JToken.DeepEquals(item["id"], meeting["eventId"])) continue;
                if (!(item["star"] is JObject star) || star["receipt"]?.Type != JTokenType.String ||
                    !JToken.DeepEquals(star["kind"], new JValue("first-star-v1"))) return false;
                offer.eventId = id;
                offer.receipt = (string)star["receipt"];
                return true;
            }
            return false;
        }

        void PollLife(double now, long epoch, bool busy)
        {
            if (!busy && offer == null && discoverOrigin && !lookedForOrigin) LookForOrigin(now, epoch);
            if (offer == null) return;
            if (now >= offerUntil) { EndLife("OFFER_EXPIRED"); return; }
            if (PetMemory.Instance == null ||
                !PetMemory.Instance.IsWritebackCurrent(offer.characterId, offer.characterEpoch))
            { EndLife("ROLE_CHANGED"); return; }
            if (busy || flowTest || r._pet.isPaused || !view.Ready || !r.SoulBridgeEnabled)
            {
                if (selecting || verifying || verifiedEpoch >= 0) ParkLife("BUSY");
                return;
            }
            if (selecting)
            {
                if (pendingRecall == null && liveRecall == null) EndLife("DISPLAY_LOST");
                return; // the active display already renews against the same Bridge
            }
            if (verifyUntil > 0 && now >= verifyUntil) { EndLife("CHECK_EXPIRED"); return; }
            if (verifying || now < nextVerify) return;
            offer.epoch = epoch;
            if (!CanDisplay(offer)) return;
            verifying = true;
            if (verifyUntil <= 0) verifyUntil = now + 1;
            nextVerify = now + .25;
            r.StartCoroutine(VerifyOffer(generation, epoch));
        }

        IEnumerator VerifyOffer(int version, long epoch)
        {
            JObject reply = null;
            yield return reviewConnection.Request("GET", "/v1/runtime/memory", null, (code, body) =>
            {
                if (code == 200) reply = body;
            });
            if (generation != version || offer == null || offer.epoch != epoch) yield break;
            verifying = false;
            double now = Time.realtimeSinceStartupAsDouble;
            if (!CanDisplay(offer)) { ParkLife("BUSY"); yield break; }
            if (now >= verifyUntil || now >= offerUntil || reply == null) { EndLife("CHECK_EXPIRED"); yield break; }
            try
            {
                if (!PetMemory.Instance.AcceptStarReviewSnapshot(reply, offer.characterId, offer.characterEpoch))
                { EndLife("ROLE_CHANGED"); yield break; }
                if (discoverOrigin && !MatchOrigin(reply))
                { EndLife(submitted ? "REVOKED" : "NO_ORIGIN"); yield break; }
                if (!LocalMatch(offer.characterId, offer.characterEpoch, offer.eventId, offer.receipt))
                { EndLife("REVOKED"); yield break; }
                if (verifiedEpoch != epoch) Report(epoch, engine.Revision, "VERIFIED", lastReadSeq);
                verifiedEpoch = epoch;
                verifyUntil = now + 1;
            }
            catch (Exception e) when (e is ArgumentException || e is FormatException ||
                e is InvalidCastException || e is OverflowException || e is JsonException)
            { EndLife("BAD_MEMORY"); }
        }

        float MeasuredWork(SoulWorkInterest work)
        {
            if (liveRecall == null || liveRecall.eventId != work.EventId ||
                !engine.ShowingMemory || engine.Plan.Count != 36 || !MeasureHand(true).Engaged) return 0;
            int arrived = 0;
            for (int i = 0; i < 36; i++)
                if (engine.Arrivals[i] >= .9f && engine.Alphas[i] > .9f) arrived++;
            // Horizon success requires a complete array. Partial progress cannot pass 0.68.
            return arrived == 36 && engine.Phase == StarArrayPhase.Sustaining ? 1f : arrived / 54f;
        }

        public void BeforeSoul(ref SoulStimulus s)
        {
            if (!lifeRequested) return;
            if (flowTest) s.UserFlow = 1f;
            var brain = r._soulBrain;
            if (offer != null)
            {
                var hand = MeasureHand(true);
                if (hand.Visible) s.WorkPalmOffsetHeights = (hand.Palm.x - hand.Chest.x) / r._soulBodyHeightMeters;
            }
            brain.TraceWorkScores();
            brain.CanRecallWork = LocalMatch;
            brain.WorkAuthorized = Authorized;
            brain.WorkProgress = MeasuredWork;
        }

        public void AfterSoul(SoulStimulus s)
        {
            if (!lifeRequested) return;
            var brain = r._soulBrain;
            if (!submitted && Authorized(s.ControlEpoch) && brain.CurrentEpoch == s.ControlEpoch)
            {
                // A confirmed work supplies a possible action, never a winner.
                submitted = brain.OfferWork(offer.characterId, offer.characterEpoch, offer.eventId,
                    offer.receipt, s.ControlEpoch, offerUntil - s.TimeSec,
                    new SoulBodyParam { Side = 1, Reach = .55f, Lift = .4f }, SoulAffectParam.Calm()) != null;
                if (!submitted) EndLife("NOT_ADMITTED");
            }
            var work = brain.SelectedWork(s);
            if (work != null && !selecting)
            {
                generation++;
                verifying = false;
                plannerHandoff = true;
                try
                {
                    selecting = r.TryShowPalmMemory(work.Role, work.CharacterEpoch,
                        work.EventId, work.Receipt, s.ControlEpoch);
                }
                finally { plannerHandoff = false; }
                if (!selecting) EndLife("UNAVAILABLE");
            }
            else if (work == null && selecting) ParkLife("RELEASED");

            var row = new {
                t = s.TimeSec, epoch = s.ControlEpoch, verifiedEpoch, flowTest, s.UserFlow,
                s.CueOffsetHeights, s.WorkPalmOffsetHeights, s.NoveltyCue,
                s.ControlAvailable, s.UserEngaged, s.MotionLocked, s.SpaceValid, s.OnGround,
                s.ScreenOwnsPose, s.M17Declined, offered = offer?.eventId, submitted,
                chosen = work?.EventId, live = liveRecall?.eventId, brain.TotalGoalsStarted,
                brain.ActiveIsOpenThreadResume, brain.OpenGoalCount, pending = brain.PendingWishes.Count,
                active = brain.HasActiveOption ? brain.ActiveOption.Family.ToString() : null,
                reason = brain.HasActiveOption ? brain.ActiveOption.ReasonTag : null,
                brain.LastOutcomeLabel, brain.LastDecisionExplanation, brain.WorkScores
            };
            try { File.AppendAllText(Path.Combine(Path.GetDirectoryName(csvPath), "life.ndjson"),
                JsonConvert.SerializeObject(row) + "\n", utf8NoBom); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
#else
        readonly bool lifeRequested = false, plannerHandoff = false;
        void CancelLife() { }
        bool ReadLifeCommand(StarArrayCommand p, long epoch, double now) => false;
        void SuspendLife(ControlAuthority authority, double now) { }
        void PollLife(double now, long epoch, bool busy) { }
        public void BeforeSoul(ref SoulStimulus s) { }
        public void AfterSoul(SoulStimulus s) { }
#endif
    }
}
#endif
