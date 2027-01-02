#if FX_NEXT && (UNITY_EDITOR || FX_DAILY)
using System;
using System.IO;
using System.Text;
using FuXuanPet.Core.M4;
using Newtonsoft.Json;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// A passive observer. Never an input port, never a second body or service writer.
// Distinct resident files. A capture is finite even if the pet keeps running.
internal sealed class FxMachineTrace : IDisposable
{
    const int Limit = 48 * 1024 * 1024;
    const int MaxRows = 48000;
    readonly StreamWriter writer;
    readonly JointSample[] layers = new JointSample[48];
    int used, rows, bytes;
    bool stopped;
    internal long Sequence;
    internal int SampleFrame = -1;
    internal string Owner = "";
    internal long Ticket;
    internal bool Active => !stopped;

    public struct JointSample
    {
        public string writer;
        public int order;
        public float lx, ly, lz, rx, ry, rz;
    }

    internal static FxMachineTrace Start(int seed)
    {
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-fx-trace") < 0) return null;
        try
        {
            var path = Path.Combine(DataPathConfig.DataRoot, "machine-" + Guid.NewGuid().ToString("N") + ".jsonl");
            return new FxMachineTrace(new StreamWriter(new FileStream(path,FileMode.CreateNew,
                FileAccess.Write,FileShare.Read),new UTF8Encoding(false),65536),seed);
        }
        catch (Exception) { FxRuntime.Report("machine-trace","unavailable"); return null; }
    }

    internal FxMachineTrace(StreamWriter sink, int seed)
    {
        writer = sink;
        Write(new { kind="start", version=1, profile=FxRuntime.Profile, seed,
            build=typeof(FxRuntime).Module.ModuleVersionId.ToString("N"),
            kernel=typeof(Next.Host.ResidentController).Module.ModuleVersionId.ToString("N"),
            utc=DateTime.UtcNow.ToString("O"), time=Time.realtimeSinceStartupAsDouble });
    }

    internal void Write(object record)
    {
        if (stopped) return;
        try
        {
            string json = JsonConvert.SerializeObject(record,Formatting.None);
            int size = Encoding.UTF8.GetByteCount(json)+2;
            if (bytes+size+128 > Limit || ++rows > MaxRows)
            {
                writer.WriteLine("{\"kind\":\"limit\"}");
                Dispose();
                return;
            }
            bytes += size;
            writer.WriteLine(json);
            if ((rows & 63)==1) writer.Flush();
        }
        catch (Exception) { Dispose(); }
    }

    internal void Begin(PoseFrame f, IPoseSource source)
    {
        if (stopped) return;
        SampleFrame = Time.frameCount;
        used = 0;
        Sample(f,source?.GetType().Name ?? "rest",int.MinValue);
    }

    internal void Sample(PoseFrame f, string label, int order)
    {
        if (stopped || SampleFrame != Time.frameCount) return;
        if (used == layers.Length) { Dispose(); return; }
        try
        {
            var left = f.WorldMatrix(H.LeftHand).GetColumn(3);
            var right = f.WorldMatrix(H.RightHand).GetColumn(3);
            layers[used++] = new JointSample { writer=label, order=order, lx=left.x, ly=left.y,
                lz=left.z, rx=right.x, ry=right.y, rz=right.z };
        }
        catch (Exception) { Dispose(); }
    }

    internal void Present(Vector2 l, Vector2 r, bool current, long epoch, int request, int published,
        bool suspended, bool degraded, bool granted,
        NativeLive2DOverlay.Cost surface = default, int fieldFrame = -1, float spin = 0, float angle = 0)
    {
        if (stopped || SampleFrame != Time.frameCount || used == 0) return;
        Write(new { kind="pose", seq=Sequence, owner=Owner, ticket=Ticket, frame=SampleFrame,
            time=Time.realtimeSinceStartupAsDouble, epoch, current, request, published,
            suspended, degraded, granted, surface, fieldFrame, spin, angle, lx=l.x, ly=l.y, rx=r.x, ry=r.y,
            stages=new ArraySegment<JointSample>(layers,0,used) });
        SampleFrame = -1;
    }

    public void Dispose()
    {
        if (stopped) return;
        stopped = true;
        try { writer.Dispose(); } catch (IOException) { }
    }
}

public partial class Model3DRenderer
{
    void TraceDecision(M18Input input, M18Plan bid, FxRuntime.BodyPlan resolved, bool submitted,
        bool committed, bool denied, bool refused)
    {
        var a = _actor47;
        var t = a.Machine;
        if (t == null || !t.Active) return;
        var b = bid.Decision47;
        var g = b.Choice;
        var motor = input.NextMotor;
        var p = resolved.Motion.Plan;
        var c = input.Context47;
        var w = a.Work;
        var art = a.Studio;
        t.Owner = g.Id;
        t.Ticket = g.Ticket;
        string reason = !g.Active ? "no-bid" : a.Vetoed ? "workspace" : resolved.Motion.Seated ? "seated" :
            !submitted ? "not-submitted" : _m17.Declined ? "declined" : denied ? "goal-changed" :
            refused ? "interrupted" : !a.Grant ? "withheld" :
            _m17.RequestedGeneration != _m17.PublishedGeneration ? "awaiting-motor" : "admitted";
        t.Write(new {
            kind="decision",seq=++t.Sequence,frame=Time.frameCount,time=Time.realtimeSinceStartupAsDouble,
            now=input.Desktop.Now, epoch=input.Desktop.Control, next=bid.Next,
            clocks=new { observe=FxRuntime.Current?.Pass(FxDomain.Observe), think=FxRuntime.Current?.Pass(FxDomain.Think),
                resolve=FxRuntime.Current?.Pass(FxDomain.Resolve), command=FxRuntime.Current?.Pass(FxDomain.Command),
                present=FxRuntime.Current?.Pass(FxDomain.Present), services=FxRuntime.Current?.Pass(FxDomain.ServiceResult) },
            world=new { input.Free,input.Revoked,input.Cancel,input.Away,input.Stable,input.Walking,
                input.GoalPending,input.Sense.Call, sharedFlow=input.Sense.Flow,
                c.Private,c.PrivateMove,c.Flow,c.Blocked,c.Hands,c.Move,c.Create,c.Target,c.WorkshopId,
                c.Attentive,c.Salience,source=a.Source },
            prior=new { motor.Ticket,motor.Target,motor.Epoch,motor.Requested,motor.Published,
                motor.Admitted,motor.Witnessed,receipt=c.Prior,source=a.ReceiptSource },
            input=b.Input, choice=g, state=b.State, end=b.End, reason,
            workspace=new { w.Brake,w.Clearing,w.RequestPixels,reserved=_reserved37,a.Vetoed,a.DidMove },
            goal=new { p.Motive,look=p.Look.ToString(),p.Step,p.Turn,requestedReach=p.Reach,
                resolved.Goal.Reach,resolved.Goal.Side,resolved.Goal.Lift },
            execution=new { submitted,committed,denied,refused,admitted=a.Grant,declined=_m17.Declined,
                request=_m17.RequestedGeneration,published=_m17.PublishedGeneration,operation=_m17.Operation },
            studio=new { art.Shape,art.Points,art.Total,art.Progress,art.Opacity,art.Finished,art.Paused }
        });
    }

    void TraceCommittedPose(bool current)
    {
        var t = _actor47?.Machine;
        if (t == null || !t.Active || !_animator) return;
        var left = _animator.GetBoneTransform(H.LeftHand);
        var right = _animator.GetBoneTransform(H.RightHand);
        if (!left || !right) return;
        t.Present(M0AnchorScreenPoint(left.position),M0AnchorScreenPoint(right.position),
            current,_m17.ControlEpoch,_m17.RequestedGeneration,_m17.PublishedGeneration,
            _m17.Suspended,M17Degraded,_actor47.Grant,
            _nativeOverlay ? _nativeOverlay.LastPresent : default, _study41?.Last ?? -1,
            _study41?.Rotation?.Spin.y ?? 0, _study41?.Rotation?.Angles.y ?? 0);
    }
}
#endif
