#if UNITY_EDITOR || FX_DAILY
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FuXuanPet.StarArray;
using Newtonsoft.Json.Linq;
using UnityEngine;

public partial class Model3DRenderer
{
    sealed partial class StarArrayHost
    {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        // A point is a request to look up the active role now. No name, event,
        // coordinates of a drawing, character or receipt are accepted from the caller.
        readonly bool nameMode = Environment.GetEnvironmentVariable("FX_STAR_NAME") == "1";
        StarArrayCommand nameRequest;
        double nameDeadline, namePoll, nameTrace;
        string shownAddress, shownRevision;
        bool nameChecking;
        Vector2 starPixel;
        internal void VisitClock(out long epoch, out long sequence, out long revision)
        {
            epoch = engine.Epoch;
            sequence = lastReadSeq;
            revision = engine.Revision;
        }
        readonly bool visitRequested = Environment.GetEnvironmentVariable("FX_H28_VISIT") != null;
        bool visitEnded;
        bool StoppedVisit()
        {
            if (!visitRequested) return false;
            if (!visitEnded && (File.Exists(Path.Combine(Path.GetDirectoryName(csvPath), "visit.stop")) ||
                !H28VisitPermit.Active(out _))) visitEnded = true;
            return visitEnded;
        }

        void ClearName(string reason)
        {
            var previous = nameRequest;
            if (previous == null) return;
            nameRequest = null;
            pointed = null;
            shownAddress = shownRevision = null;
            nameChecking = false;
            if (engine.ShowingName)
            {
                engine.WithdrawMemory();
                view.Render(engine, Vector3.forward, 0f);
            }
            Report(engine.Epoch, engine.Revision, reason, previous.seq);
        }

        bool NameCommand(StarArrayCommand p, string raw, long epoch, double now)
        {
            if (!nameMode || (!ArrivalStar && p.action == "call")) return false;
            string code = "DENIED";
            if (!lifeRequested && ((recordInkMotion && LifeReview.Empty) || ArrivalStar) && p.seq == lastReadSeq + 1 &&
                p.epoch == epoch && p.basis == engine.Revision)
            {
                if (p.action == "release")
                {
                    ClearName("RELEASED");
                    code = "RELEASED";
                }
                else if (p.action == "point-name" || (!ArrivalStar && p.action == "ask-name"))
                {
                    bool hit = false;
                    try
                    {
                        var body = JObject.Parse(raw);
                        bool pointing = p.action == "point-name";
                        hit = body.Count == (pointing ? 7 : 5) && body["seq"] != null &&
                            body["epoch"] != null && body["basis"] != null && body["stamp"] != null &&
                            (!pointing || (view.NameStar.HasValue && body["x"]?.Type == JTokenType.Integer &&
                            body["y"]?.Type == JTokenType.Integer &&
                            (new Vector2((float)body["x"], (float)body["y"]) - starPixel).sqrMagnitude <= 16f * 16f));
                    }
                    catch (Newtonsoft.Json.JsonException) { }
                    var pack = CharacterPackLoader.Shared;
                    p.characterId = pack.ActivePackId;
                    p.characterEpoch = pack.CharacterEpoch;
                    if (StoppedVisit()) code = "STOP";
                    else if (!hit) code = "MISS";
                    else if (nameRequest != null) code = "PENDING";
                    else if (!CanDisplay(p) || engine.Epoch != epoch ||
                        !(ArrivalStar ? OpenClawBridge.TryGetPhase2Connection(out reviewConnection) : ConnectReview()))
                        code = "UNAVAILABLE";
                    else
                    {
                        nameRequest = p;
                        if (ArrivalStar) pointed = new PointedQuestion { Until = now + 45 };
                        nameDeadline = now + 1.5;
                        namePoll = now;
                        code = "NAME_CHECK";
                    }
                }
            }
            lastReadSeq = p.seq;
            Report(epoch, engine.Revision, code, p.seq);
            return true;
        }

        void PollName(double now, bool busy, StarHandState hand)
        {
            if (!nameMode) return;
            view.NameStar = null;
            if (StoppedVisit()) { ClearName("STOP"); return; }
            // A call can acquire control inside ReadInput after Tick sampled 'busy'.
            // Do not relight the selection star for the intervening frame.
            busy |= r._screenAttention.CurrentControl.Authority != FuXuanPet.Core.M0.ControlAuthority.Autonomous ||
                UserOccupied();
            if ((busy && !HoldingConversation) || !hand.Visible || r._pet.isPaused || !view.Ready || r._overlayCamera == null)
            { ClearName("INTERRUPTED"); return; }
            if (nameRequest == null)
            {
                Vector3 star = hand.Head + new Vector3(.48f,.12f,-.32f);
                starPixel = r.M0AnchorScreenPoint(star) - r._overlayDrawRect.position;
                if (starPixel.x > 16 && starPixel.x < r._overlayDrawRect.width - 16 &&
                    starPixel.y > 16 && starPixel.y < r._overlayDrawRect.height - 16)
                    view.NameStar = star;
                return;
            }
            if (pointed != null && !QuestionCurrent()) { ClearName("NOT_CURRENT"); return; }
            if (WaitingForAnswer && (pointed.Id == null || (pointed.Accepted && ReadingOwnAnswer())))
            {
                // This is the original selectable star, not a name or a new goal
                // for either hand. The completed speaker can glance at it.
                view.NameStar = hand.Head + new Vector3(.48f,.12f,-.32f);
                starPixel = r.M0AnchorScreenPoint(view.NameStar.Value) - r._overlayDrawRect.position;
            }
            if (WaitingForAnswer && pointed.Accepted)
            {
                var chat = r._dailyChat;
                bool speaking = r._expressionController?.IsSpeaking == true;
                bool more = !LastSentenceVisible(chat);
                string wait = speaking ? (more ? "SPEAK_AND_QUEUE" : "SPEAKING") :
                    (more ? "SENTENCE_QUEUE" : "REVALIDATE");
                if (lastReportedCode != wait)
                    Report(engine.Epoch, engine.Revision, wait, nameRequest.seq);
            }
            if (!HoldingConversation && !CanDisplay(nameRequest)) { ClearName("PREEMPT"); return; }
            if (now >= nameDeadline) { ClearName("NAME_EXPIRED"); return; }
            if (shownAddress != null && !engine.ShowingName) { ClearName("WITHDRAWN"); return; }
            if (nameChecking || now < namePoll) return;
            nameChecking = true;
            namePoll = now + .25;
            r.StartCoroutine(CheckName(nameRequest));
        }

        IEnumerator CheckName(StarArrayCommand request)
        {
            bool afterAnswer = pointed?.Accepted == true && CanDisplay(request);
            JObject reply = null;
            H28VisitPermit permit = null;
            if (visitRequested)
            {
                JObject before = null;
                yield return reviewConnection.Request("GET", "/v1/control", null,
                    (status, body) => { if (status == 200) before = body; });
                if (nameRequest != request) yield break;
                if (StoppedVisit() || !H28VisitPermit.Active(out permit) || !permit.Current(before))
                { visitEnded = true; ClearName("STOP"); yield break; }
            }
            yield return reviewConnection.Request("GET", "/v1/runtime/memory", null,
                (status, body) => { if (status == 200) reply = body; });
            if (permit != null && nameRequest == request)
            {
                JObject after = null;
                yield return reviewConnection.Request("GET", "/v1/control", null,
                    (status, body) => { if (status == 200) after = body; });
                if (nameRequest != request) yield break;
                if (StoppedVisit() || !permit.Current(after))
                { visitEnded = true; ClearName("STOP"); yield break; }
            }
            if (nameRequest != request)
            {
                if (reply != null) Debug.Log($"[NameStar] stale OK discarded seq={request.seq}");
                yield break;
            }
            nameChecking = false;
            double now = Time.realtimeSinceStartupAsDouble;
            if ((!HoldingConversation && !CanDisplay(request)) || now >= nameDeadline || reply == null)
            { ClearName("OFFLINE"); yield break; }
            try
            {
                if (!BridgeMemorySync.IsResponseForContext(request.characterId, request.characterEpoch, reply))
                { ClearName("ROLE_CHANGED"); yield break; }
                string confirmed = BridgeMemorySync.ConfirmedMeetingName(reply, request.characterId, request.characterEpoch);
                var prefs = PreferencesManager.Instance;
                string address = prefs == null ? confirmed :
                    prefs.DisplayMeetingAddress(request.characterId, request.characterEpoch, confirmed);
                if (string.IsNullOrWhiteSpace(address)) { ClearName("NO_NAME"); yield break; }
                string revision = (string)reply["revision"];
                nameDeadline = now + .85;
                if (!RecheckPoint(confirmed, address, revision, afterAnswer)) yield break;
                if (shownAddress == null)
                {
                    var volume = StarNameCloud.Create(address);
                    if (volume == null) { ClearName("NO_GLYPH"); yield break; }
                    if (Time.realtimeSinceStartupAsDouble >= nameDeadline ||
                        !engine.WeaveName(volume, request.seq, engine.Revision, request.epoch, now))
                    { ClearName("UNAVAILABLE"); yield break; }
                    shownAddress = address;
                    shownRevision = revision;
                    Report(request.epoch, engine.Revision, "NAME_OK", request.seq);
                }
                else if (address != shownAddress || revision != shownRevision)
                { ClearName("NAME_CHANGED"); yield break; }
            }
            catch (Exception e) when (e is ArgumentException || e is FormatException || e is OverflowException ||
                e is InvalidCastException || e is Newtonsoft.Json.JsonException || e is DllNotFoundException ||
                e is EntryPointNotFoundException) { ClearName("INVALID_NAME"); }
        }

        void RecordName(double now, StarHandState hand)
        {
            if (!nameMode) return;
            ObserveNamePose(now, hand);
            if (now < nameTrace) return;
            nameTrace = now + .06;
            Vector2 point = view.NameStar.HasValue ? starPixel : new Vector2(-1,-1);
            int count = engine.ShowingName ? engine.ActiveTargetCount : 0, arrived = 0;
            float min = 0, max = 0;
            for (int i = 0; i < count; i++)
            {
                float z = engine.Positions[i].z - engine.FormationCenter.z;
                min = Mathf.Min(min, z);
                max = Mathf.Max(max, z);
                if (engine.Arrivals[i] > .9f && engine.Alphas[i] > .9f) arrived++;
            }
            var row = string.Format(CultureInfo.InvariantCulture,
                "{0:F4},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10:F4},{11:F2},{12},{13},{14}\n",
                now, engine.Epoch, lastReadSeq, engine.Revision, engine.Phase, hand.Engaged ? 1 : 0,
                Mathf.RoundToInt(point.x), Mathf.RoundToInt(point.y), count, arrived, max-min,
                engine.NameYaw, shownAddress?.Length ?? 0, nameRequest?.characterEpoch ?? -1, lastReportedCode);
            try { File.AppendAllText(Path.Combine(Path.GetDirectoryName(csvPath),"name.csv"),row,utf8NoBom); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
#else
        bool UserOccupied(StarArrayCommand c = null) => r.DailyUserActive;
        void ClearName(string reason) { }
        bool NameCommand(StarArrayCommand p, string raw, long epoch, double now) => false;
        void PollName(double now, bool busy, StarHandState hand) { }
        void RecordName(double now, StarHandState hand) { }
#endif
    }
}
#endif
