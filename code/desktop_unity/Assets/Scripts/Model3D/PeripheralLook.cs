#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// A short-lived, explicitly permitted point in the same world space as the rig.
// The producer owns perception and expiry. No desktop or scene access here.
public readonly struct PeripheralPoint
{
    public readonly Vector3 World;
    public readonly double Observed;
    public readonly double Expires;
    public readonly long Epoch;

    public PeripheralPoint(Vector3 world, double observed, double expires, long epoch)
    {
        World = world;
        Observed = observed;
        Expires = expires;
        Epoch = epoch;
    }

    public bool TryBearing(Vector3 eyes, double now, long epoch, out Vector2 angle)
    {
        angle = default;
        if (Epoch != epoch || !(Observed <= now && now < Expires && now - Observed <= .3)) return false;
        Vector3 d = World - eyes;
        if (!(d.sqrMagnitude < 100 && d.z < -.10f)) return false;
        angle = new Vector2(Mathf.Atan2(-d.x,-d.z),Mathf.Atan2(-d.y,new Vector2(d.x,d.z).magnitude))
            * Mathf.Rad2Deg;
        return Mathf.Abs(angle.x) <= 60 && Mathf.Abs(angle.y) <= 36;
    }
}

// A causal response to a currently visible point. Short transients are for
// the eyes only. Slower parts follow the actual state of the faster part.
public sealed class PeripheralResponse
{
    public Vector2 Aim { get; private set; }
    public Vector2 Head { get; private set; }
    public Vector2 Torso { get; private set; }
    public float Load { get; private set; }
    public float Elbow { get; private set; }
    public float Wrist { get; private set; }
    public float Weight { get; private set; }
    public float TorsoWeight { get; private set; }
    public bool Seeing { get; private set; }
    public float Dwell { get; private set; }

    Vector2 headV, chestV, fixation;
    float elbowV, wristV, loadV, strengthV, followV, seen;
    long generation = -1;

    public void Reset()
    {
        Head = Torso = Aim = headV = chestV = fixation = default;
        TorsoWeight = followV = 0;
        Weight = Elbow = Wrist = Load = elbowV = wristV = loadV = strengthV = seen = Dwell = 0;
        Seeing = false;
    }

    public void Step(PeripheralPoint? point, Vector3 eyes, Vector2 measuredHead, Vector2 measuredEyes,
        double now, long epoch, bool permitted, float dt)
    {
        if (!permitted || epoch < generation || !(dt > 0 && dt <= .12f))
        {
            Reset();
            return;
        }
        if (generation != epoch) { Reset(); generation = epoch; }
        Vector2 demand = default;
        Seeing = point.HasValue && point.Value.TryBearing(eyes, now, epoch, out demand);
        if (!Seeing) demand = default;
        if (!Seeing || (fixation - demand).sqrMagnitude > 25)
        {
            Dwell = 0;
            fixation = demand;
        }
        Aim = demand;
        seen = Seeing ? seen + dt : 0;
        Vector2 error = Aim - measuredHead - measuredEyes;
        if (Seeing && error.sqrMagnitude < 25) Dwell += dt;
        else Dwell = 0;

        bool follow = seen >= .085f;
        float response = follow ? .16f : .24f;
        float w = Mathf.SmoothDamp(Weight, follow ? 1 : 0, ref strengthV, response, 9, dt);
        Weight = Mathf.Clamp01(w);
        var desired = follow ? new Vector2(Mathf.Clamp(Aim.x * .82f,-43,43),
            Mathf.Clamp(Aim.y * .81f,-23,23)) : Vector2.zero;
        Head = Vector2.SmoothDamp(Head, desired, ref headV, response, 310, dt);
        Torso = Vector2.SmoothDamp(Torso, Head, ref chestV, .22f, 230, dt);
        TorsoWeight = Mathf.SmoothDamp(TorsoWeight, Weight, ref followV, .22f, 9, dt);
        // Tilt into the field, then relax slightly once the point has settled.
        float effort = Mathf.InverseLerp(4,32,Torso.magnitude) *
            (1 - .15f * Mathf.SmoothStep(0,1,Mathf.InverseLerp(.25f,1.10f,Dwell)));
        Load = Mathf.SmoothDamp(Load, effort, ref loadV, .15f, 7f, dt);
        float side = Mathf.Clamp(-Torso.x / 26f,-1f,1f);
        Elbow = Mathf.SmoothDamp(Elbow,Load * side,ref elbowV,.12f,7,dt);
        Wrist = Mathf.SmoothDamp(Wrist,Elbow,ref wristV,.15f,7,dt);
    }

    public Vector2 EyeDrive(Vector2 measuredHead)
    {
        var residual = Aim - measuredHead;
        return new Vector2(Mathf.Clamp(residual.x/11f,-1,1), Mathf.Clamp(residual.y/7.5f,-1,1)) *
            (Seeing ? 1f : Weight);
    }
}

// Corrections run only on a valid locomotion frame and before hand shaping,
// garment clearance and eye placement. There is no transform writer here.
public sealed class PeripheralLook : IPoseLayer
{
    public int Order => 6;
    public readonly PeripheralResponse Response = new PeripheralResponse();
    public Vector2 MeasuredHead { get; private set; }
    public Vector2 MeasuredChest { get; private set; }
    public Vector2 BaseHead { get; private set; }
    public Vector2 BaseChest { get; private set; }
    public Vector2 Wrists => new Vector2(Mathf.Clamp01(Response.Wrist * 3),
        Mathf.Clamp01(-Response.Wrist * 3));
    readonly Quaternion headRest, chestRest;
    internal readonly Vector3 MarkerOrigin;
    readonly MotionCerebellum motion;
    int accepted = -1, viewer = -1;

    public PeripheralLook(BodyPoseCommit body, MotionCerebellum owner, float frontYaw)
    {
        motion = owner;
        var rest = new PoseFrame();
        rest.Bind(body.transform,body.Rig);
        rest.SetRootPose(Vector3.zero, Quaternion.Euler(0,frontYaw,0));
        MarkerOrigin = rest.WorldMatrix(H.Head).GetColumn(3);
        headRest = Quaternion.Inverse(rest.WorldRotation(H.Head));
        chestRest = Quaternion.Inverse(rest.WorldRotation(H.Chest));
    }

    static Vector2 Angles(Quaternion rotation)
    {
        var dir = rotation * Vector3.back;
        return new Vector2(Mathf.Atan2(-dir.x,-dir.z),
            Mathf.Atan2(-dir.y, new Vector2(dir.x,dir.z).magnitude)) * Mathf.Rad2Deg;
    }

    public void Observe(Animator rig)
    {
        MeasuredHead = Angles(rig.GetBoneTransform(H.Head).rotation * headRest);
        MeasuredChest = Angles(rig.GetBoneTransform(H.Chest).rotation * chestRest);
    }

    public void Release()
    {
        accepted = -1;
        Response.Reset();
    }

    // Call on authorized frames only, after attention arbitration. A null
    // sample is normal target loss. Ownership loss uses Release immediately.
    public void Track(PeripheralPoint? point, Vector3 eyes, Vector2 measuredEyes,
        double now, long epoch, float dt, bool enhanced)
    {
        Response.Step(point, eyes, MeasuredHead, measuredEyes, now, epoch, true, dt);
        accepted = enhanced ? Time.frameCount : -1;
        var goal = Response.Aim;
        var drive = enhanced ? Response.EyeDrive(MeasuredHead)
            : new Vector2(Mathf.Clamp(goal.x / 25f,-1,1), Mathf.Clamp(goal.y / 29f,-1,1));
        motion.SetGaze(drive,!enhanced);
    }

    // A direction from the camera, not a guessed point on the desktop.
    // This caller only owns the upper body. No hand or target reservation.
    internal void FaceViewer(bool waiting, Vector3 origin, Vector3 direction, Vector2 eyes,
        double now,long epoch,float dt)
    {
        PeripheralPoint? point = waiting
            ? new PeripheralPoint(origin + direction.normalized, now, now+.15, epoch)
            : (PeripheralPoint?)null;
        Track(point,origin,eyes,now,epoch,dt,true);
        viewer = accepted;
    }

    static void Rotate(PoseFrame pose,H bone,float yaw,float pitch,float roll)
    {
        pose.AddWorldRotation(bone, Vector3.up, yaw);
        pose.AddWorldRotation(bone, Vector3.left, pitch);
        pose.AddWorldRotation(bone, Vector3.forward, roll);
    }

    internal int SampleFrame { get; private set; } = -1;
    internal Quaternion Left, Right, Finger;
    internal float WristTurn, ElbowTurn, RightWristTurn, RightElbowTurn;
    public void ApplyPose(PoseFrame pose)
    {
        SampleFrame = Time.frameCount;
        Left = pose.GetRotation(H.LeftHand);
        Right = pose.GetRotation(H.RightHand);
        Finger = pose.GetRotation(H.LeftMiddleProximal);
        var elbow = pose.GetRotation(H.LeftLowerArm);
        var rightElbow = pose.GetRotation(H.RightLowerArm);
        WristTurn = ElbowTurn = RightWristTurn = RightElbowTurn = 0;
        BaseHead = Angles(pose.WorldRotation(H.Head) * headRest);
        BaseChest = Angles(pose.WorldRotation(H.Chest) * chestRest);
        if (accepted != Time.frameCount || motion.ActivePoseSourceId != PoseSourceId.Locomotion ||
            motion.HasPhysicalControl || motion.MaintainsPosture) return;
        var r = Response;
        if (r.Weight < .001f && r.TorsoWeight < .001f && r.Load < .001f && Mathf.Abs(r.Wrist)<.001f) return;
        float side = Mathf.Clamp(r.Torso.x / 29f,-1,1);
        float yaw = Mathf.Clamp(r.Torso.x * .61f - BaseChest.x * r.TorsoWeight,-26,26);
        float lean = 13f * r.Load + r.Torso.y * .26f;
        float roll = 15.5f * side * r.Load;
        bool listening = viewer == Time.frameCount;
        if (listening)
        {
            // Let the current stance determine the side and size of the lean.
            // A waiting turn holds attention. Completion releases it causally.
            float turn = Mathf.Clamp(Mathf.DeltaAngle(BaseHead.x,r.Aim.x)/13f,-1,1);
            lean = 12f * r.TorsoWeight;
            roll = -11f * turn * r.TorsoWeight;
        }
        Rotate(pose,H.Spine,yaw*.53f,lean*.53f,roll*.56f);
        Rotate(pose,H.Chest,yaw*.47f,lean*.47f,roll*.44f);
        // Account for the *current* chest and any incoming head turn. The eyes
        // close the loop on the final submitted head, not the commanded yaw.
        var before = Angles(pose.WorldRotation(H.Head) * headRest);
        Vector2 aim = r.Head + BaseHead*(1-r.Weight);
        if (listening) aim.y -= 7f * r.Weight;
        float dy = Mathf.Clamp(Mathf.DeltaAngle(before.x,aim.x),-40,40);
        float dp = Mathf.Clamp(Mathf.DeltaAngle(before.y,aim.y),-28,28);
        Rotate(pose,H.Neck,dy*.38f,dp*.38f,-roll*.16f);
        Rotate(pose,H.Head,dy*.62f,dp*.62f,-roll*.32f);
        if (listening) return;
        Arm(pose,true,r);
        Arm(pose,false,r);
        var wrist = pose.GetRotation(H.LeftHand);
        WristTurn = Quaternion.Angle(Left,wrist);
        ElbowTurn = Quaternion.Angle(elbow,pose.GetRotation(H.LeftLowerArm));
        RightWristTurn = Quaternion.Angle(Right,pose.GetRotation(H.RightHand));
        RightElbowTurn = Quaternion.Angle(rightElbow,pose.GetRotation(H.RightLowerArm));
        Left = wrist;
        Right = pose.GetRotation(H.RightHand);
    }

    static void GuideSegment(PoseFrame pose,H from,H to,Vector3 direction,float weight)
    {
        Vector3 ray = (Vector3)pose.WorldMatrix(to).GetColumn(3) - (Vector3)pose.WorldMatrix(from).GetColumn(3);
        if (weight <= 0 || ray.sqrMagnitude < 1e-8f) return;
        var rotation = pose.WorldRotation(from);
        var delta = Quaternion.Slerp(Quaternion.identity,Quaternion.FromToRotation(ray,direction),weight);
        pose.SetRotation(from,pose.GetRotation(from)*Quaternion.Inverse(rotation)*delta*rotation);
    }

    static void Arm(PoseFrame pose,bool left,PeripheralResponse r)
    {
        var shoulder = left ? H.LeftShoulder : H.RightShoulder;
        var arm = left ? H.LeftUpperArm : H.RightUpperArm;
        var elbow = left ? H.LeftLowerArm : H.RightLowerArm;
        var hand = left ? H.LeftHand : H.RightHand;
        float sign = left ? 1 : -1;
        float bend = Mathf.Max(0,r.Elbow*sign);
        float trail = Mathf.Max(0,r.Wrist*sign);
        float balance = Mathf.Max(0,-r.Elbow*sign);
        var support = left ? pose.LeftHandSupport : pose.RightHandSupport;
        if (support.Weight > 0) return;
        Rotate(pose,shoulder,0,0,sign*(8*bend-2*balance));
        // The near hand draws in as she peers. Leave the other arm loose
        // rather than moving both sleeves rigidly with the ribcage.
        float up = Mathf.Clamp(-r.Torso.y/20f,-1,1);
        GuideSegment(pose,arm,elbow,new Vector3(.53f*sign,-.82f,-.38f),bend);
        GuideSegment(pose,elbow,hand,new Vector3(.25f*sign,.49f+.27f*up,-.76f),bend);
        GuideSegment(pose,arm,elbow,new Vector3(.36f*sign,-1f,-.04f),balance*.75f);
        GuideSegment(pose,elbow,hand,new Vector3(-.14f*sign,-.98f,-.22f),balance*.68f);
        Vector3 axis = (Vector3)pose.WorldMatrix(hand).GetColumn(3) - (Vector3)pose.WorldMatrix(elbow).GetColumn(3);
        pose.AddWorldRotation(hand,axis.normalized,-sign*27*trail);
        pose.AddWorldRotation(hand,Vector3.forward,sign*12*trail);
    }
}
#endif
