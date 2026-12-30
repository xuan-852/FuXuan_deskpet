#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.M4;
using UnityEngine;

public partial class Model3DRenderer
{
    // Matching provides locomotion but no measured hand-goal channel. Keep the
    // mind sampling, and explicitly decline autonomous motor ownership.
    private void StepMatchingResident()
    {
        if (!_overlayOwnerActive || _companionRuntime == null || _m17Sense == null ||
            _screenAttention == null || _pet == null || SystemTrayManager.LifeHidden) return;
        double now = Time.realtimeSinceStartupAsDouble;
        if (now < _m17NextSense) return;
        _m17NextSense = now + .25;
        if (_dailyChat == null) _dailyChat = GetComponent<ChatManager>();
        if (_dailyBubble == null) _dailyBubble = GetComponent<ChatBubble>();
        _m17Sense.WorkspaceEnabled = false;
        var raw = NextM17Observation();
        var input = new M18Input {
            Sense = raw, Activity = _m17Drive.Activity, Drives = _m17Drive.Drives,
            ActorX = StageCenter / (float)Mathf.Max(1, Screen.width), ActorY = .5f,
            Height = Mathf.Max(.01f, FuXuan3DDefaults.BasePixelHeight * modelScale / Mathf.Max(1, Screen.height)),
            Aspect = Screen.width / (float)Mathf.Max(1, Screen.height), CueY = _m17Sense.CueY,
            CellX = _m17Sense.CellX, CellY = _m17Sense.CellY,
            LeftProgress = -1, RightProgress = -1, GoalPending = true, Free = false,
            Away = _m17Sense.IsAway, Revoked = _m17Sense.IsSuppressed, Cancel = DailyUserActive
        };
        long epoch = _screenAttention.CurrentControl.Epoch;
        _companionRuntime.Receive(input,epoch,now);
        var sample = new DesktopDecisionSample(now,epoch,ResidentView.DesktopEmpty) {
            Stature = _modelHeightMeters, OnGround = _pet.onGround,
            Valid = !input.Revoked && !input.Away, Declined = true, Operation = "unknown"
        };
        input.Desktop = sample;
        FxRuntime.Plan(input,_companionRuntime,PlanDesktopInput);
        FxRuntime.Report("decision","observing-m4");
    }
}
#endif
