#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using System.Text;
using FuXuanPet.Core.M4;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    // Isolated review only. The startup hook runs before InitializeM17,
    // when the neutral mesh is still available for the sole calibration.
    R32GaitTrace _r32Gait;

    void BindR32Gait()
    {
        EndR32Gait();
        if (!R32DailyActive || !LifeReview.Empty || !DataPathConfig.IsTestMode ||
            Environment.GetEnvironmentVariable("FX_R32_PROBE") != "1" ||
            Environment.GetEnvironmentVariable("FX_R32_GAIT") != "1") return;
        try
        {
            var dir = new DirectoryInfo(DataPathConfig.DataRoot);
            if (!dir.FullName.StartsWith(@"E:\FuXuanLab\scratch\", StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(Path.Combine(dir.FullName, "MANIFEST.json"))) return;
            for (var d = dir; d != null; d = d.Parent)
                if ((d.Attributes & FileAttributes.ReparsePoint) != 0) return;
            _r32Gait = new R32GaitTrace();
            _r32Gait.Open(this, Path.Combine(dir.FullName, "r32-gait.csv"));
            _bodyPoseCommit.PoseCommitted += ObserveR32Gait;
        }
        catch (Exception error) { StopR32Gait(error); }
    }

    void ObserveR32Gait(IPoseSource source)
    {
        try { _r32Gait?.Commit(source); }
        catch (Exception error) { StopR32Gait(error); }
    }

    void StopR32Gait(Exception error)
    {
        EndR32Gait();
        Debug.LogWarning("[R32Gait] unavailable " + error.GetType().Name);
    }

    void EndR32Gait()
    {
        if (_r32Gait == null) return;
        if (_bodyPoseCommit != null) _bodyPoseCommit.PoseCommitted -= ObserveR32Gait;
        try { _r32Gait.Close(); }
        catch (Exception error) { Debug.LogWarning("[R32Gait] close " + error.GetType().Name); }
        _r32Gait = null;
    }

    sealed class R32GaitTrace
    {
        static readonly H[] Bones = {
            H.Hips, H.LeftUpperLeg, H.LeftLowerLeg, H.LeftFoot, H.LeftToes,
            H.RightUpperLeg, H.RightLowerLeg, H.RightFoot, H.RightToes,
            H.Spine, H.Chest, H.Neck, H.Head,
            H.LeftShoulder, H.LeftUpperArm, H.LeftLowerArm, H.LeftHand,
            H.RightShoulder, H.RightUpperArm, H.RightLowerArm, H.RightHand
        };
        static readonly int[] Indices = { 0,1,2,3,4,5,6,7,8,9,11,12,13,14,15,16,17,19,20,21,22 };
        const int Arms = 13;
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        readonly StringBuilder row = new StringBuilder(4096);
        readonly Transform[] joints = new Transform[Bones.Length];
        readonly Vector3[] before = new Vector3[Bones.Length], after = new Vector3[Bones.Length];
        int beforeFrame = -1, afterFrame = -1, written;
        Model3DRenderer r;
        StreamWriter writer;
        IResidentMotor model;
        IResidentGaitTrace trace;
        M21Garment fit;
        M21Garment.ContactTrace contact;
        H45SoleReadback shoe;

        public void Open(Model3DRenderer owner, string path)
        {
            r = owner;
            for (int i = 0; i < Bones.Length; i++)
                joints[i] = r._animator.GetBoneTransform(Bones[i]);
            var mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                r._meshRenderer.BakeMesh(mesh);
                shoe = H45SoleReadback.Bind(r._animator, r._meshRenderer, mesh);
            }
            finally { UnityEngine.Object.Destroy(mesh); }
            writer = new StreamWriter(File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read),
                new UTF8Encoding(false), 65536);
            row.Append("wall,t,frame,dt,seq,epoch,plan,tick,requested,published,op,walking,carry,")
                .Append("yaw,heading,desired,requestId,requestMps,planted,suppress,eligible,lean,shift,ppm,stagePx,groundY,")
                .Append("scale,sourceT,age,stageX,stageY,stageZ,rootX,rootY,rootZ,vX,vY,vZ,modelX,modelY,modelZ,fitL,fitR");
            foreach (var phase in new[] { "raw", "map", "fit", "drape", "final" })
                for (int i = phase == "drape" ? Arms : 0; i < Bones.Length; ++i)
                    foreach (var axis in "XYZ") row.Append(',').Append(phase).Append(Bones[i]).Append(axis);
            row.Append(H45SoleReadback.Fields.Replace("45", "Map")).Append(H45SoleReadback.Fields);
            row.Append(",requestYawDeg,packetYaw0Rad,packetYaw1Rad,sampleYawRad");
            row.Append(",trialLFwdM,trialLOutM,trialRFwdM,trialROutM");
            M21Garment.ContactTrace.Header(row);
            row.Append(",poiseWeight45,poiseRest45,poiseGlance45,wristLXpx,wristLYpx,wristRXpx,wristRYpx");
            writer.WriteLine(row);
            writer.Flush();
            Debug.Log("[R32Gait] opened " + shoe.Mapping);
        }

        void Detach()
        {
            // A capture can fail from inside Inspect. Keep callbacks safe
            // until the current projection has unwound, and disarm future ones.
            fit.Stride = null;
            fit.ObserveProjection -= Projection;
            fit.InspectHand -= Inspect;
        }

        void Inspect(bool left, R32Garment.Arm old, R32Garment.Arm next,
            Quaternion solved, Quaternion upper, Quaternion bend)
        {
            try { contact.Examine(r._springBone,left,old,next,solved,upper,bend); }
            catch (Exception error) { r.StopR32Gait(error); }
        }

        public void Close()
        {
            if (fit != null) Detach();
            writer?.Dispose();
            Debug.Log("[R32Gait] rows=" + written);
        }

        // Sample the garment's actual inputs and outputs. Registering a
        // diagnostic layer could reorder other layers with equivalent order.
        void Projection(PoseFrame frame, bool projected)
        {
            try
            {
                var dst = projected ? after : before;
                for (int i = projected ? Arms : 0; i < Bones.Length; ++i)
                    if (joints[i]) dst[i] = frame.WorldMatrix(Bones[i]).GetColumn(3);
                if (projected)
                {
                    contact.After();
                    afterFrame = Time.frameCount;
                }
                else
                {
                    contact.Before(frame, r.M17Walking || model.Operation == "stop" || model.Operation == "face");
                    beforeFrame = Time.frameCount;
                }
            }
            catch (Exception error) { r.StopR32Gait(error); }
        }

        void Value(double v) => row.Append(',').Append(v.ToString("F6", Invariant));
        void Vector(Vector3 v) { Value(v.x); Value(v.y); Value(v.z); }

        public void Commit(IPoseSource source)
        {
            if (model != r._m17 || fit != r._m21Fit)
            {
                if (fit != null) Detach();
                model = r._m17;
                fit = null;
                trace = model?.GaitTrace;
                if (model != null && trace == null)
                    throw new NotSupportedException("This motor does not support gait capture");
                fit = r._m21Fit;
                if (model != null && fit != null)
                {
                    if (trace.BeforeSupport == null) trace.ObserveRetarget(r._bodyPoseCommit);
                    contact = new M21Garment.ContactTrace(fit,r._proceduralMotion.LocalCharacterForward);
                    fit.ObserveProjection += Projection;
                    fit.InspectHand += Inspect;
                    r.ConfigureR32Arm(fit);
                }
                return;
            }
            int frame = Time.frameCount;
            if (model == null || source != r._motion || !r.M17Active || !model.BodyState.IsValid ||
                r._motion.ActivePoseSourceId != PoseSourceId.Locomotion ||
                beforeFrame != frame || afterFrame != frame || trace.BeforeSupport?.HasRootPose != true) return;
            beforeFrame = afterFrame = -1;
            var state = model.BodyState;
            double wall = Time.realtimeSinceStartupAsDouble;
            row.Clear().Append(wall.ToString("F6", Invariant));
            Value(wall - r._r32Start);
            row.Append(',').Append(frame);
            Value(Time.deltaTime);
            row.Append(',').Append(state.Sequence).Append(',').Append(model.Current.ControlEpoch)
                .Append(',').Append(model.PlanId).Append(',').Append(trace.Tick)
                .Append(',').Append(model.RequestedGeneration).Append(',').Append(model.PublishedGeneration)
                .Append(',').Append(model.Operation).Append(',').Append(r.M17Walking ? 1 : 0)
                .Append(',').Append(model.Carrying ? 1 : 0);
            Value(model.Current.Yaw);
            Value(model.RequestedHeading);
            Value(trace.RequestedSpeed);
            row.Append(',').Append(trace.LastRequestId);
            Value(trace.LastRequestSpeed);
            row.Append(',').Append(trace.ObservedPlant ? 1 : 0).Append(',').Append(model.SuppressFootLock ? 1 : 0)
                .Append(',').Append(model.Balance.Eligible ? 1 : 0);
            Value(model.Balance.Lean);
            Value(model.Balance.GoalMetres);
            Value(FuXuan3DDefaults.BasePixelHeight * r.modelScale / r._modelHeightMeters);
            Value(r.StageCenter);
            Value(r.isolatedWorldOrigin.y - r._motion.SeatProjection);
            Value(trace.RigScale);
            Value(model.SourceSeconds);
            Value(MotionBodyState.Now - state.Timestamp);
            Vector(model.Position);
            Vector(state.RootPosition.Value);
            Vector(state.LinearVelocity.Value);
            Vector(r._bodyPoseCommit.transform.position);
            row.Append(',').Append((int)fit.LeftTrial).Append(',').Append((int)fit.RightTrial);
            // raw includes source travel. map is local to the zero-origin
            // stage. fit/drape/final and final sole samples are in world space.
            foreach (int index in Indices) Vector(trace.ObservedJoint(index));
            var map = trace.BeforeSupport;
            for (int i = 0; i < Bones.Length; ++i)
                if (joints[i]) Vector(map.WorldMatrix(Bones[i]).GetColumn(3)); else row.Append(",,,");
            for (int i = 0; i < Bones.Length; ++i)
                if (joints[i]) Vector(before[i]); else row.Append(",,,");
            for (int i = Arms; i < Bones.Length; ++i)
                if (joints[i]) Vector(after[i]); else row.Append(",,,");
            foreach (var joint in joints)
                if (joint) Vector(joint.position); else row.Append(",,,");
            shoe.Preview(map, out var lh, out var lf, out var rh, out var rf);
            row.Append(H45SoleReadback.Csv(lh, lf, rh, rf)).Append(shoe.Trace());
            // Current request, not necessarily the intent behind an older
            // packet. Compare requested/published before claiming alignment.
            Value(-model.RequestedHeading);
            Value(trace.PacketYaw0Rad);
            Value(trace.PacketYaw1Rad);
            Value(trace.SampleYawRad);
            Value(fit.LeftWristChange.x);
            Value(fit.LeftWristChange.y);
            Value(fit.RightWristChange.x);
            Value(fit.RightWristChange.y);
            contact.Write(row);
            var committed = r._bodyPoseCommit.Frame;
            Value(committed.PoiseWeight37);
            Value(committed.PoiseRest37 ? 1 : 0);
            Value(committed.PoiseGlance45 ? 1 : 0);
            void Wrist(H bone)
            {
                var hand = r._animator.GetBoneTransform(bone);
                if (!hand || !r._overlayCamera) { row.Append(",,"); return; }
                Vector2 pt = r.M0AnchorScreenPoint(hand.position);
                Value(pt.x);
                Value(pt.y);
            }
            Wrist(H.LeftHand);
            Wrist(H.RightHand);
            writer.WriteLine(row);
            if (++written % 64 == 0) writer.Flush();
        }
    }
}
namespace FuXuanPet.Core.M4
{
    public sealed partial class M21Garment
    {
        // Owned solely by the isolated gait recorder. The regular contact
        // solve has no telemetry branch or extra calculations in its arm loop.
        internal Action<bool,R32Garment.Arm,R32Garment.Arm,Quaternion,Quaternion,Quaternion> InspectHand;

        internal sealed class ContactTrace
        {
            static readonly string[] Fields = {
                "HandFwd","HandOut","HandUp","FingerFwd","FingerOut","FingerUp",
                "PalmBodyGapM","PalmSideGapM","TipBodyGapM","TipSideGapM","DistalBodyGapM","DistalSideGapM",
                "RadialFwd","NormalFwd","NormalOut","NearM","BodyM","ClothM","TrimM",
                "YieldM","CorrectionFwdM","CorrectionOutM","CorrectionM","UncappedDeg",
                "PalmDrapeGapM","TipDrapeGapM","HandY","NearY","NearTangent"
            };
            static readonly string[] Checks = {
                "PalmGate","PalmOldM","PalmNewM","PalmPointOldM","PalmPointNewM",
                "FingerGate","FingerOldM","FingerNewM","FingerPointOldM","FingerPointNewM",
                "RodGate","RodOldM","RodNewM","IntentFwdM","IntentOutM","IntentDeg"
            };
            sealed class Reading
            {
                internal readonly float[] Data = new float[Fields.Length];
                internal Vector3 Side, Ray, Palm, Tip;
                internal readonly float[] Trial = new float[Checks.Length];
                internal Matrix4x4 Hand;
                internal Vector3 Origin, Normal;
                internal bool Captured, Attempted;
                internal float WristDegrees;
            }

            readonly M21Garment fit;
            readonly Vector3 forward;
            readonly Point[] body, cloth, trim;
            readonly Reading[] sides = { new Reading(), new Reading() };
            Quaternion basis;

            internal ContactTrace(M21Garment fit, Vector3 forward)
            {
                this.fit = fit;
                this.forward = Vector3.ProjectOnPlane(forward,Vector3.up).normalized;
                body = Array.FindAll(fit.section,p => p.Surface == Kind.Body);
                cloth = Array.FindAll(fit.section,p => p.Surface == Kind.Cloth);
                trim = Array.FindAll(fit.section,p => p.Surface == Kind.Trim);
            }

            internal static void Header(StringBuilder row)
            {
                row.Append(",m21Scale");
                foreach (string side in new[] { "L","R" })
                    foreach (string name in Fields) row.Append(",m21").Append(side).Append(name);
                row.Append(",m21LWristReliefDeg,m21RWristReliefDeg");
                foreach (string side in new[] { "L","R" })
                    foreach (string name in Checks) row.Append(",m21").Append(side).Append(name);
            }

            internal void Write(StringBuilder row)
            {
                row.Append(',').Append(fit.scale.ToString("F6",CultureInfo.InvariantCulture));
                foreach (var side in sides)
                    foreach (float v in side.Data)
                    {
                        row.Append(',');
                        if (side.Captured && !float.IsNaN(v))
                            row.Append(v.ToString("F6",CultureInfo.InvariantCulture));
                    }
                foreach (var side in sides)
                {
                    row.Append(',');
                    if (side.Captured) row.Append(side.WristDegrees.ToString("F6",CultureInfo.InvariantCulture));
                }
                foreach (var side in sides)
                    foreach (float v in side.Trial)
                    {
                        row.Append(',');
                        if (side.Attempted && !float.IsNaN(v) && !float.IsInfinity(v))
                            row.Append(v.ToString("F6",CultureInfo.InvariantCulture));
                    }
            }

            // Before M21: preserve the real source orientation and independently
            // evaluate the original three-direction plane on that same input.
            internal void Before(PoseFrame pose, bool moving)
            {
                sides[0].Captured = sides[1].Captured = false;
                sides[0].Attempted = sides[1].Attempted = false;
                if (!moving || forward.sqrMagnitude < .99f) return;
                basis = pose.WorldRotation(H.Hips)*fit.inverseRest;
                Vector3 origin = LocalCentre(pose);
                for (int i=0; i<2; ++i)
                    Sample(pose,origin,fit.arms[i],sides[i]);
            }

            void Sample(PoseFrame pose, Vector3 origin, Arm arm, Reading sample)
            {
                bool left = arm.Wrist == H.LeftHand;
                H knuckle = left ? H.LeftMiddleProximal : H.RightMiddleProximal;
                H end = left ? H.LeftMiddleDistal : H.RightMiddleDistal;
                if (!pose.HasBone(knuckle) || !pose.HasBone(end)) return;
                Matrix4x4 hand = pose.WorldMatrix(arm.Wrist);
                Vector3 shoulder = pose.WorldMatrix(arm.Upper).GetColumn(3);
                Quaternion inverse = Quaternion.Inverse(basis);
                Vector3 Local(Vector3 point) => inverse*(point-origin);
                Vector3 side = Vector3.Cross(Vector3.up,forward);
                if (Vector3.Dot(Local(shoulder),side) < 0) side = -side;
                Vector3 centre = hand.MultiplyPoint3x4(arm.Centre);
                Vector3 local = Local(centre);
                Vector3 radial = new Vector3(local.x,0,local.z).normalized;
                Vector3 wrist = Local(hand.GetColumn(3));
                Vector3 middle = Local(pose.WorldMatrix(knuckle).GetColumn(3));
                Vector3 distal = Local(pose.WorldMatrix(end).GetColumn(3));
                Vector3 direction = (middle-wrist).normalized;
                Vector3 finger = (distal-middle).normalized;
                if (direction.sqrMagnitude < .99f || finger.sqrMagnitude < .99f ||
                    radial.sqrMagnitude < .99f) return;
                // Palm is the wrist-to-MCP midpoint. Tip is the distal extreme
                // of the calibrated M21 hand mesh along the measured finger.
                // Also retain the actual distal joint as a separate landmark.
                Vector3 palm = (wrist+middle)*.5f, tip = default;
                float far = float.NegativeInfinity;
                foreach (Vector3 vertex in arm.Palm)
                {
                    Vector3 p = Local(hand.MultiplyPoint3x4(vertex));
                    float extent = Vector3.Dot(p-middle,finger);
                    if (extent > far) { far = extent; tip = p; }
                }
                float Near(Vector3 n, out Vector3 nearest)
                {
                    float depth = float.MaxValue;
                    nearest = default;
                    foreach (Vector3 vertex in arm.Hull)
                    {
                        Vector3 p = hand.MultiplyPoint3x4(vertex)-origin;
                        float d = Vector3.Dot(p,basis*n);
                        if (d < depth) { depth = d; nearest = inverse*p; }
                    }
                    return depth;
                }
                float Need(Vector3 n) => Support(fit.section,n,local.y,fit.scale)-Near(n,out _);
                float height = Support(fit.section,radial,local.y,fit.scale);
                float raw = height-Near(radial,out _);
                Vector3 normal = radial;
                if (raw > 0 && height > 0)
                {
                    Vector3 t = new Vector3(-radial.z,0,radial.x);
                    normal = ClosestNormal(radial,t,raw,Need(.8660254f*radial+.5f*t),
                        Need(.8660254f*radial-.5f*t),fit.scale);
                }
                float near = Near(normal,out Vector3 inward);
                // These are signed lateral margins to the original planes at
                // the landmark's own height, not Euclidean mesh distances.
                float Gap(Vector3 p, Point[] section) =>
                    Vector3.Dot(p,side)-Support(section,side,p.y,fit.scale);
                var v = sample.Data;
                v[0]=Vector3.Dot(direction,forward); v[1]=Vector3.Dot(direction,side); v[2]=direction.y;
                v[3]=Vector3.Dot(finger,forward); v[4]=Vector3.Dot(finger,side); v[5]=finger.y;
                v[6]=Gap(palm,body); v[7]=Gap(palm,fit.section);
                v[8]=Gap(tip,body); v[9]=Gap(tip,fit.section);
                v[10]=Gap(distal,body); v[11]=Gap(distal,fit.section);
                v[12]=Vector3.Dot(radial,forward); v[13]=Vector3.Dot(normal,forward);
                v[14]=Vector3.Dot(normal,side); v[15]=near;
                v[16]=Support(body,normal,local.y,fit.scale);
                v[17]=Support(cloth,normal,local.y,fit.scale);
                v[18]=Support(trim,normal,local.y,fit.scale);
                v[26]=local.y; v[27]=inward.y;
                v[28]=inward.z*normal.x-inward.x*normal.z;
                sample.Side=side; sample.Ray=centre-shoulder; sample.Palm=palm; sample.Tip=tip;
                sample.Hand=hand; sample.Origin=origin; sample.Normal=normal;
                sample.Captured=true;
            }

            struct Section
            {
                internal R32Garment.Band Old, Next, PointOld, PointNext;

                internal void Include(Vector3 before, Vector3 after, Vector3 normal)
                {
                    // Track one identical vertex across both alternatives. Its
                    // neighbourhood can differ from the full regional maximum.
                    if (!Next.Valid || Vector3.Dot(after,normal) < Next.Near)
                    {
                        PointOld = PointNext = default;
                        PointOld.Include(before,normal);
                        PointNext.Include(after,normal);
                    }
                    Old.Include(before,normal);
                    Next.Include(after,normal);
                }
            }

            // Read the first geometrically viable proposal, whether later
            // accepted, rejected, or retried at half size. No mesh is exported.
            internal void Examine(FuXuanSpringBone spring, bool left,
                R32Garment.Arm old, R32Garment.Arm next, Quaternion solved, Quaternion upper, Quaternion bend)
            {
                int index = left ? 0 : 1;
                var m = sides[index];
                if (!m.Captured) return;
                var arm = fit.arms[index];
                var n = m.Normal;
                float scale = fit.scale;
                Quaternion inv = Quaternion.Inverse(basis);
                float length2 = (old.Knuckle-old.Wrist).sqrMagnitude;
                Section palm = default, fingers = default;
                Vector3 wrist = m.Hand.GetColumn(3);
                foreach (var v in arm.Palm)
                {
                    Vector3 ray = m.Hand.MultiplyPoint3x4(v)-wrist;
                    Vector3 before = inv*(old.Wrist-m.Origin+solved*ray);
                    Vector3 after = inv*(next.Wrist-m.Origin+upper*(bend*ray));
                    if (ray.sqrMagnitude < length2) palm.Include(before,after,n);
                    else fingers.Include(before,after,n);
                }
                float Gap(R32Garment.Band band, int kind)
                {
                    if (!band.Valid) return float.NaN;
                    if (kind == 1) return band.Near-Support(body,n,band.Height,scale);
                    if (kind == 2) return band.Near-Support(fit.section,n,band.Height,scale,band);
                    return band.Near-band.DrapeLimit(fit.drape.Panel,n,scale);
                }
                // Region 1 palm / 2 finger. Kind 1 hard body / 2 fitted /
                // 3 live cloth. Each site retains its own reference margin.
                void Inspect(Section region,int start)
                {
                    for (int kind=1; kind<=3; ++kind)
                    {
                        float oldGap=Gap(region.Old,kind), nextGap=Gap(region.Next,kind);
                        float required=kind==1 ? 0 : Mathf.Min(.005f*scale,oldGap);
                        if (nextGap >= required) continue;
                        m.Trial[start]=kind;
                        m.Trial[start+1]=oldGap;
                        m.Trial[start+2]=nextGap;
                        m.Trial[start+3]=Gap(region.PointOld,kind);
                        m.Trial[start+4]=Gap(region.PointNext,kind);
                        return;
                    }
                }
                Array.Clear(m.Trial,0,m.Trial.Length);
                Inspect(palm,0);
                Inspect(fingers,5);
                // Rod tens 1 sleeve / 2 skirt / 3 trim. Units 1 forearm /
                // 2 palm / 3 finger. -1 is missing evidence.
                Vector3 rod = spring == null ? new Vector3(-1,0,0) : spring.ReadR32Obstacle(left,old,next);
                m.Trial[10]=rod.x; m.Trial[11]=rod.y; m.Trial[12]=rod.z;
                m.Trial[13]=Vector3.Dot(next.Wrist-old.Wrist,basis*forward);
                m.Trial[14]=Vector3.Dot(next.Wrist-old.Wrist,basis*m.Side);
                m.Trial[15]=fit.HandRelief ? Quaternion.Angle(Quaternion.identity,bend) :
                    Quaternion.Angle(solved,upper);
                m.Attempted=true;
            }

            // After M21: the actual filtered pressure and previous-frame drape
            // are now available. Do not integrate pressure a second time.
            internal void After()
            {
                for (int i=0; i<2; ++i)
                {
                    var sample = sides[i];
                    if (!sample.Captured) continue;
                    ArmContact contact = fit.arms[i].Contact;
                    Vector3 offset = contact.Applied;
                    float length = sample.Ray.magnitude;
                    float x = Vector3.Dot(sample.Ray,(basis*offset).normalized);
                    float Gap(Vector3 p)
                    {
                        var band = new R32Garment.Band();
                        band.Include(p,sample.Side);
                        return Vector3.Dot(p,sample.Side)-band.DrapeLimit(fit.drape.Panel,sample.Side,fit.scale);
                    }
                    var v = sample.Data;
                    v[19]=contact.Yielded; v[20]=Vector3.Dot(offset,forward);
                    v[21]=Vector3.Dot(offset,sample.Side); v[22]=offset.magnitude;
                    v[23]=length > .00001f && offset.sqrMagnitude >= 1e-9f ?
                        (Mathf.Acos(Mathf.Clamp(x/length,-1,1))-
                         Mathf.Acos(Mathf.Clamp((x+offset.magnitude)/length,-1,1)))*Mathf.Rad2Deg : 0;
                    v[24]=Gap(sample.Palm); v[25]=Gap(sample.Tip);
                    sample.WristDegrees=fit.HandRelief ? fit.arms[i].Recovery : 0;
                }
            }
        }
    }
}
#endif
