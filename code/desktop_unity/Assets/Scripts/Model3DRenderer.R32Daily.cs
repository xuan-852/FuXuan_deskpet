#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using UnityEngine;

public partial class Model3DRenderer
{
    // Diagnostics contain no window names, text or pixels. Review runs are
    // additionally gated by the isolated profile and explicit review switch.
    bool _r32Probing;
    double _r32Next, _r32Start;
    int _r32Samples, _r32Live, _r32Aims, _r32Aligned;
    float _r32MaxLift;

    // One short expression on the existing facial tracks. Neither a directive
    // in the text nor a delayed answer can acquire the rest of the body.
    internal void BeginR32Reply(string preset)
    {
        var controller = _expressionController;
        if (!R32DailyActive || !IsReady || !isActiveAndEnabled || _pet == null ||
            _pet.isPaused || _pet.isDragging || SystemTrayManager.LifeHidden ||
            controller == null || !controller.IsSpeaking ||
            controller.ActiveExpression != "neutral") return;
        PlayExpression(preset, 1.32f);
        if (_r32Probing && R32Talk.Review)
            StartCoroutine(ReviewR32Reply(controller, preset));
    }

    System.Collections.IEnumerator ReviewR32Reply(FuXuanExpressionController face, string preset)
    {
        yield return new WaitForSecondsRealtime(.28f);
        if (!_r32Probing || !R32Talk.Review || !face || face != _expressionController) yield break;
        string brow = preset == "think" ? "ｷﾘｯ1" : preset == "sad" || preset == "shy" ? "困る" : "にこり";
        int index = _meshRenderer && _meshRenderer.sharedMesh ? _meshRenderer.sharedMesh.GetBlendShapeIndex(brow) : -1;
        float weight = index < 0 ? -1f : _meshRenderer.GetBlendShapeWeight(index);
        Debug.Log(FormattableString.Invariant($"[R32TalkFace] preset={preset} now={face.ActiveExpression} speaking={face.IsSpeaking} lip={face.CurrentLipSyncBlend:F3} brow={weight:F2}"));
    }

    void StartR32Review()
    {
        if (!R32DailyActive) return;
        _r32Probing = LifeReview.Enabled && DataPathConfig.IsTestMode &&
            Environment.GetEnvironmentVariable("FX_R32_PROBE") == "1";
        _r32Start = Time.realtimeSinceStartupAsDouble;
        BindR32Gait();
        Debug.Log($"[R32] resident=1 idleTravel=0 autoPerch=0 quiet={R32Daily.QuietPhrases} " +
            $"acting={R32ActingEnabled && _r32Blink >= 0} isolatedTrace={_r32Probing}");
    }

    void ProbeR32Review(float x, float foot, float height, float seat)
    {
        if (!_r32Probing) return;
        double t = Time.realtimeSinceStartupAsDouble - _r32Start;
        _r32Samples++;
        if (M17Active) _r32Live++;
        if (_r32AimFrame == Time.frameCount) _r32Aims++;
        if (_r32Acting.Lift > .01f) _r32Aligned++;
        _r32MaxLift = Mathf.Max(_r32MaxLift, _r32Acting.Lift);
        if (t < _r32Next) return;
        _r32Next = t + (t < 185 ? .5 : 5);
        float blink = _r32Blink >= 0 && _meshRenderer ? _meshRenderer.GetBlendShapeWeight(_r32Blink) : -1;
        Debug.Log(FormattableString.Invariant($"[R32Probe] t={t:F3} frames={_r32Samples} live={_r32Live} ground={_pet.GetGroundFloor():F1} foot={foot:F1} seat={seat:F3} height={height:F1} x={x:F1} walking={(M17Walking?1:0)} aim={_r32Aims} express={_r32Aligned} lift={_r32MaxLift:F3} blink={blink:F2} control={_screenAttention?.CurrentControl.Authority} yaw={Mathf.DeltaAngle(_frontFacingYaw,_smoothYaw):F2} scripted={DialogueActive} phase={_continuum?.State} {R32TravelTrace()}"));
        _r32Samples = _r32Live = _r32Aims = _r32Aligned = 0;
        _r32MaxLift = 0;
    }
}
#endif
