#if UNITY_EDITOR || FX_DAILY
using System;
using FuXuanPet.Core.Autonomy;
using FuXuanPet.Core.M4;
using UnityEngine;

// All inputs are detached values. A decision has no world, pose, tool or motor
// writer. Coordinates use screen fractions from the upper left. Room margins,
// step requests and signed stage offset are in projected body heights.
public readonly struct MindSeed
{
    public readonly int Seed, Hour;
    internal MindSeed(int seed, int hour) { Seed = seed; Hour = hour; }
}

public readonly struct MindObservation
{
    public readonly long Space, Control;
    public readonly double Time;
    public readonly bool Free, Revoked, Away, Canceled, Flow, Called, Valid, OnGround;
    public readonly bool Stable, Walking, Declined, Pending, FamiliarHands;
    public readonly float LeftProgress, RightProgress, LeadSeconds, Speed, GazeX, GazeY;
    public readonly float ActorX, ActorY, Height, Aspect, Facing, LeftRoom, RightRoom, Offset, Stature;
    public readonly float CueX, CueY, CueStrength;
    public readonly int SupportSide;
    public readonly CompanionActivity Activity;
    public readonly CompanionDrives Drives;
    public readonly ResidentView View;
    public readonly bool VisibleObject;
    public readonly Vector3 ObjectPosition, ObjectVelocity, LeftWrist, RightWrist;
    public bool CanAct => Valid && Free && !Revoked && !Canceled && !Called && !Flow && !Away;
    public bool HasCue => CueStrength > .02f;

    internal MindObservation(long space, M18Input input, ResidentView view)
    {
        var d = input.Desktop;
        Space = space; Control = d.Control; Time = d.Now;
        Free = input.Free; Revoked = input.Revoked; Away = input.Away;
        Canceled = input.Cancel; Flow = input.Sense.Flow; Called = input.Sense.Call;
        Valid = d.Valid; OnGround = d.OnGround; Stable = input.Stable; Walking = input.Walking;
        Declined = d.Declined; Pending = input.GoalPending; FamiliarHands = input.FamiliarHands;
        LeftProgress = input.LeftProgress; RightProgress = input.RightProgress; Speed = input.Speed;
        GazeX = d.GazeX; GazeY = d.GazeY; LeadSeconds = input.GoalLeadSeconds;
        ActorX = input.ActorX; ActorY = input.ActorY; Height = input.Height; Aspect = input.Aspect;
        Facing = input.Facing; LeftRoom = d.LeftRoom; RightRoom = d.RightRoom;
        Offset = d.Offset; Stature = d.Stature; SupportSide = input.SupportSide;
        Activity = input.Activity; Drives = input.Drives;
        bool allowed = d.Valid && !input.Revoked && !input.Away && !input.Sense.Flow;
        View = allowed ? view : view.Desktop ? ResidentView.DesktopEmpty : default;
        CueStrength = allowed ? input.Sense.Strength : 0;
        CueX = CueStrength > .02f ? (1 - input.Sense.Cue) * .5f : 0;
        CueY = CueStrength > .02f ? input.CueY : 0;
        VisibleObject = allowed && input.Item.Valid && input.Item.InSight;
        ObjectPosition = VisibleObject ? input.Item.Position : default;
        ObjectVelocity = VisibleObject ? input.Item.Velocity : default;
        LeftWrist = input.Item.LeftWrist; RightWrist = input.Item.RightWrist;
    }
}

public enum MindTarget { None, Cue, Hand, Object, Viewer, Horizon, Desktop }

// A desktop observation can be looked at, never reached for. The host rebinds
// its live position by identity. Arm targets refer to self or a visible prop.
public struct MindProposal
{
    public MindTarget Look, Arm;
    public int VisualId, Side;
    public bool FollowWithHead, HoldTravel, Carrying;
    public float X, Y, Step, Turn;
    public float Reach, Lift, Spread, Pair, Offset, Depth, Bend, Incline, Brace;
}

public interface IMindPlanner
{
    MindProposal Decide(MindObservation observation);
}

public interface IMindObserver
{
    // Post-decision read-only observation of the same sample. No motor output.
    void Observe(MindObservation observation);
}

public sealed class MindObserverBinding
{
    internal readonly Func<MindSeed,IMindObserver> Create;
    internal static readonly MindObserverBinding None = new MindObserverBinding(null);
    internal static readonly MindObserverBinding Soul = new MindObserverBinding(null);
    internal MindObserverBinding(Func<MindSeed,IMindObserver> create) => Create = create;
    public bool Enabled => this != None;
}

public static class FxMind
{
    public static FxUnit Planner(string id, Func<MindSeed,IMindPlanner> create)
    {
        if (create == null) throw new ArgumentNullException(nameof(create));
        return FxUnit.Provide(id, FxDomain.Startup, FxRuntime.Brain, _ => new ResidentStrategy(create));
    }

    public static FxUnit Observer(string id, Func<MindSeed,IMindObserver> create)
    {
        if (create == null) throw new ArgumentNullException(nameof(create));
        return FxUnit.Provide(id, FxDomain.Startup, FxRuntime.Observer, _ => new MindObserverBinding(create));
    }

    // Both active Soul and shadow Soul claim this one resource at startup.
    // Duplicate ownership is rejected by the same rule as a second writer.
    internal static readonly FxPort<bool> SoulOwner = new FxPort<bool>("self/soul-owner");
    internal static FxUnit SoulRole<T>(string id, FxPort<T> port, T role) =>
        FxUnit.Define(id, FxDomain.Startup, Array.Empty<FxPort>(), new FxPort[] {port,SoulOwner},
            (_,output) => { output.Write(port,role); output.Write(SoulOwner,true); });

    static M18Focus Focus(MindTarget target)
    {
        switch (target)
        {
            case MindTarget.None: return M18Focus.None;
            case MindTarget.Cue: return M18Focus.Cue;
            case MindTarget.Hand: return M18Focus.Hand;
            case MindTarget.Object: return M18Focus.Object;
            case MindTarget.Viewer: return M18Focus.Viewer;
            case MindTarget.Horizon: case MindTarget.Desktop: return M18Focus.Horizon;
            default: throw new ArgumentOutOfRangeException(nameof(target));
        }
    }

    internal static M18Plan Translate(MindObservation world, MindProposal p)
    {
        if (!world.CanAct) return default;
        if (p.Look == MindTarget.Desktop)
        {
            if (!world.View.Desktop || p.VisualId <= 0 || p.VisualId != world.View.VisualId) return default;
            p.X = world.View.X; p.Y = world.View.Y;
        }
        if (p.Look == MindTarget.Cue)
        {
            if (!world.HasCue) return default;
            p.X = world.CueX; p.Y = world.CueY;
        }
        if ((p.Look == MindTarget.Object || p.Arm == MindTarget.Object) && !world.VisibleObject)
            return default;
        if (p.Arm != MindTarget.None && p.Arm != MindTarget.Hand && p.Arm != MindTarget.Object)
            throw new InvalidOperationException("An observation is not a reachable object");
        if (!((p.Reach > 0) == (p.Arm != MindTarget.None) && p.Reach >= 0 &&
              (p.Arm == MindTarget.None && p.Look != MindTarget.Hand || p.Side == 1 || p.Side == -1) &&
              p.X >= 0 && p.X <= 1 && p.Y >= 0 && p.Y <= 1 &&
              Math.Abs(p.Step) <= 8 && Math.Abs(p.Turn) <= 180))
            throw new InvalidOperationException("Invalid proposal");
        var plan = new M18Plan {
            Look=Focus(p.Look), Focus=Focus(p.Arm), FollowWithHead=p.FollowWithHead,
            Desktop=p.Look == MindTarget.Desktop, Side=p.Side, HoldTravel=p.HoldTravel,
            Motive=p.Look == MindTarget.Desktop ? "watch" : "provider", Result="none",
            Carrying=p.Carrying, X=p.X, Y=p.Y, Step=p.Step, Turn=p.Turn,
            Reach=p.Reach, Lift=p.Lift, Spread=p.Spread, Pair=p.Pair, Offset=p.Offset,
            Depth=p.Depth, Bend=p.Bend, Incline=p.Incline, Brace=p.Brace
        };
        _ = new M18Goal(plan); // Enforce the same wrist and effort limits before any modifiers.
        return plan;
    }
}
#endif
