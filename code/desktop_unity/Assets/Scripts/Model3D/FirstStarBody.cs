#if UNITY_EDITOR || FX_DAILY
using System;
using System.Globalization;
using System.IO;
using System.Text;
using FuXuanPet.Core.M4;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

// A synthetic kinematic instrument, never a planner. Only reachable in a private review
// Player. Convert FK on the actual rig to M17's packet convention, including calibration.
// No skeleton writes, motion assets, screen sampling, worker, or packet file loader.
internal sealed class FirstStarBody : IDisposable, IPoseLayer
{
    const int Width = 174, Count = 451;
    static readonly H[] Slots = {
        H.Hips, H.LeftUpperLeg, H.LeftLowerLeg, H.LeftFoot, H.LeftToes,
        H.RightUpperLeg, H.RightLowerLeg, H.RightFoot, H.RightToes,
        H.Spine, H.Spine, H.Chest, H.Neck, H.Head,
        H.LeftShoulder, H.LeftUpperArm, H.LeftLowerArm, H.LeftHand, H.LeftHand,
        H.RightShoulder, H.RightUpperArm, H.RightLowerArm, H.RightHand, H.RightHand
    };
    static readonly H[] Measure = {H.Head,H.Chest,H.LeftShoulder,H.LeftUpperArm,H.LeftLowerArm,H.LeftHand};
    static readonly H[] Points = { H.Hips,H.Chest,H.Neck,H.Head,H.LeftUpperArm,H.LeftLowerArm,H.LeftHand,
        H.LeftMiddleProximal,H.RightUpperArm,H.RightLowerArm,H.RightHand,H.LeftLowerLeg,H.LeftFoot,
        H.RightLowerLeg,H.RightFoot };
    readonly BodyPoseCommit body;
    readonly PoseFrame original = new PoseFrame(), middle = new PoseFrame(), visible = new PoseFrame();
    readonly float[] packet = new float[Count * Width];
    readonly Quaternion facing, headBind;
    readonly string variant;
    readonly StreamWriter trace;
    readonly StringBuilder line = new StringBuilder(2048);
    readonly Quaternion[][] rotations = new Quaternion[Count][];
    M13Link.Reply reply;
    double resume = -1;
    int layerFrame = -1;
    int gazeUpdates;
    public int Order => 0;
    public void ApplyPose(PoseFrame frame) { middle.CopyFrom(frame); layerFrame = Time.frameCount; }

    internal bool PreserveWrist => variant == "tracked" || variant == "tracked-cut";

    internal static FirstStarBody Open(BodyPoseCommit body, float front, H[] bones)
    {
        if (!LifeReview.Empty || Application.isEditor ||
            Environment.GetEnvironmentVariable("FU_XUAN_NO_CLOUD") != "1") return null;
        string file = Path.Combine(DataPathConfig.DataRoot, "body-review.txt");
        if (!File.Exists(file) || !File.Exists(Path.Combine(DataPathConfig.DataRoot,"MANIFEST.json"))) return null;
        string mode = File.ReadAllText(file).Trim();
        if (mode != "base" && mode != "residual" && mode != "interrupt" && mode != "tracked" && mode != "tracked-cut")
            throw new InvalidDataException("Unknown body review");
        return new FirstStarBody(body, front, bones, mode);
    }

    FirstStarBody(BodyPoseCommit commit, float front, H[] channels, string mode)
    {
        body = commit;
        variant = mode;
        facing = Quaternion.Euler(0, front, 0);
        foreach (var f in new[] { original, middle, visible }) f.Bind(body.transform,body.Rig);
        original.SetRootPose(Vector3.zero,facing);
        headBind = original.WorldRotation(H.Head);
        var bind = new float[Width];
        Pack(bind,0);
        for (int i=0; i<Count; i++)
        {
            Perform(i/30f);
            Pack(packet,i*Width);
            rotations[i] = Array.ConvertAll(Slots, original.GetRotation);
        }
        reply = new M13Link.Reply { ready=true, count=1, scale=1, poses=bind };
        string path = DataPathConfig.DataRoot;
        using (var w = new BinaryWriter(File.Open(Path.Combine(path,"input.bin"),FileMode.CreateNew)))
        {
            foreach (float v in bind) w.Write(v);
            foreach (float v in packet) w.Write(v);
        }
        File.WriteAllText(Path.Combine(path,"channels.txt"),string.Join(",",channels));
        trace = new StreamWriter(File.Open(Path.Combine(path,"body.csv"),FileMode.CreateNew,FileAccess.Write,FileShare.Read));
        trace.WriteLine("time,frame,t,m17,owner,solves,aims,eye,addHead,addChest,sleeve,refYaw,midYaw,endYaw," +
            "midHead,midChest,midShoulder,midArm,midElbow,midWrist,endHead,endChest,endShoulder,endArm,endElbow,endWrist," +
            "midHandMm,endHandMm,footX,footZ," + string.Join(",",Array.ConvertAll(Points,h=>"r"+h+"X,r"+h+"Y")) + "," +
            string.Join(",",Array.ConvertAll(Points,h=>"m"+h+"X,m"+h+"Y")) + "," +
            string.Join(",",Array.ConvertAll(Points,h=>"e"+h+"X,e"+h+"Y")));
        body.RegisterLayer(this, FxPose.Role.FirstStar);
        Debug.Log("[BodyReview] " + variant + " channels=" + channels.Length);
    }

    static Vector3 P(PoseFrame f,H h) => f.WorldMatrix(h).GetColumn(3);
    void Pack(float[] dst, int k)
    {
        var inv = Quaternion.Inverse(facing);
        for (int j=0; j<Slots.Length; j++)
        {
            H bone = Slots[j];
            if (!original.HasBone(bone)) throw new InvalidDataException("Missing " + bone);
            Vector3 p = inv * P(original,bone);
            Quaternion q = inv * original.WorldRotation(bone);
            int a = k+6+3*j, b = k+78+4*j;
            dst[a] = p.z; dst[a+1] = -p.x; dst[a+2] = p.y;
            dst[b] = q.w; dst[b+1] = -q.z; dst[b+2] = q.x; dst[b+3] = -q.y;
        }
    }

    // A short glance, a delayed reach, a wrist accent, a second look and release.
    // The direction of each arm segment is specified in the frontal camera basis.
    static float S(float t,float a,float b) => Mathf.SmoothStep(0,1,(t-a)/(b-a));
    static float Cue(float t) => -28*(S(t,.92f,1.02f)-S(t,4.17f,4.28f))
        + 20*(S(t,4.17f,4.28f)-S(t,5.05f,5.16f)) - 21*(S(t,5.05f,5.16f)-S(t,7.12f,7.35f));

    void AimSegment(H from, H to, Vector3 direction)
    {
        var delta = Quaternion.FromToRotation(P(original,to)-P(original,from),direction);
        var q = original.WorldRotation(from);
        original.SetRotation(from,original.GetRotation(from)*Quaternion.Inverse(q)*delta*q);
    }

    void Perform(float t)
    {
        original.CaptureRestPose();
        original.SetRootPose(Vector3.zero,facing);
        float gaze = -23*(S(t,1.07f,1.53f)-S(t,4.29f,4.82f)) + 16*(S(t,4.29f,4.82f)-S(t,5.20f,5.77f))
            - 17*(S(t,5.20f,5.77f)-S(t,7.32f,8.24f));
        float lean = S(t,1.32f,2.01f)-S(t,7.52f,8.64f);
        float chest = -9*lean + 13*(S(t,4.56f,5.05f)-S(t,5.48f,6.01f));
        float reach = S(t,1.61f,2.64f)-S(t,6.81f,8.16f);
        float bend = S(t,1.94f,2.95f)-S(t,6.43f,7.91f);
        float flick = S(t,2.55f,3.14f)-S(t,6.11f,6.85f);
        float settle = S(t,3.14f,3.48f)-S(t,5.92f,6.23f);
        float glance = S(t,4.26f,4.84f)-S(t,5.25f,5.83f);
        original.AddWorldRotation(H.Spine,Vector3.up,chest*.38f);
        original.AddWorldRotation(H.Chest,Vector3.up,chest*.62f);
        original.AddWorldRotation(H.Chest,Vector3.forward,-3*lean);
        original.AddWorldRotation(H.Neck,Vector3.up,(gaze-chest)*.35f);
        original.AddWorldRotation(H.Head,Vector3.up,(gaze-chest)*.65f);
        original.AddWorldRotation(H.Head,Vector3.forward,6*reach-10*glance);
        original.AddWorldRotation(H.Head,Vector3.right,4*reach-8*glance);
        original.AddWorldRotation(H.LeftShoulder,Vector3.forward,7*reach-2*settle);
        original.AddWorldRotation(H.RightShoulder,Vector3.forward,2*reach);
        AimSegment(H.RightUpperArm,H.RightLowerArm,new Vector3(-.24f,-1,-.12f-.12f*lean));
        AimSegment(H.RightLowerArm,H.RightHand,new Vector3(.09f,-1,-.34f-.18f*lean));
        AimSegment(H.LeftUpperArm,H.LeftLowerArm,new Vector3(.24f+.45f*reach,-1+.41f*reach,-.14f-.33f*reach));
        var forearm = new Vector3(.07f+.09f*bend-.18f*settle,-1+1.84f*bend-.10f*settle,-.34f-.36f*bend);
        AimSegment(H.LeftLowerArm,H.LeftHand,forearm);
        original.AddWorldRotation(H.LeftHand,forearm.normalized,-31*flick+13*settle);
        original.AddWorldRotation(H.LeftHand,Vector3.forward,17*flick-10*settle);
    }

    internal bool Pending => reply != null;
    internal M13Link.Reply Receive() { var result = reply; reply = null; return result; }
    internal void Submit(M13Link.Request request)
    {
        if (Pending || request.at < 0 || request.at >= Count-1) throw new InvalidDataException("Review cursor");
        var data = new float[(Count-request.at)*Width];
        Array.Copy(packet,request.at*Width,data,0,data.Length);
        reply = new M13Link.Reply { at=request.at, seq=request.seq, parent=request.parent,
            epoch=request.epoch, count=data.Length/Width, poses=data };
    }

    internal bool Interrupt(double t)
    {
        if ((variant != "interrupt" && variant != "tracked-cut") || t < 3.62) return false;
        if (resume < 0) resume = Time.fixedTimeAsDouble + .86;
        return Time.fixedTimeAsDouble < resume;
    }

    float Yaw(PoseFrame pose)
    {
        Vector3 dir = pose.WorldRotation(H.Head)*Quaternion.Inverse(headBind)*Vector3.back;
        return Mathf.Atan2(-dir.x,-dir.z)*Mathf.Rad2Deg;
    }

    // A complete head track owns the torso and head. Use the remaining angle for the eyes.
    // Partial/unknown sources and direct attention never opt in.
    internal void Aim(MotionCerebellum motion, IResidentMotorState source)
    {
        float bearing = Cue((float)source.SourceSeconds);
        bool ownsHead = variant != "base" && layerFrame >= 0 && !source.Suspended;
        float drive = ownsHead ? Mathf.DeltaAngle(Yaw(middle),bearing)/11f : bearing/25f;
        motion.SetGaze(new Vector2(Mathf.Clamp(drive,-1,1),0),!ownsHead);
        gazeUpdates++;
    }

    void Value(double value) => line.Append(',').Append(value.ToString("0.#####",CultureInfo.InvariantCulture));

    internal void Record(IResidentMotorState source, bool active, PoseSourceId owner, Camera camera,
        FuXuanLookAtController look, float sleeve)
    {
        if (layerFrame != Time.frameCount) return;
        double t = source.SourceSeconds;
        int i = Mathf.Clamp((int)(t*30),0,Count-2);
        original.CaptureRestPose();
        original.SetRootPose(body.transform.position,facing);
        for (int j=0;j<Slots.Length;j++)
            original.SetRotation(Slots[j],Quaternion.Slerp(rotations[i][j],rotations[i+1][j],(float)(t*30-i)));
        visible.CaptureVisiblePose();
        line.Clear();
        line.Append(Time.realtimeSinceStartupAsDouble.ToString("F6",CultureInfo.InvariantCulture));
        Value(Time.frameCount); Value(t); Value(active ? 1 : 0); line.Append(',').Append(owner);
        Value(source.Balance.LegSolves); Value(gazeUpdates); Value(look.CurrentEyeAnglesDeg.x);
        Value(look.CurrentHeadAnglesDeg.x); Value(look.CurrentChestAnglesDeg.x); Value(sleeve);
        Value(Yaw(original)); Value(Yaw(middle)); Value(Yaw(visible));
        foreach (H h in Measure) Value(Quaternion.Angle(original.GetRotation(h),middle.GetRotation(h)));
        foreach (H h in Measure) Value(Quaternion.Angle(original.GetRotation(h),visible.GetRotation(h)));
        Value(1000*Vector3.Distance(P(original,H.LeftHand),P(middle,H.LeftHand)));
        Value(1000*Vector3.Distance(P(original,H.LeftHand),P(visible,H.LeftHand)));
        var foot = P(visible,H.LeftFoot);
        Value(foot.x); Value(foot.z);
        Project(original,camera); Project(middle,camera); Project(visible,camera);
        trace.WriteLine(line.ToString());
        if (Time.frameCount%30 == 0) trace.Flush();
    }

    void Project(PoseFrame f,Camera camera)
    {
        foreach (var h in Points)
        {
            var v = camera.WorldToViewportPoint(P(f,h));
            Value(v.x); Value(1-v.y);
        }
    }

    public void Dispose() { body.UnregisterLayer(this); trace.Dispose(); }
}
#endif
