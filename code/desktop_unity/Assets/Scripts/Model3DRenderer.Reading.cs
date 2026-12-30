#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using UnityEngine;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M4;
using FuXuanPet.Reading.Acting;
using FuXuanPet.Reading.Target;
using H = UnityEngine.HumanBodyBones;

// A document stage for a local, disposable reading session. Only the first
// visible line rectangle and window metrics cross the process boundary.
public partial class Model3DRenderer
{
    ReadingGuide _reader;

    void AttachReadingStage()
    {
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
        string dir = Environment.GetEnvironmentVariable("FX_READING_STAGE_DIR");
        if (!string.IsNullOrEmpty(dir) && DataPathConfig.IsTestMode &&
            string.Equals(dir, DailyMotion.Profile, StringComparison.OrdinalIgnoreCase) &&
            dir.StartsWith(@"E:\FuXuanLab\scratch\", StringComparison.OrdinalIgnoreCase))
        {
            _reader = new ReadingGuide(this, dir);
            _bodyPoseCommit.RegisterLayer(_reader, FxPose.Role.Reading);
        }
#endif
    }

    sealed class ReadingGuide : IPoseLayer
    {
        [Serializable] sealed class Packet
        {
#pragma warning disable 0649
            public string requestId, docId, revision;
            public int page;
            public long frame, stamp;
            public float x, y, w, h, originX, originY, clientW, clientH;
            public bool active;
#pragma warning restore 0649
        }
        readonly Model3DRenderer r;
        readonly string path;
        readonly ReadingTargetAdapter targets;
        readonly ReadingIntentController controller;
        readonly StarView stars;
        public bool Projects => stars != null;
        public void DisposeProjection() => stars?.Dispose();
        readonly bool gazeOnly = Environment.GetEnvironmentVariable("FX_READING_GAZE_ONLY") == "1";
        readonly bool mirror = Environment.GetEnvironmentVariable("FX_READING_RIGHT") == "1";
        readonly int ownerPid;
        double nextOwnerCheck;
        Packet packet;
        Rect client;
        int space = 1;
        long frame, epoch;
        string revoked;
        double next, now, expires;
        bool allowed, live;
        ReadingIntent intent;
        float reach, reachSpeed, face, turn, turnSpeed;
        double heldUntil;
        bool left;
        Vector3 aim;
        public int Order => 13;
        public bool Engaged => live;
        public float Facing => face;
        public ReadingGuide(Model3DRenderer owner, string dir)
        {
            r = owner;
            int.TryParse(Environment.GetEnvironmentVariable("FX_READING_OWNER_PID"), out ownerPid);
            path = Path.Combine(dir, "reading.json");
            targets = new ReadingTargetAdapter(Map, Snapshot);
            controller = new ReadingIntentController(targets);
            if (LifeReview.Enabled && Environment.GetEnvironmentVariable("FX_STARMAKING") == "1")
                stars = new StarView(owner, dir);
        }

        bool Snapshot(out ReadingHostSnapshot host)
        {
            host = new ReadingHostSnapshot {
                IsAuthorized = allowed, IsWindowFocused = allowed,
                ActiveDocId = packet?.docId, ActiveRevision = packet?.revision,
                CurrentControlEpoch = r._screenAttention.CurrentControl.Epoch,
                SpaceVersion = space, NowSeconds = now };
            return true;
        }

        Vector3 World(float x, float y, float z)
        {
            Rect rect = r._overlayDrawRect;
            float depth = r._overlayCamera.WorldToViewportPoint(r.isolatedWorldOrigin).z;
            return r._overlayCamera.ViewportToWorldPoint(new Vector3(
                (x-rect.x)/rect.width, 1f-(y-rect.y)/rect.height, depth+z));
        }

        bool Map(ReadingTargetInput input, long version, out ReadingSpatialProjection p)
        {
            if (Projects)
            {
                var center = stars.Focus;
                p = new ReadingSpatialProjection { GazePoint = center,
                    BoundsMin = center - Vector3.one * .03f, BoundsMax = center + Vector3.one * .03f,
                    SpaceVersion = version };
                return true;
            }
            var b = input.Box;
            p = new ReadingSpatialProjection {
                GazePoint = World(input.Point.X,input.Point.Y,-.28f),
                BoundsMin = World(b.X,b.Y+b.Height,-.29f),
                BoundsMax = World(b.X+b.Width,b.Y,-.27f), SpaceVersion=version };
            return true;
        }

        // The standing place belongs to the window, never the selected sentence.
        public void Place(ref float x, ref float y, float height)
        {
            if (Projects)
            {
                x = Screen.width * .5f - height * .56f;
                y = Mathf.Min(Screen.height - height * .15f, Screen.height * .5f + height * .6f);
                return;
            }
            if (client.width < 1 || client.height < 1) return;
            x = client.x + client.width * (mirror ? .69f : .31f);
            y = client.center.y + height * .60f;
        }

        static long Millis => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        void Poll()
        {
            if (now < next) return;
            next = now + .032;
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (stream.Length > 4096) { packet = null; return; }
                using var reader = new StreamReader(stream);
                var v = JsonUtility.FromJson<Packet>(reader.ReadToEnd());
                if (v == null || v.frame <= frame) return;
                frame = v.frame;
                packet = v;
                long ms = Millis;
                if (v.stamp < ms-800 || v.stamp > ms+100) { packet = null; return; }
                expires = now + .8 - Math.Max(0,ms-v.stamp)*.001;
                var rect = new Rect(v.originX,v.originY,v.clientW,v.clientH);
                if (!(rect.x >= 0 && rect.y >= 0 && rect.width >= 200 && rect.height >= 200 &&
                    rect.xMax <= Screen.width+4 && rect.yMax <= Screen.height+4))
                { packet=null; return; }
                if (rect != client) { client = rect; space++; }
                if (v.active && !(v.w > 0 && v.h > 0 && rect.Contains(new Vector2(v.x,v.y)) &&
                    v.x+v.w <= rect.xMax+2 && v.y+v.h <= rect.yMax+2)) packet = null;
            }
            catch (IOException) { packet = null; }
            catch (UnauthorizedAccessException) { packet = null; }
            catch (ArgumentException) { packet = null; }
        }

        long applied;
        public void Tick(float dt)
        {
            now = Time.realtimeSinceStartupAsDouble;
            // QuietStart may detach before the game exits. Only the explicitly
            // paired, disposable Player follows its WebView host's lifetime.
            if (ownerPid > 0 && now >= nextOwnerCheck)
            {
                nextOwnerCheck = now + .5;
                bool running = false;
                try
                {
                    using var host = System.Diagnostics.Process.GetProcessById(ownerPid);
                    running = !host.HasExited;
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
                if (!running)
                {
                    nextOwnerCheck = double.PositiveInfinity;
                    r._pet.QuitFromTestCommand();
                    return;
                }
            }
            if (!Projects) Poll();
            if (!r.M17Active) { live=false; return; }
            var token = r._screenAttention.CurrentControl;
            bool busy = token.Authority != ControlAuthority.Autonomous || r.DailyUserActive ||
                r._pet.isDragging || r._motion.HasPhysicalControl;
            if (busy || epoch!=token.Epoch)
                revoked = packet?.requestId;
            if (Projects)
            {
                bool visible = stars.Step(now, token.Epoch, !busy);
                if (!visible) packet = null;
                else if (packet == null || now >= next)
                {
                    next = now + .08;
                    var screen = r._overlayCamera.WorldToViewportPoint(stars.Focus);
                    var rect = r._overlayDrawRect;
                    if (screen.z <= 0 || screen.x < 0 || screen.x > 1 || screen.y < 0 || screen.y > 1)
                        packet = null;
                    else
                    {
                        packet = new Packet { requestId=stars.Request, docId="projection", revision=stars.Request,
                            frame=++frame, active=true, page=1, w=6,h=6,
                            x=rect.x + screen.x * rect.width, y=rect.y + (1-screen.y)*rect.height - 3 };
                        expires = now + .4;
                    }
                }
            }
            epoch = token.Epoch;
            allowed = packet != null && packet.active && now < expires &&
                packet.requestId != revoked && r._overlayDrawRect.width > 0;
            if (allowed && applied != packet.frame)
            {
                var v = packet;
                applied = v.frame;
                float edge = mirror ? v.x+v.w : v.x;
                var input = new ReadingTargetInput {
                    RequestId=v.requestId, DocId=v.docId, Revision=v.revision, Page=v.page,
                    HasPoint=true, HasBox=true, Box=new ReadingPhysicalRect(v.x,v.y,v.w,v.h),
                    Point=new ReadingPhysicalPoint(edge,v.y+v.h*.5f), Visible=true,
                    Frame=v.frame, ControlEpoch=epoch, TimestampSeconds=now, MaxAgeSeconds=expires-now };
                if (!targets.TryResolve(input,out _)) targets.Clear();
            }
            Vector3 head = r._animator.GetBoneTransform(H.Head).position;
            var context = ReadingBodyContext.CreateDefault(r.isolatedWorldOrigin,head,Vector3.back,now,space);
            context.LeftHandBusy = context.RightHandBusy = r._motion.HasPhysicalControl || r._desktopGrab;
            context.LowerBodyOccupied = true;
            intent = controller.EvaluateFrame(dt,context,token,!allowed);
            bool before=live;
            live = intent.HasTarget && controller.TryBuildObservationProposal(space,out var proposal) &&
                r._screenAttention.AcceptReading(proposal,now,space);
            if (before!=live)
                Debug.Log($"[Reading] active={live} clock={Millis} t={now:F4} hand={intent.PreferredHand}");
            if (live)
            {
                float yaw = Mathf.DeltaAngle(r._frontFacingYaw,r._smoothYaw);
                var gaze = new Vector2(Mathf.Clamp(Mathf.DeltaAngle(yaw,intent.YawDegrees)/25f,-1,1),
                    Mathf.Clamp(-intent.PitchDegrees/29f,-1,1));
                r._motion.SetGaze(gaze,true);
                r._lookAtController?.SetNearElevation(-intent.PitchDegrees);
            }
            else if (before) r._motion.SetGaze(null,true);
            // A heading is a destination, not a stream of pose samples. A new
            // heading for every frame cancels the in-flight neural continuation.
            if (live)
            {
                float desired = stars?.InHand==true ? -22f : Mathf.Clamp(intent.YawDegrees * .64f, -36f, 36f);
                if (Mathf.Abs(face - desired) > 18f) face = desired;
                heldUntil = now + 1.1;
            }
            else if (now > heldUntil) face = 0;
            float residual = live ? Mathf.DeltaAngle(Mathf.DeltaAngle(r._frontFacingYaw,r._smoothYaw),intent.YawDegrees) : 0;
            turn = Mathf.SmoothDamp(turn,Mathf.Clamp(residual*.56f,-24f,24f),ref turnSpeed,.16f,190f,dt);
            // The page-specific arm constraint must never point at a projection.
            // Only the continuous motion controller shapes the hands here.
            bool use = !Projects && live && intent.AllowHandGesture && !gazeOnly;
            bool side = intent.PreferredHand == ReadingHandPreference.Left;
            if (use && (side==left || reach < .025f))
            {
                left=side;
                aim = reach < .025f ? intent.GazePoint : Vector3.Lerp(aim,intent.GazePoint,1-Mathf.Exp(-dt*17));
            }
            else use=false;
            reach = Mathf.SmoothDamp(reach,use?1:0,ref reachSpeed,use ? .14f : .17f,5,dt);
        }

        public M18Goal Goal()
        {
            if (!live || gazeOnly || (!intent.AllowHandGesture && stars?.InHand!=true)) return default;
            if (Projects) return stars.AttentionGoal(intent);
            var offset = intent.HandGuidePoint - r._animator.GetBoneTransform(H.Chest).position;
            return new M18Goal(new M18Plan { Focus=M18Focus.Cue, Look=M18Focus.Cue,
                Side=left?1:-1, Reach=.95f, Lift=Mathf.Clamp(offset.y*3.5f,-1,1),
                Spread=Mathf.Clamp(Mathf.Abs(offset.x),.22f,.85f), Depth=.32f,
                Incline=Mathf.Clamp01(intent.DistanceMeters*.11f) });
        }

        public void ApplyPose(PoseFrame f)
        {
            if (!r.M17Active || r._motion.HasPhysicalControl || r._pet.isDragging ||
                r._screenAttention.CurrentControl.Authority != ControlAuthority.Autonomous) return;
            // Distribute the remaining bearing after locomotion and eye tracking.
            if (Projects)
            {
                stars.Orient(f,live);
                return;
            }
            f.AddWorldRotation(H.Chest,Vector3.up,turn*.36f);
            f.AddWorldRotation(H.Neck,Vector3.up,turn*.24f);
            f.AddWorldRotation(H.Head,Vector3.up,turn*.40f);
            if (reach < .005f) return;
            H upper=left?H.LeftUpperArm:H.RightUpperArm, elbow=left?H.LeftLowerArm:H.RightLowerArm;
            H wrist=left?H.LeftHand:H.RightHand, finger=left?H.LeftIndexDistal:H.RightIndexDistal;
            if (!f.HasBone(finger) || !f.HasBone(wrist)) return;
            Vector3 P(H b) => f.WorldMatrix(b).GetColumn(3);
            Vector3 arm=P(upper), joint=P(elbow), hand=P(wrist), tip=P(finger);
            float span=Vector3.Distance(arm,joint)+Vector3.Distance(joint,hand);
            Vector3 delta=aim-arm;
            float side=left?1:-1;
            Vector3 ray=new Vector3(delta.x,delta.y,0).normalized;
            if (span<.02f || side*ray.x<.18f) return;
            // Solve an image-plane pointing constraint against the live arm span.
            // Keep the index clear of the letters and let the elbow bend toward the floor.
            float handLength=Vector3.Distance(hand,tip);
            float dist=Mathf.Clamp(Vector3.Dot(delta,ray)-handLength-.062f,span*.35f,span*.95f);
            Vector3 dest=arm + ray*dist + Vector3.back*span*.30f;
            Vector3 line=Vector3.ProjectOnPlane(aim-dest, Vector3.forward).normalized;
            var rotation=Quaternion.FromToRotation(tip-hand,line);
            H index=left?H.LeftIndexProximal:H.RightIndexProximal;
            H little=left?H.LeftLittleProximal:H.RightLittleProximal;
            if (f.HasBone(index) && f.HasBone(little))
            {
                var fan = Vector3.ProjectOnPlane(rotation*(P(index)-P(little)),line);
                var lift = Vector3.ProjectOnPlane(Vector3.up + Vector3.back*.35f,line);
                float twist = Mathf.Clamp(Vector3.SignedAngle(fan,lift,line),-72f,72f);
                rotation=Quaternion.AngleAxis(twist,line)*rotation;
            }
            rotation*=f.WorldRotation(wrist);
            float w=reach*reach*(3-2*reach);
            f.SolveTwoBone(upper,elbow,wrist,dest,Vector3.down + Vector3.forward*.12f,w,
                Quaternion.Slerp(f.WorldRotation(wrist),rotation,w));
        }
    }
}
#endif
