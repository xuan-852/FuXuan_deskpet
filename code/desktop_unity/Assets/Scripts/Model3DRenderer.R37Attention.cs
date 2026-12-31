#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.M2;
using FuXuanPet.Core.M4;
using UnityEngine;

public static partial class FxRuntime
{
    public static readonly FxPort<Func<ISharedAttention>> R37AttentionPort =
        new FxPort<Func<ISharedAttention>>("attention/shared-factory");

    [FxExport("attention.shared37")]
    static FxUnit SharedAttention37() => FxUnit.Provide("attention.shared37", FxDomain.Startup,
        R37AttentionPort, _ => () => new R37Attention());

    internal static ISharedAttention CreateR37Attention() =>
        DailyGraph && graph.HasPort(R37AttentionPort) ? NewInstance(graph.Read(R37AttentionPort)) : null;
}

// A short orientation towards motion on the authorized window plane. This
// policy has no sensor, no cursor input and no permission to move the root.
// A visible observation may outlive a glance. It never renews the latter.
public interface ISharedAttention
{
    bool Decide(DesktopDecisionSample observation, float curiosity, float absorption, bool canGlance);
    float Weight { get; }
    bool FollowHead { get; }
    bool Live(long epoch, double now);
    bool Witness(long epoch, double now, Vector2 aim, Vector2 eyes, Vector2 head, bool follow);
    void Reset();
}

// Keep authority and output ownership outside the replaceable scorer. Even
// a new provider cannot redirect the target or mutate arms, travel or yaw.
public static class SharedAttentionAdapter
{
    public static bool Offer(this ISharedAttention policy, ref M18Plan plan, M18Input input,
        bool authorized, bool unoccupied)
    {
        var d = input.Desktop;
        if (!authorized || !input.Sense.Flow || !input.Free || input.Cancel || input.Away ||
            input.Revoked || input.Sense.Call || !d.Valid || !d.View.Desktop || d.Control < 0 ||
            !(d.Now >= 0 && d.Now < double.PositiveInfinity))
        {
            policy.Reset();
            return false;
        }
        bool supported = plan.Motive == "ponder" && plan.Brace > 0 &&
            plan.Look == M18Focus.Horizon && plan.Focus == M18Focus.Hand;
        bool empty = plan.Look == M18Focus.None && plan.Focus == M18Focus.None &&
            plan.Reach <= 0 && !plan.Carrying && plan.Brace <= 0;
        bool allowed = unoccupied && d.OnGround && input.Stable && !input.Walking &&
            (empty || supported) && plan.Turn == 0 && plan.Step == 0 && d.View.VisualId > 0;
        if (!policy.Decide(d, input.Drives.Curiosity, input.Drives.Absorption, allowed) || !allowed)
            return false;
        if (!supported) plan.Motive = "glimpse";
        plan.Desktop = true;
        plan.Look = M18Focus.Horizon;
        plan.X = d.View.X;
        plan.Y = d.View.Y;
        plan.FollowWithHead = !supported && policy.FollowHead;
        return true;
    }
}

public sealed class R37Attention : ISharedAttention
{
    long owner = -1;
    int token;
    double last = -1, lastMotion = -1;
    float interest, budget = 1f;
    bool spent;
    GazeDwell witness;
    public bool Looking { get; private set; }
    public float Weight { get; private set; }
    public bool FollowHead => Looking && interest > .29f;

    public void Reset()
    {
        owner = -1;
        token = 0;
        last = lastMotion = -1;
        budget = 1;
        interest = Weight = 0;
        Looking = spent = false;
        witness = default;
    }

    public bool Live(long epoch, double now) =>
        Looking && owner == epoch && now >= last && now-last <= .45;

    // Observe only a view already constructed by DesktopAttention.Track.
    // Permission failure immediately ends the lease, even between decisions.
    public bool Decide(DesktopDecisionSample d, float curiosity, float absorption, bool canGlance)
    {
        var view = d.View;
        if (owner != d.Control || d.Now <= last || d.Now-last > 1) Reset();
        double now = d.Now;
        float dt = last < 0 ? .25f : Mathf.Min(.45f, (float)(now-last));
        last = now;
        owner = d.Control;

        bool charge = Looking;
        bool wasLooking = Looking;
        Looking = false;
        if (token != view.VisualId)
        {
            token = view.VisualId;
            interest = 0;
            lastMotion = -1;
            witness = default;
            wasLooking = false;
        }
        float salience = Mathf.Clamp01(view.Gain);
        if (token > 0 && salience > .02f) lastMotion = now;
        curiosity = Mathf.Clamp01(curiosity);
        absorption = Mathf.Clamp01(absorption);
        float value = salience * (.9f + .32f*curiosity);
        interest = Mathf.Lerp(interest, value, 1-Mathf.Exp(-dt*(value > interest ? 6f : 2f)));

        // Charge attention while looking. Re-arm only after a quiet interval,
        // not each time a tracker replaces its local token during a drag.
        if (charge) budget = Mathf.Max(0, budget - dt*(.62f+.24f*absorption));
        else if (salience <= .02f) budget = Mathf.Min(1, budget + dt*.25f);
        if (budget < .14f) spent = true;
        if (spent && budget >= .82f) spent = false;
        bool mayGlance = canGlance && !spent && (wasLooking || (salience > .02f && budget >= .54f));
        if (!mayGlance || token <= 0 || lastMotion < 0 || now-lastMotion > .65 ||
            interest < (wasLooking ? .075f : .18f+.11f*absorption))
        {
            witness = default;
            return false;
        }

        Looking = true;
        Weight = Mathf.Lerp(.46f,.80f,interest) * Mathf.Lerp(.80f,1f,budget);
        return true;
    }

    // This receipt confirms the bounded eye/head gesture only. Never claim
    // that a peripheral glance reached the full bearing of the window.
    public bool Witness(long epoch, double now, Vector2 aim, Vector2 eyes, Vector2 head, bool follow)
    {
        if (!Live(epoch,now)) return false;
        witness.Commit(now,aim,eyes,head,follow);
        return witness.TryConsume(now);
    }
}

public partial class Model3DRenderer
{
    ISharedAttention _r37Attention;
    bool R37CanObserve(M18Input s) => _r37Attention != null && s.Sense.Flow &&
        s.Free && !s.Away && !s.Revoked && !s.Cancel && !s.Sense.Call &&
        LifeReminder.CanObserveWindows && (_m17Sense?.ObserveWindows ?? false);

    bool R37Glancing => _r37Attention != null && _m18Flow && _m18Plan.Desktop &&
        (_m18Plan.Motive == "glimpse" || _m18Plan.Motive == "ponder") &&
        _m18Plan.Look == M18Focus.Horizon &&
        !M17Walking && !_m18Cancel && !_m17Call && !_lifeQuiet && !_screenAttention.Observing &&
        !_screenAttention.Busy && !DialogueActive && !(_expressionController?.IsSpeaking ?? false) &&
        LifeReminder.CanObserveWindows && _m17Sense != null && _m17Sense.ObserveWindows &&
        !_m17Sense.IsSuppressed && !_m17Sense.IsAway &&
        _r37Attention.Live(_screenAttention.CurrentControl.Epoch,Time.realtimeSinceStartupAsDouble);

    float R37GlanceWeight => Mathf.Clamp01(_r37Attention.Weight);

    void WitnessR37Glance()
    {
        // DynamicGlanceActive equals R37Glancing for legacy policies, so baseline
        // witness behavior is unchanged; context37 non-Flow glances also earn a
        // receipt from the same bounded GazeDwell check. Witness has no feedback
        // into ContextAttention37 planning or budget.
        if (DynamicGlanceActive && _r37Attention.Witness(_m22AimEpoch,Time.realtimeSinceStartupAsDouble,
            _m22Aim,_lookAtController.CurrentEyeAnglesDeg,_lookAtController.CurrentHeadAnglesDeg,
            _m18Plan.FollowWithHead))
        {
            FxRuntime.Report("shared-glance","witnessed");
            if (_actor47 != null && _actor47.Gaze && _actor47.Grant &&
                _actor47.Last.Active && _m18Plan.Motive=="glimpse")
                _actor47.GlanceTicket=_actor47.Last.Ticket;
        }
    }
}
#endif
