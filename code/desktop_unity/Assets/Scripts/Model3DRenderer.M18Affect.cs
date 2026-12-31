#if UNITY_EDITOR || FX_DAILY
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M4;
using UnityEngine;

public partial class Model3DRenderer
{
    // The original rig and expression compositor own the facial tracks.
    // Modulate their inputs with current evidence, never a playback clock.
    private static readonly string[] M18Muscles =
    {
        "ｷﾘｯ1", "上", "困る", "びっくり", "なごみ", "じと目", "笑い",
        "口角上げ", "お", "口角下げ", "にやり２",
        "怒り", "にこり", "じと目1", "口横缩げ", "照れ", "う", "下", "笑い1", "まばたき"
    };
    private readonly float[] _m18Intensity = new float[M18Muscles.Length];
    private float _m18Effort, _m18Alert, _m18Relief, _m18Concern;
    private float _astralDemand, _astralRelief, _astralGuard;
    private bool _m18OwnsFace;
    private LifeExpression _lifeExpression;
    private float _releaseEyes;
    private float _breath, _unwind, _reserved, _welcomed;
    private float _exhale, _settle, _prevConcentration;

    private void ReleaseM18Face()
    {
        ResetR32Acting();
        if (_m18OwnsFace) _expressionController?.ClearExternalMorphFrame();
        _m18OwnsFace = false;
        _m18Effort = _m18Alert = _m18Relief = _m18Concern = 0;
        _astralDemand = _astralRelief = _astralGuard = 0;
        _lifeExpression = default;
        _releaseEyes = _breath = _unwind = _reserved = _welcomed = 0;
        _exhale = _settle = _prevConcentration = 0;
        _m19?.Clear();
        System.Array.Clear(_m18Intensity, 0, _m18Intensity.Length);
    }

    private void AppraiseM18(M18Plan p)
    {
        if (p.Result == "cancelled" || p.Result == "interrupted" || (_m18Flow && !_personalDrive)) return;
        // Cue renewal is weak evidence of a temporal association. It must
        // not be treated as a confirmed impact or a claim of user intent.
        float confirmation = Mathf.Clamp01(p.Surprise);
        float miss = Mathf.Clamp01(-p.Surprise);
        _m18Alert = Mathf.Max(_m18Alert, .62f * Mathf.Abs(p.Surprise));
        _m18Relief = Mathf.Clamp01(_m18Relief + .68f * confirmation);
        if (p.Result == "late-contact" && p.ContactSide != 0)
            _m18Relief = Mathf.Clamp01(_m18Relief + .48f * _m18Alert);
        _m18Concern = Mathf.Clamp01(_m18Concern + .42f * miss);
        if (p.Result == "blocked" || p.Result == "miss")
            _m18Concern = Mathf.Clamp01(_m18Concern + (p.Result == "miss" ? .57f : .78f));
    }

    private void PresentM18Face(bool user, CompanionActivity activity, float dt)
    {
        if (SoulBridgeEnabled) { SoulPresentFace(); return; }
        if (_expressionController == null || user || (_m18Flow && !_personalDrive && !QuietAttention) || ScreenOwnsPose ||
            (_motionDirector?.IsPlayingAction ?? false))
        {
            ReleaseM18Face();
            return;
        }
        float raised = Mathf.Clamp01(Mathf.Max(_m18Left, _m18Right) - .085f);
        float attention = _m18Plan.Look != M18Focus.None ? .42f : 0;
        float tension = Mathf.Clamp01(attention + _m18Plan.Reach * .43f + raised * .37f);
        _m19?.Step(dt, tension);
        _m18Effort = Mathf.Lerp(_m18Effort, tension, 1 - Mathf.Exp(-dt * 7));
        _m18Alert *= Mathf.Exp(-dt * 2.7f);
        _m18Relief *= Mathf.Exp(-dt * .67f);
        _m18Concern *= Mathf.Exp(-dt * .93f);
        if (_guideHands && _m19 != null) UpdateAstralAppraisal(raised, dt);
        if (_lifeEnabled) ComposeLifeFace(_m18Intensity, activity, raised, dt);
        else ComposeM18Face(_m18Intensity, activity);
        _expressionController.SetExternalMorphFrame(M18Muscles, _m18Intensity, .92f, _lifeEnabled);
        _m18OwnsFace = true;
    }

    private void UpdateAstralAppraisal(float raised, float dt)
    {
        var field = _m18?.Reading;
        float trust = field?.Confidence ?? 0;
        float work = field != null && field.Engaged
            ? Mathf.Clamp01(.14f + .52f * field.Load + .57f * _m18Plan.Pair) * (1 - trust) : 0;
        float ease = Mathf.Min(_astralAccord, .35f + trust);
        float doubtSignal = field != null && field.Engaged && raised > .28f
            ? Mathf.InverseLerp(.54f, .1f, _astralEngagement) * raised : 0;
        _astralDemand = Mathf.Lerp(_astralDemand, work, 1 - Mathf.Exp(-dt * 6));
        _astralGuard = Mathf.Lerp(_astralGuard, doubtSignal, 1 - Mathf.Exp(-dt * 4));
        _astralRelief = Mathf.Lerp(_astralRelief, ease,
            1 - Mathf.Exp(-dt * (ease > _astralRelief ? 7f : 1.5f)));
    }

    private void ComposeLifeFace(float[] w, CompanionActivity activity, float raised, float dt)
    {
        float presented = _m18Plan.Motive == "remind" && _m18Plan.Side != 0
            ? Mathf.InverseLerp(.20f, .55f, _m18Plan.Side > 0 ? _m18Left : _m18Right) : 0;
        _lifeExpression.Step(dt, new LifeExpression.Evidence
        {
            Focus = _lifeFocus, Ease = _lifeEase, Social = _lifeSocial, Urgency = _lifeUrgency,
            Presented = presented,
            Weariness = Mathf.Max(_lifeWeariness, activity == CompanionActivity.PerchRest ? .25f : 0),
            // A supported hand can stay high at rest. Let the actual
            // demand for attention, rather than its height, lead the face.
            Load = QuietVigil ? 0 : Mathf.Max((_m18Plan.Carrying ? .25f : .78f) *
                raised * (1 - presented), _astralDemand),
            Progress = Mathf.Max(_m19?.Satisfaction ?? 0, _astralRelief),
            Surprise = Mathf.Max(_observer?.Surprise ?? _inquiry.Surprise, Mathf.Max(_m18Alert, _m19?.Uncertainty ?? 0)),
            Setback = Mathf.Max(Mathf.Max(_observer?.Doubt ?? Mathf.Max(_inquiry.Doubt,_desktopLook?.Doubt ?? 0),_astralGuard), Mathf.Max(Mathf.Max(_m18Concern, _continuity?.Doubt ?? 0), _m19?.Concern ?? 0)),
            Inquiry = Mathf.Max(_observer?.Focus ?? _inquiry.Interest, Mathf.Max(_m19?.Inquiry ?? 0, .68f * _astralEngagement)),
            Resolve = Mathf.Max(_continuity?.Resolve ?? 0,_m19?.Resolve ?? 0)
        });
        var f = _lifeExpression;
        float address = Mathf.Max(f.Notice, f.Priority * (1 - .75f * f.Offer));
        float warmth = Mathf.Max(f.Smile, .86f * f.Offer);
        float quiet = (1 - f.Concentration) * (1 - f.Concern) * (1 - f.Startle) *
            (1 - f.Resolve) * (1 - warmth);
        // Keep automatic blink and gaze with their existing owners. The
        // eyelids can soften before the mouth commits to the same feeling.
        float study = f.Concentration * (1 - f.Searching);
        float lift = Mathf.Max(f.Searching, .8f * f.Curiosity);
        w[0] = 61 * study;
        w[1] = Mathf.Max(59 * Mathf.Max(f.Startle, address), Mathf.Max(50 * lift, 17 * f.Attention));
        w[2] = Mathf.Max(65 * f.Concern, 13 * f.Tired);
        w[3] = Mathf.Max(Mathf.Max(67 * Mathf.Max(f.Startle, address), 39 * lift),
            Mathf.Max(24 * f.Attention * (1 - f.Offer), 7 * quiet * (1 - f.Tired)));
        w[4] = 7 * f.Tired;
        w[5] = 49 * study;
        w[6] = Mathf.Max(55 * f.Delight, 38 * f.Offer);
        // The compositor restores a default smile below one percent.
        w[7] = 2 + 12 * quiet * (1 - lift) + 68 * warmth;
        w[8] = Mathf.Max(34 * f.PartLips, 47 * f.Notice);
        w[9] = 49 * f.Concern;
        w[10] = 27 * f.Delight * f.Smile;
        w[11] = 22 * f.Resolve * (1 - f.Priority);
        w[12] = 35 * warmth;
        w[13] = Mathf.Max(17 * f.Tired, 39 * f.Concern);
        w[14] = Mathf.Max(31 * f.Resolve * (1 - f.Priority), 18 * study);
        w[15] = 19 * warmth;
        w[16] = 25 * lift;
        w[17] = 13 * study;
        w[18] = 17 * f.Smile * (1 - f.Delight);

        // Don't part the lips until the lifting hand is really there.
        // A look, reminder or user intervention can interrupt the breath.
        float impulse = (_actor47?.Skill.Breath ?? _repose.Breath) * (1 - f.Priority) * (1 - f.Startle);
        _breath = Mathf.Lerp(_breath, impulse, 1 - Mathf.Exp(-dt * (impulse > _breath ? 5 : 7)));
        w[0] *= 1 - _breath;
        w[2] = Mathf.Max(w[2], 34 * _breath);
        w[19] = Mathf.Max(40 * f.Tired, 100 * _breath);
        w[5] *= 1 - _breath;
        w[7] = Mathf.Lerp(w[7],2,_breath);
        w[8] = Mathf.Max(w[8], 76 * _breath);
        w[13] *= 1 - _breath;
        w[16] = Mathf.Max(w[16], 19 * _breath);
        _unwind = Mathf.Lerp(_unwind,_actor47?.Skill.Unwind ?? _repose.Unwind,1 - Mathf.Exp(-dt*5));
        w[19] = Mathf.Max(w[19],95*_unwind);
        if (QuietVigil)
        {
            float rest = _vigil.Closing;
            w[19] = Mathf.Max(w[19],100*rest);
            w[0] *= 1-rest;
            w[7] = Mathf.Lerp(w[7],4,rest);
            w[8] = Mathf.Max(w[8],14*rest);
        }
        // A raised greeting can soften the eyes. A disrupted calculation
        // defers the smile even while both responses meet the viewer.
        float attention = (1-f.Priority)*(1-_breath);
        _reserved = Mathf.Lerp(_reserved,_life.Interrupted*attention,1-Mathf.Exp(-10*dt));
        _welcomed = Mathf.Lerp(_welcomed,_life.Greeting*attention,1-Mathf.Exp(-6*dt));
        w[0] = Mathf.Max(w[0],65*_reserved);
        w[5] = Mathf.Max(w[5],57*_reserved);
        w[11] = Mathf.Max(w[11],26*_reserved);
        w[6] = Mathf.Max(w[6],61*_welcomed);
        w[7] = Mathf.Lerp(Mathf.Max(w[7],72*_welcomed),2,_reserved);
        w[8] = Mathf.Max(w[8],25*_welcomed);
        w[9] = Mathf.Max(w[9],33*_reserved);
        w[12] = Mathf.Max(w[12],44*_welcomed);
        w[15] = Mathf.Max(w[15],27*_welcomed);
        if (LifeReview.Reverie)
        {
            _releaseEyes=Mathf.Lerp(_releaseEyes,_thought.SoftEyes*(1-address),1-Mathf.Exp(-dt*6));
            w[19]=Mathf.Max(w[19],93*_releaseEyes);
            w[5]*=1-_releaseEyes;
            w[7]=Mathf.Max(w[7],38*_thought.Ease);
        }
        // Evidence-driven transition from engagement to calm relaxation.
        // No playback clock: exhale responds only to genuine focus release,
        // and eyelid softening is restrained while still holding an object.
        float safeDt = dt > 0 && !float.IsInfinity(dt) ? Mathf.Min(dt, .1f) : 0;
        bool holdingObject = _m18Plan.Focus == M18Focus.Cue || _m18Plan.Focus == M18Focus.Object ||
            (_m18Plan.Carrying && !(_repose.Composed && _m18Plan.Focus==M18Focus.Hand));
        float attentiveGuard = holdingObject ? .25f : 1f;
        float calmReady = (1 - f.Startle) * (1 - f.Priority) * (1 - f.Concern);
        float releaseDrop = Mathf.Clamp01((_prevConcentration - f.Concentration) * 3.5f) * calmReady;
        _prevConcentration = Mathf.Lerp(_prevConcentration, f.Concentration, 1 - Mathf.Exp(-safeDt * 2.2f));
        float exhaleTarget = Mathf.Max(releaseDrop, .45f * _repose.Relief * (1 - f.Concentration) * calmReady) * attentiveGuard;
        _exhale = Mathf.Lerp(_exhale, exhaleTarget, 1 - Mathf.Exp(-safeDt * (exhaleTarget > _exhale ? 6f : 1.35f)));
        float easeEvidence = Mathf.Max(f.Tired, Mathf.Max(Mathf.Clamp01(_lifeEase), _repose.Relief));
        float settleTarget = (1 - f.Concentration) * Mathf.Clamp01(.35f * f.Tired + .75f * easeEvidence) * calmReady * attentiveGuard;
        _settle = Mathf.Lerp(_settle, settleTarget, 1 - Mathf.Exp(-safeDt * (settleTarget > _settle ? 2.4f : 4.2f)));
        float easeOut = Mathf.Clamp01(Mathf.Max(_exhale, _settle));
        w[0] *= 1 - .72f * easeOut;
        w[5] *= 1 - .65f * easeOut;
        w[14] *= 1 - .65f * easeOut;
        w[17] *= 1 - .65f * easeOut;
        w[4] = Mathf.Max(w[4], 36 * _settle);
        w[7] = Mathf.Max(w[7], 2 + 26 * _settle);
        w[8] = Mathf.Max(w[8], 26 * _exhale);
        float softLid = holdingObject ? Mathf.Min(18f, 24f * easeOut) : Mathf.Max(42f * _settle, 52f * _exhale);
        w[19] = Mathf.Max(w[19], softLid);
        float closing = Mathf.InverseLerp(25,90,w[19]);
        w[3] *= 1 - closing;
        w[4] *= 1 - closing;
        w[5] *= 1 - closing;
        w[6] *= 1 - closing;
        w[13] *= 1 - closing;
        w[7] = Mathf.Max(w[7],32*_unwind);
        w[8] = Mathf.Max(w[8],29*_unwind);
        ComposeR32Acting(w);
    }

    private void ComposeM18Face(float[] w, CompanionActivity activity)
    {
        float quiet = (1 - _m18Effort) * (1 - _m18Alert);
        float rest = quiet * (activity == CompanionActivity.PerchRest ? 1 : .22f);
        float focus = _m18Effort * (1 - _m18Alert);
        float pleasure = _m18Relief * (1 - _m18Alert);
        float doubt = _m18Concern * (1 - _m18Alert) * (1 - _m18Relief);
        w[0] = 36 * focus;
        w[1] = 51 * _m18Alert;
        w[2] = 57 * doubt;
        w[3] = 10 * quiet + 73 * _m18Alert;
        w[4] = 25 * rest;
        w[5] = 21 * focus + 17 * doubt;
        w[6] = 42 * pleasure;
        w[7] = 2 + (15 * quiet + 38 * pleasure) * (1 - doubt);
        w[8] = 36 * _m18Alert;
        w[9] = 33 * doubt;
        w[10] = 30 * pleasure;
        if (_m19 != null)
        {
            // Separate rapidly changing alert from the slower evaluation of
            // a trial. A fly-by produces no victorious smile on its own.
            float alert = Mathf.Max(_m18Alert, _m19.Uncertainty);
            float resolve = _m19.Resolve * (1 - alert);
            float confidence = _m19.Satisfaction * (1 - alert);
            float worry = Mathf.Max(_m18Concern, _m19.Concern) * (1 - alert);
            float effort = _m19.Focus * (1 - alert);
            float question = _m19.Inquiry * (1 - confidence);
            w[0] = 43 * effort * (1 - worry) * (1 - confidence);
            w[1] = 73 * alert;
            w[2] = 62 * worry;
            w[3] = 8 * quiet + 82 * alert;
            w[4] = 19 * rest;
            w[5] = 17 * effort * (1 - confidence);
            w[6] = 26 * confidence;
            w[7] = 2 + 13 * quiet * (1 - worry) + 54 * confidence;
            w[8] = 53 * alert;
            w[9] = 52 * worry;
            w[10] = 33 * confidence;
            w[11] = 40 * resolve;
            w[12] = 41 * confidence;
            w[13] = 46 * worry * (1 - question);
            w[14] = 46 * resolve;
            w[15] = 31 * _m19.Warmth;
            w[16] = 27 * question * (1 - alert);
            w[17] = 21 * effort * (1 - worry);
            w[18] = 20 * _m19.Warmth * (1 - effort);
        }
        if (_guideHands && _m19 != null)
        {
            // An actual deflection is a surprise even if it caught a sleeve.
            // Let her scrutinise it, reserving delight for successful attempts.
            float surprise = Mathf.Max(_m18Alert, _m19.Uncertainty);
            // A high passing light invites curiosity. A low, heavy reading
            // needs concentration; only measured progress can soften it.
            float study = Mathf.Max(_m19.Inquiry, _astralEngagement * .68f) * (1 - surprise);
            float pleased = Mathf.Max(_m19.Warmth, _astralRelief) * (1 - surprise) *
                (1 - .84f * _astralDemand) * (1 - _astralGuard);
            w[0] *= 1 - pleased;
            w[5] *= 1 - pleased;
            w[15] = Mathf.Max(w[15], 25 * pleased);
            w[1] = Mathf.Max(w[1], 42 * study);
            w[2] = Mathf.Max(w[2], 27 * study * (1 - pleased));
            w[3] = Mathf.Max(w[3], 68 * surprise);
            w[5] = Mathf.Max(w[5], 40 * _m19.Resolve * (1 - surprise));
            w[6] = Mathf.Max(w[6], 61 * pleased);
            w[7] = Mathf.Max(w[7], 74 * pleased);
            w[8] = Mathf.Max(w[8], 65 * surprise);
            w[16] = Mathf.Max(w[16], 33 * study * (1 - pleased));
            float concentration = Mathf.Max(_astralGuard, _astralDemand) * (1 - surprise);
            w[0] = Mathf.Max(w[0], 59 * concentration);
            w[5] = Mathf.Max(w[5], 51 * concentration);
            w[7] *= 1 - .82f * concentration;
            w[9] = Mathf.Max(w[9], 38 * _astralGuard);
            w[10] = Mathf.Max(w[10], 38 * pleased);
            w[1] *= 1 - .8f * concentration;
            w[2] *= 1 - .9f * concentration;
        }
    }
}
#endif
