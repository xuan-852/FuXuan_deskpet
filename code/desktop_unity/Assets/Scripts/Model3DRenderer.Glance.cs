#if UNITY_EDITOR || FX_DAILY
using System;
using System.Globalization;
using System.IO;
using System.Text;
using FuXuanPet.Core.M0;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    private GlanceReview _glance;
    private bool EnhancedReview => _bodyReview?.PreserveWrist == true || _glance?.Enhanced == true;
    private Vector2 ReviewWrist => _bodyReview?.PreserveWrist == true ? Vector2.right :
        _glance?.Enhanced == true ? _glance.Look.Wrists : Vector2.zero;

    // Called only for a review with an independent local marker. No producer
    // can usurp a direct call, held pose, hand task or authority handoff.
    private bool ReviewGaze(bool available)
    {
        if (_glance == null || !_glance.HasMarker) return false;
        var control = _screenAttention.CurrentControl;
        if (!available || ScreenOwnsPose || DailyUserActive || _m17Call || _m18Cancel ||
            _motion.HasPhysicalControl || _motion.MaintainsPosture || _bodyPoseCommit.PresentingSeed ||
            _m18Plan.Reach > .001f || _m18Plan.Pair > .001f || _m18Visible ||
            control.Authority != ControlAuthority.Autonomous)
        {
            _glance.Look.Release();
            return false;
        }
        _glance.Look.Track(_glance.Target,_glance.Eyes(),_lookAtController.CurrentEyeAnglesDeg,
            Time.realtimeSinceStartupAsDouble,control.Epoch,Time.deltaTime,_glance.Enhanced);
        return true;
    }

    // Private, opt-in, headless input and measurements. File contains only
    // points and visibility times in the isolated stage, never joint motion.
    private sealed class GlanceReview : IDisposable
    {
        [Serializable] sealed class Cue
        {
            public float at = 0;
            public Vector3 offset = default;
            public bool show = false;
        }
        [Serializable] sealed class Trial
        {
            public bool enhanced = false;
            public Cue[] cues = null;
            public float interrupt = -1, duration = 0;
        }

        public bool HasMarker => star != null;
        public bool Enhanced => trial?.enhanced == true;
        public PeripheralPoint? Target { get; private set; }
        public readonly PeripheralLook Look;
        public bool Interrupted => trial != null && start >= 0 && trial.interrupt >= 0 &&
            Time.realtimeSinceStartupAsDouble - start >= trial.interrupt &&
            Time.realtimeSinceStartupAsDouble - start < trial.interrupt + trial.duration;
        readonly Model3DRenderer r;
        readonly Animator rig;
        readonly Transform head, eyeL, eyeR;
        readonly Quaternion eyeRestL, eyeRestR;
        readonly M18StarView star;
        readonly Trial trial;
        readonly StreamWriter trace;
        readonly StringBuilder line = new StringBuilder(560);
        int index = -1, probe = -1;
        double start = -1;
        Vector3 anchor, point, velocity, handLeft, handRight;
        Quaternion lastLeft, lastRight;
        bool prior;
        Vector3 leftProbe, rightProbe;

        public static GlanceReview Open(Model3DRenderer r)
        {
            if (!LifeReview.Empty || Application.isEditor ||
                Environment.GetEnvironmentVariable("FU_XUAN_NO_CLOUD") != "1" ||
                !File.Exists(Path.Combine(DataPathConfig.DataRoot,"MANIFEST.json"))) return null;
            string file = Path.Combine(DataPathConfig.DataRoot,"glance.json");
            if (r._bodyReview != null) return new GlanceReview(r,null);
            if (!File.Exists(file)) return null;
            var t = JsonUtility.FromJson<Trial>(File.ReadAllText(file));
            if (t?.cues == null || t.cues.Length > 32) throw new InvalidDataException("Invalid cue list");
            float last = -1;
            foreach (var q in t.cues)
            {
                if (q == null || !(q.at > last && q.at >= 0 && q.at <= 60 && q.offset.sqrMagnitude <= 4))
                    throw new InvalidDataException("Invalid cue");
                last = q.at;
            }
            return new GlanceReview(r,t);
        }

        GlanceReview(Model3DRenderer renderer, Trial input)
        {
            r = renderer;
            rig = r._animator;
            head = rig.GetBoneTransform(H.Head);
            eyeL = rig.GetBoneTransform(H.LeftEye);
            eyeR = rig.GetBoneTransform(H.RightEye);
            if (eyeL != null) eyeRestL = Quaternion.Inverse(head.rotation) * eyeL.rotation;
            if (eyeR != null) eyeRestR = Quaternion.Inverse(head.rotation) * eyeR.rotation;
            trial = input;
            Look = new PeripheralLook(r._bodyPoseCommit,r._motion,r._frontFacingYaw);
            string path = Path.Combine(DataPathConfig.DataRoot,"glance.csv");
            trace = new StreamWriter(File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            trace.WriteLine("wall,t,frame,dt,source,m17,owner,epoch,layer,plan,infer,solves,hands,probe," +
                "rollL,bendL,autoL,rollR,bendR,autoR,postL,postR,finger,mmL,mmR,stepL,stepR,sleeveL,sleeveR," +
                "cue,visible,tx,ty,tz,seeing,yaw,pitch,eyeX,eyeY,baseX,baseY,baseChestX,baseChestY,headX,headY,chestX,chestY," +
                "lean,elbow,wrist,dwell,interrupt,headDx,headDz,gen,pub,trim,hair,cloth,vTrim,vHair,vCloth,sx,sy,armX,armY,armZ,camSize," +
                "bothEyes,eyeLX,eyeLY,eyeRX,eyeRY,elbowR,wristR");
            if (trial != null)
            {
                star = new M18StarView();
                var z = Vector3.zero;
                star.Body.Step(0,1,z,z,z,z,z,z,false,false);
                if (!star.Available || !star.Body.Ready)
                {
                    star.Dispose();
                    trace.Dispose();
                    throw new InvalidOperationException("Missing marker");
                }
            }
            r._bodyPoseCommit.RegisterLayer(Look, FxPose.Role.Glance);
            r._bodyPoseCommit.PoseCommitted += Record;
            r._motionSynergy.WristProbe = Measure;
        }

        Vector3 At(H h) => rig.GetBoneTransform(h).position;
        Quaternion Local(H h) => rig.GetBoneTransform(h).localRotation;
        public Vector3 Eyes() => eyeL != null && eyeR != null
            ? (eyeL.position + eyeR.position)*.5f : head.position;

        // Eye rotation after commit, relative to the head and the bound eye.
        // These report rig angles. They do not measure the pupil in the image.
        Vector2 EyeAngles(Transform eye,Quaternion rest)
        {
            if (eye == null) return default;
            var delta = Quaternion.Inverse(head.rotation) * eye.rotation * Quaternion.Inverse(rest);
            var ray = delta * Vector3.forward;
            return new Vector2(Mathf.Atan2(ray.x,ray.z),Mathf.Atan2(-ray.y,
                new Vector2(ray.x,ray.z).magnitude)) * Mathf.Rad2Deg;
        }

        void RenderCue(double now,double t,long epoch)
        {
            if (star == null) return;
            while (index+1 < trial.cues.Length && t >= trial.cues[index+1].at) ++index;
            bool show = index >= 0 && trial.cues[index].show;
            if (show)
            {
                Vector3 goal = anchor + trial.cues[index].offset;
                point = Target.HasValue ? Vector3.SmoothDamp(point,goal,ref velocity,.21f,1.55f,Time.deltaTime) : goal;
                Target = new PeripheralPoint(point,now,now+.16,epoch);
            }
            else { Target = null; velocity = default; }
            star.Present(point - star.Body.Position,show);
        }

        void Measure(bool left, float roll, float bend, float procedural)
        {
            probe = Time.frameCount;
            var value = new Vector3(roll,bend,procedural);
            if (left) leftProbe = value;
            else rightProbe = value;
        }

        void Add(double v) => line.Append(',').Append(v.ToString("0.#####",CultureInfo.InvariantCulture));
        void Add(Vector2 v) { Add(v.x); Add(v.y); }
        void Add(Vector3 v) { Add(v.x); Add(v.y); Add(v.z); }
        void Record(IPoseSource source)
        {
            if (source != r._motion || r._m17 == null) return;
            Look.Observe(rig);
            double now = Time.realtimeSinceStartupAsDouble;
            if (start < 0 && r._m17Presented) { start = now; anchor = r._bodyPoseCommit.transform.position + Look.MarkerOrigin; }
            double t = start < 0 ? -1 : now - start;
            long epoch = r._screenAttention.CurrentControl.Epoch;
            RenderCue(now,t,epoch);
            var body = r._m17;
            var a = Look.Response;
            var root = r._bodyPoseCommit.transform.position;
            var left = At(H.LeftHand) - root;
            var right = At(H.RightHand) - root;
            var l = Local(H.LeftHand);
            var h = Local(H.RightHand);
            bool layer = Look.SampleFrame == Time.frameCount;
            line.Clear();
            line.Append(now.ToString("F6",CultureInfo.InvariantCulture));
            Add(t); Add(Time.frameCount); Add(Time.deltaTime); Add(body.SourceSeconds);
            Add(r.M17Active ? 1 : 0); line.Append(',').Append(r._motion.ActivePoseSourceId);
            Add(epoch); Add(layer ? 1 : 0); Add(body.PlanId); Add(body.InferenceMs); Add(body.Balance.LegSolves);
            Add(r._motionSynergy.GuidingHands ? 1 : 0); Add(probe == Time.frameCount ? 1 : 0);
            Add(leftProbe); Add(rightProbe);
            Add(layer ? Quaternion.Angle(l,Look.Left) : -1);
            Add(layer ? Quaternion.Angle(h,Look.Right) : -1);
            Add(layer ? Quaternion.Angle(Local(H.LeftMiddleProximal),Look.Finger) : -1);
            Add(prior ? (left-handLeft).magnitude*1000 : -1); Add(prior ? (right-handRight).magnitude*1000 : -1);
            Add(prior ? Quaternion.Angle(l,lastLeft) : -1); Add(prior ? Quaternion.Angle(h,lastRight) : -1);
            handLeft = left; handRight = right; lastLeft = l; lastRight = h; prior = true;
            Add(r._springBone?.LeftSleeveMotion ?? -1); Add(r._springBone?.RightSleeveMotion ?? -1);
            Add(index); Add(Target.HasValue ? 1 : 0); Add(point - anchor);
            Add(a.Seeing ? 1 : 0); Add(a.Aim); Add(r._lookAtController.CurrentEyeAnglesDeg);
            Add(Look.BaseHead); Add(Look.BaseChest); Add(Look.MeasuredHead); Add(Look.MeasuredChest);
            Add(a.Load); Add(Look.ElbowTurn); Add(Look.WristTurn); Add(a.Dwell); Add(Interrupted ? 1 : 0);
            var offset = Eyes()-anchor;
            Add(offset.x); Add(offset.z); Add(body.RequestedGeneration); Add(body.PublishedGeneration);
            Vector3 speed = default;
            Add(r._springBone != null ? r._springBone.GlanceSecondary(out speed) : Vector3.zero);
            Add(speed);
            Add((Vector2)r._overlayCamera.WorldToScreenPoint(point));
            Add(left);
            Add(r._overlayCamera.orthographicSize);
            Add(eyeL != null && eyeR != null ? 1 : 0);
            Add(EyeAngles(eyeL,eyeRestL)); Add(EyeAngles(eyeR,eyeRestR));
            Add(Look.RightElbowTurn); Add(Look.RightWristTurn);
            trace.WriteLine(line);
            if (Time.frameCount%8 == 0) trace.Flush();
        }

        public void Dispose()
        {
            if (r._bodyPoseCommit != null)
            {
                r._bodyPoseCommit.PoseCommitted -= Record;
                r._bodyPoseCommit.UnregisterLayer(Look);
            }
            if (r._motionSynergy != null) r._motionSynergy.WristProbe = null;
            trace.Dispose();
            star?.Dispose();
        }
    }
}
#endif
