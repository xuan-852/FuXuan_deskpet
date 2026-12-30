using FuXuanPet.Core.M1;
using FuXuanPet.Core.M2;
using UnityEngine;

public partial class Model3DRenderer
{
    [SerializeField] private ExpressionProfile expressionProfile;
    [SerializeField] private CharacterRigProfile dialogueRigProfile;
    private DialoguePerformance _dialogue;
    private DialogueFace _dialogueFace;
    private ChatBubble _dialogueBubble;
    private Transform _dialogueHead;
    private string _dialogueEvent;
    private long _dialogueTurn;
    private int _nextDialogueLine;
    private bool _dialogueInterrupted, _dialogueTextLogged;
    private bool _dialogueSuppressed;
    private bool DialogueActive => _dialogue?.Active ?? false;
    private bool DialogueOwnsAttention => DialogueActive && !_dialogueInterrupted;

    private bool EnsureDialogue()
    {
        if (_dialogue != null) return true;
        _dialogueBubble = GetComponent<ChatBubble>();
        if (_dialogueBubble == null) return false;
        if (expressionProfile == null) expressionProfile = Resources.Load<ExpressionProfile>("M2/ExpressionProfile");
        var rig = dialogueRigProfile != null ? dialogueRigProfile : Resources.Load<CharacterRigProfile>("M2/DialogueCharacterRig");
        if (expressionProfile == null || rig == null || _meshRenderer == null) return false;
        _dialogueHead = rig.ResolveBone(_animator, HumanBodyBones.Head);
        if (_dialogueHead == null) return false;

        _dialogue = new DialoguePerformance(expressionProfile);
        _dialogueFace = _modelRoot.AddComponent<DialogueFace>();
        if (_dialogueFace.Bind(_meshRenderer, rig, expressionProfile, _dialogue, _lookAtController)) return true;
        Destroy(_dialogueFace);
        _dialogueFace = null;
        _dialogue = null;
        return false;
    }

    private bool BeginDialogueRecall(double now, string source, bool observationPreempted, bool returningFromEdge)
    {
        if (_dialogueSuppressed || (_pet?.isDragging ?? true) || !(_pet?.onGround ?? false) ||
            _m0GrabProbe != null || _m0AttentionProbe != null || _m1LandingDemo != null || _m12Locomotion != null)
            return false;
        if (!observationPreempted && !DialogueOwnsAttention && !returningFromEdge && source != "local shortcut") return false;
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        if (R32Daily.QuietPhrases && _m18 != null && M17Active)
        {
            // The desktop hotkey is a request for attention. Let M17 turn and
            // give control back through the normal attention lease. No canned
            // text, no independent mouth track, no fabricated chat turn.
            if (_pet.isPaused || GetComponent<ChatBubble>()?.IsShowingHighPriority == true)
                return false;
            bool accepted = observationPreempted || _screenAttention.TryBeginIdleDialogue(now, source);
            if (_r32Probing)
                Debug.Log($"[R32Listen] accepted={accepted} dialogue={DialogueActive} control={_screenAttention.CurrentControl.Authority}");
            return accepted;
        }
#endif
        if (!EnsureDialogue() || _dialogueBubble.IsShowingHighPriority) return false;
        string[] lines = expressionProfile.localLines;
        if (lines == null || lines.Length == 0) return false;
        _nextDialogueLine %= lines.Length;
        string line = null;
        for (int i = 0; i < lines.Length; i++)
        {
            string candidate = lines[_nextDialogueLine];
            _nextDialogueLine = (_nextDialogueLine + 1) % lines.Length;
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            line = candidate;
            break;
        }
        if (line == null || (!observationPreempted && !_screenAttention.TryBeginIdleDialogue(now, source))) return false;

        if (DialogueOwnsAttention) InterruptDialogue("replaced by recall", releaseLookBack: false);
        if (!_dialogue.Start(line)) return false;
        _dialogueInterrupted = false;
        _dialogueTextLogged = false;
        _dialogueTurn++;
        if (_lookBackBenchmark != null && _lookBackBenchmark.IsActive &&
            _lookBackBenchmark.ActiveDialogueTurn != _dialogueTurn)
        {
            _lookBackBenchmark.InterruptByDialogueTurn(_dialogueTurn);
        }
        else if (_lookBackReferenceArmed)
        {
            _lookBackReferenceArmed = false;
            StartLookBackReference();
        }
        TraceDialogue("dialogue_started", "local preset started");
        return true;
    }

    internal void InterruptDialogue(string reason, bool releaseLookBack = true)
    {
        if (!DialogueOwnsAttention) return;
        _dialogueInterrupted = true;
        _dialogue.Cancel();
        if (releaseLookBack) StopLookBackReference("dialogue_interrupted:" + reason);
        TraceDialogue("dialogue_interrupted", reason);
    }

    private void AdvanceDialogue()
    {
        StepLookBackBenchmark();
        _dialogueFace?.Restore();
        if (!DialogueActive) return;
        if (_pet.isDragging || _m0GrabProbe != null)
            InterruptDialogue("grab took control");
        else if (!_pet.onGround || !_overlayOwnerActive)
            InterruptDialogue("body no longer available");
        else if (_dialogueBubble.IsShowingHighPriority)
            InterruptDialogue("priority message took over the bubble");

        _dialogue.Step(Time.unscaledDeltaTime);
        if (_dialogue.FinishedText && !_dialogueTextLogged && !_dialogueInterrupted)
        {
            _dialogueTextLogged = true;
            TraceDialogue("dialogue_text_finished", "mouth released at final character");
        }
        if (!DialogueActive && !_dialogueInterrupted)
            TraceDialogue("dialogue_completed", "bubble and expression finished fading");
    }

    internal bool TryGetHeadBubbleAnchor(out Vector2 anchor)
    {
        anchor = default;
        if (!IsReady || !_overlayOwnerActive || _dialogueHead == null || _overlayCamera == null || _overlayDrawRect.width <= 1f)
            return false;
        float clearance = .135f;
#if UNITY_EDITOR || FX_DAILY
        if (_m21Fit != null && M17Active)
            clearance = Mathf.Max(clearance, _m21Fit.CrownHeight);
#endif
        Vector3 crown = _overlayCamera.WorldToViewportPoint(_dialogueHead.position + Vector3.up * clearance);
        if (crown.z <= 0f) return false;
        anchor = new Vector2(
            _overlayDrawRect.x + crown.x * _overlayDrawRect.width,
            _overlayDrawRect.y + (1f - crown.y) * _overlayDrawRect.height);
        return true;
    }

    private void RenderDialogueBubble()
    {
        if (!DialogueActive || _dialogue.Opacity <= 0f || _dialogueHead == null)
        {
            _dialogueBubble?.ClearDialogue(_dialogue);
            return;
        }

        if (!TryGetHeadBubbleAnchor(out Vector2 anchor)) return;
        _dialogueBubble?.PresentDialogue(_dialogue, expressionProfile, anchor);
    }

    private void HideDialogue()
    {
        InterruptDialogue("overlay hidden");
        StopLookBackReference("overlay hidden");
        _lookBackScenePrepared = false;
        _dialogueFace?.Restore();
        _dialogueBubble?.ClearDialogue(_dialogue);
    }

    private void TraceDialogue(string stage, string reason)
    {
        _dialogueEvent = _screenAttention?.RecordDialogue(stage, Time.realtimeSinceStartupAsDouble, reason,
            _dialogueTurn, _dialogueEvent);
        if (ChatManager.IsTestMode && _screenTracePath != null)
            Debug.Log($"[M2.2] {stage} turn={_dialogueTurn}");
    }

}
