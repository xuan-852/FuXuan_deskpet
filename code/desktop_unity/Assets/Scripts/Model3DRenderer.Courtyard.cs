#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using UnityEngine;
using FuXuanPet.Core.M4;
using FuXuanPet.Core.M3;

// One isotropic projection for the actor, the two foot contacts and incoming
// points. Source pixels are top-down Win32. Gallery coordinates are bottom-up UV.
public readonly struct CourtyardProjection
{
    public const float Body = .427f;
    public const float Centre = .524f;
    public static DesktopStageSpace Floor(int width, float height)
    {
        float span = height * 16 / (9 * Body);
        // Reserve the desk and the post stand before locomotion plans a step.
        // The walking controller already includes one arm's clearance on both sides.
        return new DesktopStageSpace(width,.5f - .365f * span / width,
            .5f + .365f * span / width,0,false);
    }
    internal readonly Vector2 Origin, Scale;
    public CourtyardProjection(Vector2 anchor, Vector2 landing, float bodyPixels, float bodyFraction)
    {
        Origin = anchor;
        float k = bodyFraction / Mathf.Max(1, bodyPixels);
        Scale = new Vector2(k * 9f / 16, -k);
        Target = landing;
    }
    internal readonly Vector2 Target;
    public Vector2 Project(Vector2 p) => Target + Vector2.Scale(p - Origin, Scale);
    public Vector2 ToDesktop(Vector2 uv) =>
        Origin + new Vector2((uv.x-Target.x)/Scale.x,(uv.y-Target.y)/Scale.y);
    public static int Width(int w, int h) =>
        32 * Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(w*.82f/32, h*.82f/18)), 1, 48);
}

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
public partial class Model3DRenderer
{
    // Never opt the ordinary installed account into the experiment.
    static bool CourtyardRequested => CourtRoom.Requested;
    CourtRoom _court;
    bool _courtFailed;

    internal void TestCourtyard(string command)
    {
        if (CourtyardRequested && DataPathConfig.IsTestMode && _court != null)
        {
            if (command.StartsWith("seat:",StringComparison.Ordinal)) { ControlRoomSeat(command); return; }
            _court.Control(command);
        }
    }
    bool PresentCourtyard(float x, float y, float height)
    {
        if (!CourtyardRequested || _courtFailed || !_nativeOverlay) return false;
        try
        {
            if (_court == null) _court = new CourtRoom();
            _court.Poll();
            if (!_court.Open) { _nativeOverlay.CourtyardView = false; return false; }
            if (Time.frameCount < _overlayTextureReadyFrame) return true;
            _court.Draw(this, x, y, height);
            _nativeOverlay.CourtyardView = true;
            _nativeOverlay.ClearDesktopClip();
            _nativeOverlay.SetSource(_court.Output, _court.Frame, true);
            return true;
        }
        catch (Exception error)
        {
            _courtFailed = true;
            CloseCourtyard();
            Debug.LogError("[Courtyard] returning to desktop: " + error);
            return false;
        }
    }

    void CloseCourtyard()
    {
        if (_nativeOverlay) _nativeOverlay.CourtyardView = false;
        _court?.Dispose();
        _court = null;
    }

    sealed class CourtRoom : IDisposable, IStudySurface
    {
        internal static readonly bool Requested = LifeReview.Empty &&
            Environment.GetEnvironmentVariable("FX_COURTYARD") == "1";
        internal RenderTexture Output { get; private set; }
        internal Rect Frame { get; private set; }
        internal bool Open { get; private set; } = true;
        readonly CourtyardBreeze _breeze;
        readonly CourtyardComparison _grid;
        readonly bool _study = Environment.GetEnvironmentVariable("FX_COURTYARD_STUDY")=="1";
        internal bool Study => Open && _study && _aligned && !_hide && !_empty;
        internal CourtyardSet Set => _grid.Set;
        internal Vector2 World(Vector2 uv) => _map.ToDesktop(uv);
        internal Vector2 Projected(Vector2 screen) => _map.Project(screen);
        internal RoomAttention Mind { get; private set; }
        internal RoomBalance Balance { get; private set; }
        readonly RoomClock trialClock;
        readonly RoomElapsed elapsed;
        bool _continuityPersist;
        string _continuityStorePath;
        double _nextContinuitySave, _nextContinuityStatus;
        double? _coverOverride;
        readonly DateTime? skyOrigin;
        readonly double skyRate;
        double nextClockLog;
        double? takeStart;
        internal float? Daylight { get; private set; }
        bool morning;
        readonly bool compactReview;

        // Isolated R38 only. A compressed sky never accelerates the actor.
        bool SampleTrialClock(Model3DRenderer owner)
        {
            if (trialClock == null) return true;
            var sample = trialClock.Sample();
            Balance.SampleQuestions(sample.ElapsedSeconds);
            if (elapsed!=null)
            {
                double cover=_coverOverride ?? owner._nativeOverlay.CoveredFraction();
                var step=elapsed.Step(sample,cover);
                Balance.Advance(step);
                if (step.StateChanged)
                    Debug.Log($"[Cover] t={sample.ElapsedSeconds:F2} state={step.State} seen={Balance.QuestionSamples} open={Balance.Questions.UnresolvedCount} rest={elapsed.TotalOccludedRestSeconds:F2}");
            }
            // Start the fixture at the first captured frame, after model warmup.
#if FX_DAILY && UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (!takeStart.HasValue && _lifeCapture!=null && _lifeCapture.Seen>0)
#else
            if (!takeStart.HasValue)
#endif
                takeStart=sample.ElapsedSeconds;
            double takeTime=sample.ElapsedSeconds-(takeStart ?? sample.ElapsedSeconds);
            var sky = skyOrigin?.AddHours(takeTime * skyRate) ?? sample.WallTime;
            Daylight = (float)RoomClock.DaylightAt(sky);
            morning = sky.Hour < 12;
            if (sample.ElapsedSeconds >= nextClockLog)
            {
                nextClockLog = sample.ElapsedSeconds + 1;
                Debug.Log($"[Night] t={sample.ElapsedSeconds:F2} hour={sky.TimeOfDay.TotalHours:F2} daylight={Daylight:F3} active={sample.ActivitySeconds:F3} rest={Balance.RestTendency:F3} samples={Balance.QuestionSamples} pending={Balance.Questions.UnresolvedCount} closed={Balance.Questions.ClosedCount}");
            }
            if (_continuityPersist && Balance!=null && Balance.Questions!=null)
            {
                if (sample.ElapsedSeconds >= _nextContinuitySave)
                {
                    _nextContinuitySave = sample.ElapsedSeconds + 3.0;
                    SaveContinuityState();
                }
                if (sample.ElapsedSeconds >= _nextContinuityStatus)
                {
                    _nextContinuityStatus = sample.ElapsedSeconds + 1.0;
                    WriteContinuityStatus(sample.ElapsedSeconds);
                }
            }
            return elapsed==null || elapsed.Last.Drawable || !takeStart.HasValue;
        }
        internal int Subject => Balance?.Target ?? Mind.Target;
        internal float Clock => _time;
        readonly PassingInterest outside = new PassingInterest();
        LifeWindowPulse rectangle;
        FamiliarPlace familiar;
        internal void RememberPosition(bool stable, bool engaged)
        {
            if (!LifeReview.Threshold) return;
            float x=_map.Target.x;
            if (LifeReview.Wings)
            {
                familiar.Visit(.5f*x,x<WingSpace.Opening+.026f || x>2-WingSpace.Opening-.026f,
                    stable && engaged && Mind.Investigating,.25f);
                return;
            }
            familiar.Visit(x,x<.318f || x>.771f,stable && engaged,.25f);
        }
        internal float Familiarity(Vector2 point) =>
            LifeReview.Wings ? familiar.Association(.5f*point.x,.285f) : 0;
        internal float PreferSide(float rest)
        {
            if (!LifeReview.Threshold) return 0;
            float x=_map.Target.x;
            if (LifeReview.Wings)
            {
                float cover=Mathf.InverseLerp(.008f,.09f,Mathf.Min(x,2-x)-WingSpace.Opening);
                return familiar.Prefer(x*.5f,cover,rest)*32/(9*CourtyardProjection.Body);
            }
            float overlap=Mathf.InverseLerp(0,.06f,Mathf.Min(x-.324f,.768f-x));
            float toward=familiar.Prefer(x,overlap,rest);
            return toward*16/(9*CourtyardProjection.Body);
        }
        internal void LeftPosition() { if (!LifeReview.Wings) familiar.Depart(); }
        internal int Patch => Set.Count;
        internal Vector2 At(int id)
        {
            if (id==Patch) return LifeReview.Wings ? WingSpace.Landmark(Frame,
                new Vector2(Screen.width,Screen.height),outside.Point) : outside.Point;
            var uv=Set.Anchor(id);
            return LifeReview.Wings ? WingSpace.ToWing(uv) : uv;
        }
        Vector2 IStudySurface.Anchor(int id) => At(id);
        float IStudySurface.Sample(int id) => id!=Patch ? Set.Sample(id) :
            outside.Settled ? 1f : float.NaN;

        internal void LoseView()
        {
            outside.Clear();
            rectangle=default;
            if (LifeReview.Threshold && Mind!=null) Mind.Retire(Patch);
        }

        internal void Refresh(M15DesktopSense sense, bool canSee)
        {
            if (!LifeReview.Threshold) return;
            if (!canSee || !sense.ObserveWindows) { LoseView(); return; }
            var w=sense.Window;
            bool pending=outside.Pending;
            bool visible=pending && sense.ContainsWindow(rectangle.X,rectangle.Y,rectangle.Width,rectangle.Height);
            if (pending)
            {
                var moved=sense.ContinueWindow(rectangle.X,rectangle.Y,rectangle.Width,rectangle.Height);
                if (moved.Strength>0) w=moved;
            }
            bool changed=w.Strength>0 && !w.Gone;
            var screen=new Vector2(Screen.width,Screen.height);
            Vector2 point=new Vector2(w.X,w.Y);
            bool inside=changed && (LifeReview.Wings ? WingSpace.Visible(Frame,screen,point) :
                PassingInterest.TryProject(Frame,screen,point,out point));
            outside.Tick(.25f,visible || inside);
            if (pending && (!outside.Pending || inside)) Mind.Retire(Patch);
            if (inside)
            {
                outside.Notice(point,w.Strength);
                rectangle=w;
            }
            else if (!outside.Pending) rectangle=default;
        }

        internal float CompetingChange(float curiosity,float rest)
        {
            float pressure=outside.Value(curiosity,rest);
            if (Set.Motion(out var moving,out float value) &&
                (moving-Set.Anchor(Mind.Target)).sqrMagnitude>.0064f)
                pressure=Mathf.Max(pressure,Mathf.Clamp01(value));
            return pressure;
        }
        internal void OfferView(Vector2 actor,float height,float curiosity,float rest)
        {
            if (!LifeReview.Threshold) return;
            float value=outside.Value(curiosity,rest);
            if (value<.46f) return;
            Vector2 point=At(Patch);
            float distance=Vector2.Distance(World(point),actor)/height;
            Mind.Consider(Patch,point,distance,value,false,curiosity,0,rest);
        }

        internal void Looked()
        {
            outside.Leave();
            rectangle=default;
            Mind.Retire(Patch);
        }
        readonly Material _room;
        readonly bool _empty = Environment.GetEnvironmentVariable("FX_COURTYARD_VACANT") == "1";
        bool _f8, _f9, _hide, _aligned;
        bool _looking;
        double _observedAt;
        float _familiar;
        float _start = -1, _time, _pulse = -100;
        Vector2 _origin, _glint;
        float _notice;
        CourtyardProjection _map;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern short GetAsyncKeyState(int key);
        static bool Pressed(int vk, ref bool prev)
        {
            bool down = (GetAsyncKeyState(vk) & 0x8000) != 0;
            bool pressed = down && !prev;
            prev = down;
            return pressed;
        }
        internal CourtRoom()
        {
            var paint = Resources.Load<Texture2D>("M4/CourtyardMoon");
            var post = Resources.Load<Texture2D>("M4/CourtyardPost");
            var shader = Resources.Load<Shader>("M4/Courtyard");
            if (!paint || !post || !shader || !shader.isSupported) throw new InvalidOperationException("Missing moon gallery");
            _breeze = new CourtyardBreeze();
            _room = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            _room.SetTexture("_Sky",paint);
            _room.SetTexture("_Post",post);
            if (_study || Environment.GetEnvironmentVariable("FX_COURTYARD_QUAD") == "1")
            {
                try
                {
                    _grid=new CourtyardComparison();
                    if (_study)
                    {
                        string layout=Environment.GetEnvironmentVariable("FX_STUDY_LAYOUT") ?? "";
                        Set.ConfigureStudy(layout.Contains("exchange"), layout.Contains("open"));
                        if (LifeReview.SeatEnabled) Set.ConfigureSeat(true, LifeReview.SeatHeightSet);
                        Mind=new RoomAttention(Set.Count+(LifeReview.Threshold ? 1 : 0));
                        Mind.EnableStudy();
                        if (LifeReview.Balance)
                        {
                            Balance=new RoomBalance(Set.Count,LifeReview.Forget);
                            string start=Environment.GetEnvironmentVariable("FX_NIGHT_START");
                            if (!LifeReview.Forget && !string.IsNullOrEmpty(start))
                            {
                                if (start!="local")
                                {
                                    var culture=System.Globalization.CultureInfo.InvariantCulture;
                                    var hour=double.Parse(start,culture);
                                    skyRate=double.Parse(Environment.GetEnvironmentVariable("FX_NIGHT_RATE")??"0",culture);
                                    if (!(hour>=0 && hour<24 && skyRate>=0 && skyRate<=2))
                                        throw new ArgumentException("Invalid sky sampling range");
                                    skyOrigin=DateTime.Today.AddHours(hour);
                                }
                                trialClock=new RoomClock();
                                compactReview=Environment.GetEnvironmentVariable("FX_NIGHT_WIDTH")=="1024";
                                var previous=Environment.GetEnvironmentVariable("FX_ROOM_LOAD");
                                if (!string.IsNullOrEmpty(previous) && DataPathConfig.IsTestMode)
                                {
                                    elapsed=new RoomElapsed();
                                    Balance.EnableChoice(float.Parse(previous,System.Globalization.CultureInfo.InvariantCulture));
                                }
                            }
                        }
                        if (DataPathConfig.IsTestMode && Environment.GetEnvironmentVariable("FX_ROOM_CONTINUITY")=="1")
                        {
                            // 记忆连续性研究模式：开启 RoomThread 选择决策、进度非时间衰减持久化与遮挡测试注入。
                            if (Balance==null) Balance=new RoomBalance(Set.Count,false);
                            _continuityStorePath=ResolveContinuityStorePath();
                            _continuityPersist=true;
                            if (trialClock==null) trialClock=new RoomClock();
                            if (elapsed==null) elapsed=new RoomElapsed();
                            if (!Balance.Choosing)
                            {
                                float initLoad=0f;
                                string loadEnv=Environment.GetEnvironmentVariable("FX_ROOM_LOAD");
                                if (!string.IsNullOrEmpty(loadEnv))
                                    float.TryParse(loadEnv,out initLoad);
                                Balance.EnableChoice(Mathf.Clamp01(initLoad));
                            }
                            bool restored=RoomThreadStateStore.LoadBalance(_continuityStorePath,Balance);
                            Debug.Log($"[RoomContinuity] store={_continuityStorePath} restored={restored} open={Balance.Questions.UnresolvedCount} closed={Balance.Questions.ClosedCount}");
                        }
                    }
                }
                catch { Dispose(); throw; }
            }
            Debug.Log("[Courtyard] Moon archive loaded");
        }
        internal void Poll()
        {
            if (Pressed(0x77,ref _f8) || NativeLive2DOverlay.LeaveRoom)
            {
                if (NativeLive2DOverlay.LeaveRoom && (GetAsyncKeyState(0x10) & 0x8000)!=0)
                    Application.Quit();
                NativeLive2DOverlay.LeaveRoom = false;
                ChangeView(!Open);
            }
            if (Pressed(0x78,ref _f9))
            {
                _hide = !_hide;
                if (_hide) LoseView();
            }
        }
        void ChangeView(bool active)
        {
            if (Open==active) return;
            LoseView();
            familiar=default;
            Mind?.Clear();
            if (_study) { Set.Release(); Set.Lift.Reset(); }
            Open = active;
            _looking = false;
            _pulse = -100;
            _notice = 0;
            NativeLive2DOverlay.TapRoom = false;
            Debug.Log("[Courtyard] view=" + (active ? "room" : "desktop"));
        }
        internal void Control(string command)
        {
            if (command=="room" || command=="desktop") { ChangeView(command=="room"); return; }
            if (command=="cover:on") { _coverOverride=1.0; Debug.Log("[RoomContinuity] cover=on"); return; }
            if (command=="cover:off") { _coverOverride=0.0; Debug.Log("[RoomContinuity] cover=off"); return; }
            if (command=="cover:real") { _coverOverride=null; return; }
            if (command=="save_threads") { SaveContinuityState(); return; }
            if (command=="empty" || command=="actor") _hide=command=="empty";
            else if (command.StartsWith("seat:",StringComparison.Ordinal)) { /* handled via owner below */ }
            else if (command.StartsWith("point:",StringComparison.Ordinal))
            {
                var parts=command.Split(':');
                if (!Open || parts.Length!=3 || !int.TryParse(parts[1],out int x) ||
                    !int.TryParse(parts[2],out int y) || x<0 || x>=Frame.width || y<0 || y>=Frame.height) return;
                NativeLive2DOverlay.TapPixels=new Vector2(x,y);
                NativeLive2DOverlay.TapRoom=true;
            }
            else return;
            Debug.Log("[Courtyard] isolated probe " + command.Split(':')[0]);
        }
        internal void Offer(ref M14Sense sense, ref float cueY)
        {
            if (!Open || _hide || _empty || sense.Flow || sense.Call ||
                sense.Strength > .02f || !_aligned) return;
            Vector2 target = _glint;
            float salience = _notice;
            if (!_study) _grid?.Observe(ref target,ref salience);
            if (salience < .02f) return;
            Vector2 point = _map.ToDesktop(target);
            if (point.x < 0 || point.x > Screen.width || point.y < 0 || point.y > Screen.height) return;
            // Only the existing perception auction can choose to act.
            sense = new M14Sense(false, 1 - 2 * point.x / Screen.width, salience);
            cueY = point.y / Screen.height;
        }

        // Ambient motion may bid for free gaze only. Feeding it into the user's
        // cue channel repeatedly cancelled ongoing activity in the initial study.
        internal void ObserveAir(ref M18Plan plan, bool free, double now)
        {
            float dt = Mathf.Clamp((float)(now-_observedAt),0,1);
            _observedAt = now;
            _familiar *= Mathf.Exp(-dt/34);
            bool ongoing = _looking;
            _looking = false;
            if (LifeReview.Threshold || !Open || !_aligned || _hide || _empty || !free || plan.Look!=M18Focus.None ||
                plan.Focus!=M18Focus.None || plan.Step!=0 || plan.Turn!=0 || plan.Reach>0 ||
                !_breeze.TryNotice(_map.Target,out Vector2 point,out float value)) return;
            if (value < (ongoing ? .32f : .55f) + .56f*_familiar) return;
            Vector2 at = _map.ToDesktop(point);
            if (at.x < 0 || at.x >= Screen.width || at.y < 0 || at.y >= Screen.height) return;
            plan.Look = M18Focus.Horizon;
            plan.X = at.x / Screen.width;
            plan.Y = at.y / Screen.height;
            plan.FollowWithHead = ongoing && value > .55f;
            _looking = true;
            _familiar = Mathf.Min(1,_familiar+dt*value*.53f);
        }

        void Resize(int floor)
        {
            int width = _grid == null || _study ? CourtyardProjection.Width(Screen.width,Screen.height)
                : CourtyardComparison.Width(Screen.width,Screen.height);
            if (compactReview) width = Mathf.Min(width,1024);
            int height = width * 9 / 16;
            Frame = new Rect((Screen.width-width)/2,(Screen.height-height)/2,width,height);
            if (LifeReview.Wings)
            {
                Frame=WingSpace.Frame(Screen.width,floor);
                width=(int)Frame.width;
                height=(int)Frame.height;
            }
            if (Output && Output.width == width && Output.height==height) return;
            Release();
            Output = new RenderTexture(width,height,24,RenderTextureFormat.ARGB32)
            { name = "Moon archive", useMipMap = false, hideFlags = HideFlags.HideAndDontSave };
            if (!Output.Create()) throw new InvalidOperationException("Room texture unavailable");
        }

        internal void Draw(Model3DRenderer owner, float x, float y, float height)
        {
            Resize(LifeReview.Wings ? owner._pet.GetGroundFloor() : Screen.height);
            float clock = Time.realtimeSinceStartup;
            if (_start < 0) _start = clock;
            _time = clock - _start;
            if (!SampleTrialClock(owner)) return; // keep the last presented layer under the opaque window
            float wind = .48f*Mathf.Sin(.78f*_time) + .32f*Mathf.Sin(1.83f*_time) + .20f*Mathf.Sin(.34f*_time);
            const float body = CourtyardProjection.Body;
            _aligned = true;
            float step = body*9f/(16*height);
            float center = (LifeReview.Wings ? 1 : CourtyardProjection.Centre) + (x - Screen.width*.5f)*step;
            _map = new CourtyardProjection(new Vector2(x,y),new Vector2(center,.164f),height,body);
            if (_grid != null && Set.ShowLedge)
                owner.UpdateRoomSeatFromCourtyard(center, height, Set.LedgeHeight,
                    CourtyardSet.LedgeFrontEdgeX, CourtyardSet.LedgeDepth, CourtyardSet.LedgeHalfZ);
            Rect bounds = owner._overlayDrawRect;
            var bl = _map.Project(new Vector2(bounds.xMin,bounds.yMax));
            var tr = _map.Project(new Vector2(bounds.xMax,bounds.yMin));
            Vector2 Foot(HumanBodyBones joint)
            {
                Transform bone = owner._animator.GetBoneTransform(joint);
                return bone ? _map.Project(owner.M0AnchorScreenPoint(bone.position)) : _map.Target;
            }
            var left = Foot(HumanBodyBones.LeftFoot);
            var right = Foot(HumanBodyBones.RightFoot);
            _room.SetVector("_Actor",new Vector4(bl.x,bl.y,tr.x-bl.x,tr.y-bl.y));
            _room.SetVector("_Soles",new Vector4(left.x,left.y,right.x,right.y));
            _room.SetVector("_Place",new Vector4(center,_map.Target.y,_hide || _empty ? 0 : 1,wind));
            _room.SetFloat("_Clock",_time);

            // The isolated room accepts only local attention and prop input.
            if (NativeLive2DOverlay.TapRoom)
            {
                NativeLive2DOverlay.TapRoom = false;
                var pos = NativeLive2DOverlay.TapPixels;
                var point = new Vector2(Mathf.Clamp01(pos.x/Frame.width),Mathf.Clamp01(1-pos.y/Frame.height));
                if (LifeReview.Wings) point=WingSpace.FromFrame(point);
                bool handled=false;
                if (Study)
                {
                    // A forgiving hit region follows the actual projected head and sternum.
                    Vector2 Delta(Vector2 pt) => Vector2.Scale(point-pt,new Vector2(16f/9,1));
                    Vector2 chest=Foot(HumanBodyBones.Chest);
                    Vector2 head=Foot(HumanBodyBones.Head);
                    if (Delta(head).magnitude < body*.155f || Delta(chest).magnitude < body*.18f)
                    {
                        owner.CallInRoom();
                        handled=true;
                    }
                }
                if (LifeReview.Wings)
                {
                    if (point.x>WingSpace.Opening && point.x<2-WingSpace.Opening) handled=true;
                    point=WingSpace.Local(point);
                }
                if (!handled && (_grid==null || !_grid.Touch(_study ? point*.5f : point,_time)))
                {
                    _origin = _grid==null || _study ? point : new Vector2(Mathf.Repeat(2*point.x,1),Mathf.Repeat(2*point.y,1));
                    _pulse = _time;
                }
            }
            if (_study)
            {
                bool clear=Study && Subject>=0 && !owner._pet.isDragging && !owner.DailyUserActive &&
                    owner._screenAttention.CurrentControl.Authority==FuXuanPet.Core.M0.ControlAuthority.Autonomous;
                Vector2 RoomJoint(HumanBodyBones bone)
                {
                    var p=Foot(bone);
                    if (LifeReview.Wings && center>1) p.x-=1;
                    return p;
                }
                Set.Advance(_time,RoomJoint(HumanBodyBones.LeftHand),RoomJoint(HumanBodyBones.RightHand),
                    RoomJoint(HumanBodyBones.Head),owner._m18Left,owner._m18Right,clear);
            }
            float age = _time - _pulse;
            float u = Mathf.SmoothStep(0,1,age/2.4f);
            _glint = Vector2.Lerp(_origin,new Vector2(.877f,.422f),u);
            _glint.y += 4*u*(1-u)*Mathf.Min(.15f,1-Mathf.Max(.422f,_origin.y));
            _notice = .93f*(1-Mathf.SmoothStep(0,1,(age-1.6f)/1.1f));
            _room.SetVector("_Letter",new Vector4(_glint.x,_glint.y,age,_notice));

            if (_grid!=null && LifeReview.DrawMemory)
            {
                var thought=owner._thought;
                var tip=Foot(thought.Side>0 ? HumanBodyBones.LeftIndexDistal : HumanBodyBones.RightIndexDistal);
                _grid.Recollect(thought,tip,Study && !owner.DailyUserActive && !owner.ScreenOwnsPose &&
                    !owner._pet.isDragging && !owner._motion.HasPhysicalControl && !owner._m17Call &&
                    !owner._m18Cancel && owner._screenAttention.CurrentControl.Authority==
                    FuXuanPet.Core.M0.ControlAuthority.Autonomous);
            }
            var prev = RenderTexture.active;
            try
            {
                if (_grid != null)
                {
                    _grid.Draw(_room,_breeze,owner._overlayRT,owner._overlayCamera,owner._meshRenderer,Output,_time,wind,_study,Daylight,morning);
                    return;
                }
                Graphics.Blit(owner._overlayRT,Output,_room);
                RenderTexture.active = Output;
                GL.Clear(true,false,Color.clear);
                _breeze.Draw(_time,wind);
            }
            finally { RenderTexture.active = prev; }
        }
        void Release()
        {
            if (Output) { Output.Release(); Destroy(Output); Output = null; }
        }
        string ResolveContinuityStorePath()
        {
            string custom=Environment.GetEnvironmentVariable("FX_ROOM_THREAD_STORE");
            if (!string.IsNullOrWhiteSpace(custom) && DataPathConfig.IsTestMode)
            {
                string full=Path.GetFullPath(custom);
                if (full.StartsWith(@"E:\FuXuanLab\scratch\",StringComparison.OrdinalIgnoreCase)) return full;
            }
            return Path.Combine(DataPathConfig.DataRoot,"room_threads.json");
        }

        void SaveContinuityState()
        {
            if (!_continuityPersist || Balance==null || Balance.Questions==null || string.IsNullOrEmpty(_continuityStorePath)) return;
            try { RoomThreadStateStore.SaveBalance(_continuityStorePath,Balance); }
            catch (Exception ex) { Debug.LogWarning("[RoomContinuity] save failed: "+ex.Message); }
        }

        void WriteContinuityStatus(double now)
        {
            if (string.IsNullOrEmpty(_continuityStorePath)) return;
            string live=Path.Combine(Path.GetDirectoryName(_continuityStorePath),"room_threads_live.json");
            var sb=new System.Text.StringBuilder(1024);
            var q=Balance.Questions;
            sb.Append("{\"t\":").Append(now.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture))
              .Append(",\"occluded\":").Append(q.Occluded?"true":"false")
              .Append(",\"can_observe\":").Append(Balance.CanObserve?"true":"false")
              .Append(",\"target\":").Append(Balance.Target)
              .Append(",\"thread_value\":").Append(Balance.ThreadValue.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture))
              .Append(",\"samples\":").Append(Balance.QuestionSamples)
              .Append(",\"unresolved\":").Append(q.UnresolvedCount)
              .Append(",\"closed\":").Append(q.ClosedCount)
              .Append(",\"threads\":[");
            var list=q.GetUnresolvedThreads();
            for (int i=0;i<list.Length;i++)
            {
                if (i>0) sb.Append(',');
                string id=list[i].TargetId.Replace("\"", "").Replace("\\", "");
                sb.Append("{\"id\":\"").Append(id).Append("\",\"st\":").Append((int)list[i].Status)
                  .Append(",\"prog\":").Append(list[i].Progress.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture))
                  .Append(",\"att\":").Append(list[i].AttemptCount)
                  .Append(",\"retry\":").Append(q.EvaluateRetry(list[i].TargetId,q.Now,list[i].Status!=RoomThreadStatus.Deferred||!q.Occluded).CanRetry?"true":"false")
                  .Append('}');
            }
            sb.Append("]}");
            try { RoomThreadStateStore.WriteAllTextAtomic(live,sb.ToString()); } catch { }
        }

        public void Dispose()
        {
            if (_continuityPersist) SaveContinuityState();
            Release();
            _grid?.Dispose();
            _breeze.Dispose();
            if (_room) Destroy(_room);
        }
    }
}
#endif
#endif
