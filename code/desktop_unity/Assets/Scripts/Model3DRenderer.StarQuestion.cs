#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using FuXuanPet.Core.M0;
using FuXuanPet.StarArray;
using UnityEngine;
using Meeting = LocalRoleplayPromptBuilder.MeetingTurn;

public partial class Model3DRenderer
{
    internal void StarControl(bool question) => _starArray?.QuestionControl(question);
    internal void StarTurn(string id, string text, long created) => _starArray?.QuestionTurn(id, text, created);
    internal bool OfferStar(string id, Meeting meeting, string address, string question) =>
        _starArray?.QuestionOffer(id, meeting, address, question) == true;
    internal void StarAccepted(string id, ChatManager.Entry response, string answer) =>
        _starArray?.QuestionAccepted(id, response, answer);

    sealed partial class StarArrayHost
    {
        // One pointed star, one direct question, one locally chosen answer.
        // Neither a keyword in background chat nor a model string starts a pose.
        sealed class PointedQuestion
        {
            internal string Address, Revision, Id, Question;
            internal Meeting Offered;
            internal long ReadyAt;
            internal double Until;
            internal bool Accepted;
            internal int SentenceVersion;
            internal bool Reading;
        }
        PointedQuestion pointed;
        bool ArrivalStar => nameMode && DailyMotion.ArrivalReview && !LifeReview.Empty && ChatManager.IsTestMode;
        bool WaitingForAnswer => pointed != null && shownAddress == null;
        bool HoldingConversation => WaitingForAnswer && pointed.Id != null;

        // A completed answer can still have an eight-second reading tail.
        // Share only that same visible sentence, never another bubble or owner.
        AutoChat arrivalPresenter;
        bool AcceptedReplyCurrent()
        {
            var chat = r._dailyChat;
            return chat != null && pointed?.Accepted == true && !chat.IsWaiting && pointed.Offered != null &&
                chat.SentenceVersionId == pointed.SentenceVersion && chat.HistoryCount > 0 &&
                chat.History[chat.HistoryCount - 1].meeting == pointed.Offered;
        }

        bool ReadingOwnAnswer()
        {
            if (!AcceptedReplyCurrent()) return false;
            if (arrivalPresenter == null) arrivalPresenter = r.GetComponent<AutoChat>();
            return arrivalPresenter != null && arrivalPresenter.IsCurrentArrivalBubble(r._dailyChat, r._dailyBubble);
        }

        // StartSentenceQueue publishes a single sentence synchronously. In
        // that branch the multi-sentence cursor is never advanced from -1.
        static bool LastSentenceVisible(ChatManager chat) =>
            chat.SentenceCount == 1 ? !chat.IsSentenceAnimating :
            chat.SentenceCount > 1 && chat.SentenceIndex >= chat.SentenceCount;

        bool UserOccupied(StarArrayCommand c = null)
        {
            if (!r.DailyUserActive) return false;
            if (pointed == null || (c != null && c != nameRequest) || !ReadingOwnAnswer() ||
                r.DialogueOwnsAttention || ToolConfirmManager.HasPending ||
                (r._expressionController?.IsSpeaking ?? false)) return true;
            return !LastSentenceVisible(r._dailyChat);
        }

        bool QuestionCurrent()
        {
            var c = nameRequest;
            if (!ArrivalStar || c == null || pointed == null || !r.M17Active || !view.Ready ||
                Time.realtimeSinceStartupAsDouble >= pointed.Until ||
                r._screenAttention == null || r._screenAttention.CurrentControl.Epoch != c.epoch ||
                r._screenAttention.CurrentControl.Authority != ControlAuthority.Autonomous ||
                r._pet.isDragging || r._pet.isPaused || r._motion.HasPhysicalControl || SystemTrayManager.LifeHidden ||
                ToolConfirmManager.HasPending || BridgeRuntime.Instance?.Online != true) return false;
            if (pointed.Accepted && (!AcceptedReplyCurrent() || r.DialogueOwnsAttention ||
                (r._dailyBubble?.IsShowingHighPriority == true && !ReadingOwnAnswer()))) return false;
            var memory = PetMemory.Instance;
            return memory != null && memory.ArrivalMeetingReady &&
                memory.IsWritebackCurrent(c.characterId, c.characterEpoch) &&
                !string.IsNullOrWhiteSpace(memory.FirstMeetingName) &&
                (pointed.Address == null || pointed.Address == PreferencesManager.Instance?.GetPreference("call_me"));
        }

        public void QuestionControl(bool incoming)
        {
            if (pointed != null && (!incoming || pointed.Id != null)) ClearName("TURN_CHANGED");
        }

        public void QuestionTurn(string id, string question, long created)
        {
            if (pointed == null) return;
            // Require the entire utterance. No quotes, instructions, memory
            // text, negated or compound questions can authorize an offer.
            if (pointed.Id != null || pointed.Address == null || created <= pointed.ReadyAt ||
                created > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() || !QuestionCurrent() ||
                string.IsNullOrEmpty(id) || !Meeting.IsDirectStarQuestion(question))
            { ClearName("NOT_ASKED"); return; }
            pointed.Id = id;
            pointed.Question = question;
            Report(engine.Epoch, engine.Revision, "QUESTION", nameRequest.seq);
        }

        public bool QuestionOffer(string id, Meeting meeting, string address, string question)
        {
            if (!HoldingConversation || pointed.Id != id || pointed.Offered != null || pointed.Question != question ||
                string.IsNullOrWhiteSpace(address) || address != pointed.Address ||
                Time.realtimeSinceStartupAsDouble >= nameDeadline || !QuestionCurrent()) return false;
            pointed.Question = null;
            pointed.Offered = meeting;
            Report(engine.Epoch, engine.Revision, "OFFERED", nameRequest.seq);
            return true;
        }

        public void QuestionAccepted(string id, ChatManager.Entry response, string answer)
        {
            if (pointed == null || id != pointed.Id) return;
            // The runtime has received a 200 for this completed answer. Do not
            // accept a stream fragment, old answer, deterministic fallback or local echo.
            var turn = pointed.Offered;
            if (turn == null || response?.role != "assistant" || response.meeting != turn ||
                !turn.Current() || !turn.PalmChosen || !QuestionCurrent() ||
                string.IsNullOrEmpty(answer) || !answer.Contains(pointed.Address))
            { ClearName("NO_OFFER"); return; }
            if (r._dailyChat == null || r._dailyChat.IsWaiting)
            { ClearName("NOT_CURRENT"); return; }
            pointed.SentenceVersion = r._dailyChat.SentenceVersionId;
            pointed.Accepted = true;
            namePoll = 0;
            Report(engine.Epoch, engine.Revision, "WILLING", nameRequest.seq);
        }

        bool RecheckPoint(string confirmed, string address, string revision, bool afterAnswer)
        {
            if (pointed == null) return true;
            if (!QuestionCurrent() || PetMemory.Instance.FirstMeetingName != confirmed ||
                PreferencesManager.Instance?.GetPreference("call_me") != address)
            { ClearName("NOT_CURRENT"); return false; }
            if (pointed.Address == null)
            {
                pointed.Address = address;
                pointed.Revision = revision;
                pointed.ReadyAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                Report(engine.Epoch, engine.Revision, "POINT_READY", nameRequest.seq);
            }
            if (address != pointed.Address || revision != pointed.Revision)
            { ClearName("NAME_CHANGED"); return false; }
            // Require a fresh GET sent after the accepted reply and after speech
            // releases attention. Never reserve the body while waiting.
            if (!afterAnswer || !pointed.Accepted || !CanDisplay(nameRequest)) return false;
            if (!pointed.Reading && shownAddress == null && ReadingOwnAnswer())
            {
                pointed.Reading = true;
                Report(engine.Epoch, engine.Revision, "READING_REPLY", nameRequest.seq);
            }
            return true;
        }
    }
}
#endif
