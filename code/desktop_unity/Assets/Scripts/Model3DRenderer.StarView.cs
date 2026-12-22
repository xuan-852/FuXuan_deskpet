#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using UnityEngine;
using FuXuanPet.Core.M4;
using FuXuanPet.Reading.Acting;
using FuXuanPet.StarMaking;
using H = UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    // An explicitly requested, temporary Player owns the render context.
    // The caller may propose data; only this Player may accept a revision.
    sealed class StarView : IDisposable
    {
        [Serializable] sealed class Change
        {
#pragma warning disable 0649
            public long seq, epoch, stamp, basis;
            public string data, action;
            public bool clear;
#pragma warning restore 0649
        }

        readonly Model3DRenderer owner;
        readonly string input, state;
        readonly StarMakingStageController stage;
        readonly StarMakingRenderer view;
        readonly ProjectionLight light;
        readonly Vector3 headAxis;
        readonly PalmStudy study;
        public bool InHand => study != null;
        DateTime observed;
        long seq, revision, lastEpoch = -1;
        bool active;
        double checkAt, shownAt;
        string status;
        public Vector3 Focus { get; private set; }
        public string Request { get; private set; }

        public StarView(Model3DRenderer owner, string dir)
        {
            this.owner = owner;
            if (Environment.GetEnvironmentVariable("FX_LIGHTCRAFT")=="1")
                study = new PalmStudy(owner);
            input = Path.Combine(dir, "star.json");
            state = Path.Combine(dir, "stage.txt");
            var placement = StarStagePlacement.Default;
            placement.AnchorOffsetFromFeet = new Vector3(1.14f,1.02f,-.38f);
            placement.HalfExtentsMeters = new Vector3(.92f,.85f,.48f);
            stage = new StarMakingStageController(placement);
            view = new StarMakingRenderer(FuXuan3DDefaults.ModelLayer);
            light = new ProjectionLight(owner.isolatedWorldOrigin);
            headAxis = owner._animator.GetBoneTransform(H.Head).InverseTransformDirection(Vector3.back);
        }

        void Report(long epoch, string result)
        {
            string row = $"{epoch} {seq} {revision} {result}";
            if (status == row) return;
            try
            {
                File.WriteAllText(state,row);
                status = row;
                Debug.Log($"[StarView] {row} at={Time.realtimeSinceStartupAsDouble:F3}");
            }
            catch (IOException) { }
        }

        void Clear(long epoch)
        {
            study?.Release();
            stage.CancelOrPreempt(epoch);
            revision = 0;
            Request = null;
        }

        void ReadChange(double now, long epoch)
        {
            DateTime stamp = File.GetLastWriteTimeUtc(input);
            if (stamp==observed || !File.Exists(input)) return;
            using var stream = new FileStream(input,FileMode.Open,FileAccess.Read,FileShare.Read | FileShare.Delete);
            if (stream.Length < 2 || stream.Length > 65536) { observed=stamp; return; }
            using var reader = new StreamReader(stream);
            var p = JsonUtility.FromJson<Change>(reader.ReadToEnd());
            observed = stamp;
            if (p == null || p.seq <= seq) return;
            seq = p.seq;
            long ms = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (p.epoch != epoch || p.stamp < ms-2200 || p.stamp > ms+200)
                { Report(epoch,"STALE"); return; }
            if (p.clear) { Clear(epoch); Report(epoch,"CLEAR"); return; }
            if (p.basis!=revision) { Report(epoch,"WRONG_BASE"); return; }
            if (study!=null)
            {
                bool create = p.action=="make";
                if (!study.Accept(p.action,p.data)) { Report(epoch,"REJECTED"); return; }
                if (create) {revision=seq;Request="study-"+seq;}
                Report(epoch,"OK");
                return;
            }
            if (!stage.TryApplyJson(p.data,epoch,now,out string code,out _))
                { Report(epoch,code); return; }
            revision = seq;
            shownAt = now;
            Request = "scene-" + seq;
            Report(epoch,"OK");
        }

        public bool Step(double now, long epoch, bool allow)
        {
            if (epoch != lastEpoch || active != allow)
            {
                if (revision!=0) Clear(epoch);
                lastEpoch=epoch;
                active=allow;
                Report(epoch, !allow ? "BUSY" : view.Ready ? "READY" : "NO_SHADER");
            }
            if (now >= checkAt && allow && view.Ready)
            {
                checkAt = now + .045;
                try { ReadChange(now,epoch); }
                catch (IOException) { }
                catch (ArgumentException) { Report(epoch,"INVALID"); }
                catch (UnauthorizedAccessException) { Report(epoch,"UNAVAILABLE"); }
            }
            if (study!=null)
            {
                study.Tick(Time.deltaTime);
                Focus=study.Focus;
                return revision!=0;
            }
            stage.Step(Time.deltaTime,epoch,now);
            view.Render(stage, owner.isolatedWorldOrigin,owner._overlayCamera.transform.forward);
            light.Show(stage, (float)(now-shownAt),
                owner._animator.GetBoneTransform(H.LeftHand).position-owner.isolatedWorldOrigin);
            if (revision==0 || !stage.TryGetCharacterFocusHint(out Vector3 offset,out _,out _))
                return false;
            Focus = owner.isolatedWorldOrigin + offset;
            return true;
        }

        public M18Goal AttentionGoal(ReadingIntent intent)
        {
            if(study!=null) return study.Goal();
            if (!stage.TryGetCharacterFocusHint(out Vector3 point,out _,out float strength)) return default;
            var chest = owner._animator.GetBoneTransform(HumanBodyBones.Chest).position;
            var offset = owner.isolatedWorldOrigin + point - chest;
            // A fresh construction or correction attracts the arm; gaze can
            // remain after the need to manipulate it subsides.
            // The locomotion provider accepts a new wrist request only once
            // the turn is finished. Keep the spatial goal stable through that
            // handover instead of decaying it while the feet are moving.
            if (strength < .35f || Time.realtimeSinceStartupAsDouble - shownAt > 3.2) return default;
            // The wrist presents the model from below. Let the eyes track
            // high nodes without pulling the palm across the face.
            var height = Mathf.Clamp(.15f+offset.y*.48f,.03f,.30f);
            return new M18Goal(new M18Plan { Focus=M18Focus.Cue, Look=M18Focus.Cue,
                Side=intent.PreferredHand==ReadingHandPreference.Left ? 1 : -1,
                Reach=.92f, Lift=height,
                Spread=Mathf.Clamp(Mathf.Abs(offset.x)*.6f,.51f,.78f), Depth=.74f,
                Bend=.12f, Incline=Mathf.Clamp01(intent.DistanceMeters*.13f) });
        }

        float yaw, pitch, yawSpeed, pitchSpeed;
        public void Orient(PoseFrame pose, bool engaged)
        {
            Vector3 direction = Focus - (Vector3)pose.WorldMatrix(H.Head).GetColumn(3);
            Vector3 actual = pose.WorldRotation(H.Head) * headAxis;
            float desired = Mathf.Clamp(Mathf.Atan2(-direction.x,-direction.z)*Mathf.Rad2Deg,-64,64);
            float heading = Mathf.Atan2(-actual.x,-actual.z)*Mathf.Rad2Deg;
            float elevation = Mathf.Asin(Mathf.Clamp(direction.normalized.y,-1,1))*Mathf.Rad2Deg;
            float tilt = Mathf.Asin(Mathf.Clamp(actual.y,-1,1))*Mathf.Rad2Deg;
            float error = Mathf.DeltaAngle(heading,desired);
            yaw = Mathf.SmoothDamp(yaw, engaged ? Mathf.Clamp(error*.91f,-49f,49f) : 0,
                ref yawSpeed,.155f,210,Time.deltaTime);
            pitch = Mathf.SmoothDamp(pitch, engaged ? Mathf.Clamp(elevation*.73f-tilt,-15f,16f) : 0,
                ref pitchSpeed,.19f,110,Time.deltaTime);
            pose.AddWorldRotation(H.Chest, Vector3.up, yaw*.33f);
            pose.AddWorldRotation(H.Neck, Vector3.up, yaw*.27f);
            pose.AddWorldRotation(H.Head, Vector3.up, yaw*.40f);
            pose.AddWorldRotation(H.Head, Quaternion.Euler(0,heading+yaw,0)*Vector3.right,pitch);
            if (engaged) study?.Constrain(pose);
        }
        public void Dispose() { study?.Dispose(); light.Dispose(); view.Dispose(); }
    }
    // A single alpha mesh for the projection's light, anchored to its real nodes.
    // No desktop pixels or scene-specific waypoints are involved.
    sealed class ProjectionLight : IDisposable
    {
        readonly Mesh mesh;
        readonly GameObject root;
        readonly Material mat;
        readonly Texture2D falloff;
        readonly System.Collections.Generic.List<Vector3> points = new(4096);
        readonly System.Collections.Generic.List<Vector2> uv = new(4096);
        readonly System.Collections.Generic.List<Color32> colors = new(4096);
        readonly System.Collections.Generic.List<int> tris = new(6144);

        public ProjectionLight(Vector3 origin)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (!shader) return;
            falloff = new Texture2D(64,64,TextureFormat.RGBA32,false)
                {hideFlags=HideFlags.HideAndDontSave, wrapMode=TextureWrapMode.Clamp};
            for (int y=0;y<64;y++)
            for (int x=0;x<64;x++)
            {
                float a = Mathf.Clamp01(1-new Vector2(x-31.5f,y-31.5f).magnitude/31.5f);
                falloff.SetPixel(x,y,new Color(1,1,1,a*a*(.4f+.6f*a)));
            }
            falloff.Apply(false,true);
            mat = new Material(shader) {mainTexture=falloff,hideFlags=HideFlags.HideAndDontSave,renderQueue=3090};
            root = new GameObject("ProjectionLight") {layer=FuXuan3DDefaults.ModelLayer,hideFlags=HideFlags.HideAndDontSave};
            root.transform.position=origin;
            mesh=new Mesh {hideFlags=HideFlags.HideAndDontSave};
            mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh=mesh;
            root.AddComponent<MeshRenderer>().sharedMaterial=mat;
        }

        void Glow(Vector3 pos, float rx,float ry,Color color,float alpha,float angle=0)
        {
            if (alpha<.006f) return;
            int v=points.Count;
            float s=Mathf.Sin(angle),c=Mathf.Cos(angle);
            var x=new Vector3(c,s,0)*rx;
            var y=new Vector3(-s,c,0)*ry;
            color.a=Mathf.Clamp01(alpha);
            points.Add(pos-x-y); points.Add(pos-x+y); points.Add(pos+x+y); points.Add(pos+x-y);
            uv.Add(Vector2.zero); uv.Add(Vector2.up); uv.Add(Vector2.one); uv.Add(Vector2.right);
            for(int i=0;i<4;i++) colors.Add(color);
            tris.Add(v);tris.Add(v+1);tris.Add(v+2);tris.Add(v);tris.Add(v+2);tris.Add(v+3);
        }
        void Glint(Vector3 p, Color tint, float unit, float intensity)
        {
            Glow(p,unit,unit,tint,intensity*.76f);
            Glow(p,unit*.085f,unit*.9f,Color.white,intensity);
            Glow(p,unit*.62f,unit*.088f,Color.white,intensity);
        }
        public void Show(StarMakingStageController stage,float age,Vector3 source)
        {
            if (!mesh) return;
            mesh.Clear();
            if(stage.MasterPresence<.005f) return;
            points.Clear(); uv.Clear(); colors.Clear(); tris.Clear();
            float t=Time.time;
            foreach (var node in stage.Nodes)
            {
                Color ink = node.CurrentMainColor;
                float a = node.VisibilityWeight;
                Vector3 p=node.CurrentPos;
                float r=Mathf.Clamp(node.CurrentScale.magnitude*.31f,.017f,.20f);
                float shine = .48f+.24f*node.FocusEmphasis;
                p.z-=r*.94f;
                Glow(p, r*3.2f,r*3.2f,ink,a*shine);
                // Asymmetric reflected light and tiny moving caustics give
                // opaque and translucent shapes a common light direction.
                if(node.Form!=StarFormKind.Ring && node.Form!=StarFormKind.Arch)
                {
                    Vector3 rim = p + new Vector3(-r*.28f,r*.29f,-.035f);
                    Glow(rim,r*.81f,r*.46f,Color.white,a*.72f,.65f);
                    if(node.Tier==StarTierKind.Primary)
                        Glint(rim,ink,.095f,a*(.6f+.27f*Mathf.Sin(t*2.1f)));
                }
                for(int k=0;k<10;k++)
                {
                    float phase= k*2.39996f+t*(.48f+.017f*k);
                    float radius = r*(1.35f+.083f*k);
                    Vector3 dust = p+new Vector3(Mathf.Cos(phase)*radius,
                        Mathf.Sin(phase)*(radius*.68f)+Mathf.Cos(phase)*radius*.25f,Mathf.Sin(phase)*radius*.44f);
                    float glimmer = Mathf.Pow(.5f+.5f*Mathf.Sin(phase*3-k),3)*a;
                    Glint(dust,ink,.027f+.01f*(k%2),glimmer*.92f);
                }
            }
            foreach(var edge in stage.Edges)
            {
                var from=Find(stage,edge.Spec.FromId);
                var to=Find(stage,edge.Spec.ToId);
                if(from==null||to==null) continue;
                float u=Mathf.Repeat(edge.PulsePhase,1);
                Vector3 p=Vector3.Lerp(from.CurrentPos,to.CurrentPos,u);
                p.y+=2*u*(1-u)*edge.Spec.ArcLift;
                p.z-=.035f+2*u*(1-u)*Mathf.Abs(edge.Spec.ArcLift)*.35f;
                Glint(p,from.CurrentMainColor,.056f,edge.Presence*.95f);
            }
            if(stage.TryGetCharacterFocusHint(out var center,out _,out float gain))
            {
                Vector3 target=center;
                var color=new Color(1f,.74f,.38f);
                foreach(var n in stage.Nodes)
                    if(n.FocusEmphasis>.4f){color=n.CurrentAccentColor;target=n.CurrentPos;break;}
                float fade = gain*Mathf.Clamp01(1.7f-age);
                if(fade>0)
                {
                    // Lead the moving light from the current wrist to the focus.
                    Glint(source+Vector3.back*.05f, color,.124f,fade);
                    for (int i=0;i<96;i++)
                    {
                        float u=i/95f;
                        float k=Mathf.Clamp01(1-Mathf.Abs(u-age*1.05f)*1.62f);
                        if(k<.01f) continue;
                        var p=Vector3.Lerp(source,target,u);
                        p.y+=Mathf.Sin(u*3.14159f)*(.31f+.025f*Mathf.Sin(u*16+t*3));
                        p.z-=.085f;
                        Glow(p,.025f,.025f,color,k*.73f*fade);
                        if(i%9==0)Glint(p,color,.048f,k*fade);
                    }
                }
            }
            mesh.SetVertices(points);mesh.SetUVs(0,uv);mesh.SetColors(colors);mesh.SetTriangles(tris,0,true);
        }
        static StarNodeRuntimeState Find(StarMakingStageController stage,string id)
        {
            foreach(var n in stage.Nodes) if(n.Id==id)return n;
            return null;
        }
        public void Dispose()
        {
            if(root) UnityEngine.Object.Destroy(root);
            if(mesh) UnityEngine.Object.Destroy(mesh);
            if(mat) UnityEngine.Object.Destroy(mat);
            if(falloff) UnityEngine.Object.Destroy(falloff);
        }
    }
}
#endif
