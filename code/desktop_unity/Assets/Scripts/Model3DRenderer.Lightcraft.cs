#if UNITY_EDITOR || FX_DAILY
using System;
using UnityEngine;
using FuXuanPet.Core.M4;
using FuXuanPet.StarMaking;
using H = UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    // The owner names a purpose, never a clip or a body frame. Contact is
    // measured on the previous committed skeleton, independently of the goal.
    sealed class PalmStudy : IDisposable
    {
        [Serializable] sealed class Shape
        {
#pragma warning disable 0649
            public float[] profile;
            public int facets, lobes, twist, hue, accent, seed, lean, force, friction;
#pragma warning restore 0649
            public bool Valid()
            {
                if(profile==null || profile.Length<8 || profile.Length>192 || profile.Length%2!=0 ||
                    facets<5 || facets>48 || lobes<0 || lobes>10 || hue<0 || hue>359 ||
                    accent<0 || accent>359 || lean < -24 || lean>24 || force<1 || force>10 ||
                    friction<1 || friction>10 || twist < -100 || twist>100 || seed<0 || seed>65521 ||
                    profile[0]!=0 || profile[profile.Length-2]!=1) return false;
                float last=0;
                for(int i=0;i<profile.Length;i+=2) {
                    if(!(profile[i]>=last && profile[i]<=1 && profile[i+1]>=0 && profile[i+1]<=.5f))return false;
                    last=profile[i];
                }
                return true;
            }
        }
        readonly Model3DRenderer r;
        readonly LightcraftView view;
        Shape body;
        Vector3 center, drift, lastIndex, lastRim, palm, target, source;
        Quaternion rotation;
        float size, formed, extension, extendVelocity, grip, brush, impulse, spin, precess;
        float radius, ringY, lastGap, touchTime, diagnostic;
        bool alive, present, touching, validIndex, placed;
        public Vector3 Focus => center;
        public PalmStudy(Model3DRenderer owner) {
            r=owner;
            view=new LightcraftView(FuXuan3DDefaults.ModelLayer);
        }
        Vector3 At(H bone)=>r._animator.GetBoneTransform(bone).position;
        public bool Accept(string action,string json)
        {
            if(action=="make"){
                if(alive || !view.Available || string.IsNullOrEmpty(json) || json.Length>4096)return false;
                Shape next=JsonUtility.FromJson<Shape>(json);
                if(next==null || !next.Valid())return false;
                body=next;
                var pigment=Color.HSVToRGB(body.hue/360f,.79f,.96f);
                var glaze=Color.Lerp(new Color(.99f,.81f,.63f),Color.HSVToRGB(body.accent/360f,.46f,1f),.28f);
                view.SetShape(body.profile,body.facets,body.lobes,body.twist,pigment,glaze,body.seed);
                radius=0;
                for(int i=0;i<body.profile.Length;i+=2)
                    if (body.profile[i+1]>radius){radius=body.profile[i+1];ringY=body.profile[i]-.5f;}
                formed=grip=brush=extension=extendVelocity=impulse=spin=precess=0;
                drift=Vector3.zero;
                placed=present=touching=validIndex=false;
                alive=true;
                center=At(H.Chest)+new Vector3(.19f,.015f,-.33f);
                return true;
            }
            if(!alive)return false;
            if(action=="touch"){
                if(formed<.82f || extension>.2f || present || touching) return false;
                touching=true;touchTime=0;validIndex=false;lastGap=9;
                return true;
            }
            if(action!="hold" && action!="show")return false;
            touching=false;
            present=action=="show";
            return true;
        }

        public void Release() { alive=present=touching=false; }
        public M18Goal Goal() {
            if(!alive)return default;
            bool offer=present && formed>.78f;
            return new M18Goal(new M18Plan {Focus=M18Focus.Hand, Look=M18Focus.Hand,
                Side=1, Reach=offer?.97f:.89f,Lift=offer?.17f:.06f,
                Spread=offer?.41f:-.42f,Depth=offer?.77f:-.57f,Pair=offer?.28f:touching?.96f:.76f,
                Offset=offer?.87f:.17f,Bend=offer?.08f:.19f,Incline=offer?.04f:.14f});
        }
        public void Tick(float dt)
        {
            if(body==null)return;
            dt=Mathf.Clamp(dt,.001f,.055f);
            if(!alive){
                formed=Mathf.MoveTowards(formed,0,dt*2.6f);
                view.Draw(center,rotation,size,formed,source,dt);
                if(formed<=0)body=null;
                return;
            }
            Vector3 chest=At(H.Chest), wrist=At(H.LeftHand), opposite=At(H.RightHand);
            M21Hand left=M21Hand.Read(r._animator,Vector3.zero,wrist,true);
            M21Hand right=M21Hand.Read(r._animator,Vector3.zero,opposite,false);
            palm=left.Active ? Vector3.Lerp(wrist,left.Knuckle,.84f) : wrist;
            source=palm;
            float lift=palm.y-chest.y;
            // No emission while waiting for a prediction, nor from a hanging sleeve.
            bool engaged=left.Active && lift>-.235f && palm.z<chest.z-.09f;
            grip=Mathf.MoveTowards(grip,engaged || placed ? 1:0,dt*2.55f);
            if(engaged && grip>.46f) placed=true;
            if(placed && engaged) formed=Mathf.MoveTowards(formed,1,dt*(.48f+left.Width*9));
            bool ready=present && formed>.9f;
            float handOut=Mathf.InverseLerp(.18f,.39f,palm.x-chest.x);
            extension=Mathf.SmoothDamp(extension,ready?Mathf.Min(1,.29f+handOut*.84f):0,ref extendVelocity,.48f,1.1f,dt);
            float e=Mathf.SmoothStep(0,1,extension);
            size=Mathf.Lerp(.214f,.468f,e);
            impulse*=Mathf.Exp(-(.035f+.019f*body.friction)*dt);
            spin=Mathf.Repeat(spin+impulse*dt,360);
            precess+=Mathf.Min(1,Mathf.Abs(impulse)*.006f)*dt*2.6f;
            float inclination=body.lean+Mathf.Clamp01(Mathf.Abs(impulse)/120f)*8;
            rotation=Quaternion.Euler(-9+inclination*Mathf.Sin(precess)*.74f,0,inclination*Mathf.Cos(precess))
                *Quaternion.Euler(0,spin,0);
            // The base stays over the moving palm. Orientation, scale and wrist
            // motion never move the pivot independently of one another.
            Vector3 foot=palm+new Vector3(.022f+e*.05f,.025f,-.016f-e*.075f);
            Vector3 point=foot+(rotation*Vector3.up)*(.5f*size);
            if(!placed)point=chest+new Vector3(.16f,.04f,-.36f);
            center=Vector3.SmoothDamp(center,point,ref drift,.078f,1.7f,dt);
            Vector3 rim=center+rotation*new Vector3(0,size*ringY,0);
            Vector3 axis=rotation*Vector3.up;
            Vector3 edge=Vector3.ProjectOnPlane(Vector3.left,axis).normalized;
            Vector3 tangent=Vector3.Cross(axis,edge);
            float rad=size*radius;
            if(touching){
                touchTime+=dt;
                if(touchTime>2.1f) {touching=false;Debug.Log($"[Craft] miss gap={lastGap:F3}");}
            }
            brush=Mathf.MoveTowards(brush,touching?1:0,dt*(touching?1.28f:1.55f));
            Vector3 index=right.Index;
            // Enter on the near side. Sweep the surface, using actual tip travel
            // to impart angular momentum only within its measured contact band.
            float arc=Mathf.Clamp((touchTime-.81f)*3.4f,-.78f,.91f);
            target=rim+rad*(edge*Mathf.Cos(arc)+tangent*Mathf.Sin(arc));
            if(touching && right.Active && validIndex){
                Vector3 d=index-rim;
                float axial=Vector3.Dot(d,axis);
                Vector3 flat=d-axis*axial;
                float gap=new Vector2(axial,flat.magnitude-rad).magnitude;
                lastGap=Mathf.Min(lastGap,gap);
                var relative=(index-lastIndex-(rim-lastRim))/dt;
                float speed=Vector3.Dot(relative,Vector3.Cross(axis,flat.normalized));
                if(gap<right.Width*.55f+.012f && speed>.061f && brush>.92f && Vector3.Dot(flat,edge)>0){
                    impulse=Mathf.Clamp(impulse+speed*Mathf.Rad2Deg/Mathf.Max(.032f,rad)*(1.08f+body.force*.21f),0,900);
                    touching=false;
                    Debug.Log($"[Craft] touch gap={gap:F4} tangential={speed:F3} spin={impulse:F0}");
                }
            }
            validIndex=right.Active;lastIndex=index;lastRim=rim;
            view.AngularVelocity=impulse;
            view.Draw(center,rotation,size,formed,source,dt);
            diagnostic-=dt;
            if(diagnostic<=0){
                diagnostic=.32f;
                Debug.Log($"[Craft] t={Time.realtimeSinceStartupAsDouble:F2} palm={palm-chest:F2} h={formed:F2} out={extension:F2} pos={center-chest:F2} brush={brush:F2} gap={lastGap:F3} spin={impulse:F0}");
            }
        }
        public void Constrain(PoseFrame f)
        {
            if(!alive||grip<=0||!f.HasBone(H.LeftMiddleProximal))return;
            Vector3 P(H h)=>f.WorldMatrix(h).GetColumn(3);
            var chest=P(H.Chest);
            // Limit the support correction to the currently measured arm span.
            // MotionBricks supplies approach, elbow bearing, fingers and torso.
            float e=Mathf.SmoothStep(0,1,extension);
            Vector3 support=chest+Vector3.Lerp(new Vector3(.152f,-.15f,-.327f),
                new Vector3(.437f,-.10f,-.29f),e);
            void Match(bool left,Vector3 point,float weight)
            {
                H arm=left?H.LeftUpperArm:H.RightUpperArm;
                H elbow=left?H.LeftLowerArm:H.RightLowerArm;
                H wrist=left?H.LeftHand:H.RightHand;
                H finger=left?H.LeftMiddleProximal:H.RightIndexDistal;
                if(!f.HasBone(finger))return;
                Vector3 start=P(arm),joint=P(elbow),end=P(wrist);
                var ray=P(finger)-end;
                if(!left)ray+=.55f*(P(finger)-P(H.RightIndexIntermediate));
                else ray*=.84f;
                Vector3 along=left?new Vector3(.85f,.13f,-.52f):(point-start).normalized;
                Quaternion q=Quaternion.FromToRotation(ray,along);
                if(left && f.HasBone(H.LeftLittleProximal))
                {
                    var fan=q*(P(H.LeftIndexProximal)-P(H.LeftLittleProximal));
                    var up=Vector3.Cross(along,fan);
                    if(Vector3.Dot(up,Vector3.up)<0)up=-up;
                    q=Quaternion.AngleAxis(Mathf.Clamp(Vector3.SignedAngle(up,Vector3.up,along),-60,60),along)*q;
                }
                float span=(start-joint).magnitude+(joint-end).magnitude;
                Vector3 goal=start+Vector3.ClampMagnitude(point-q*ray-start,.977f*span);
                Quaternion rotation=Quaternion.Slerp(f.WorldRotation(wrist),q*f.WorldRotation(wrist),weight);
                Vector3 pole=new Vector3(left?.42f:-.44f,-1,.15f);
                f.SolveTwoBone(arm,elbow,wrist,goal,pole,weight,rotation);
            }
            Match(true,support,.93f*Mathf.SmoothStep(0,1,grip));
            if(brush>.001f) Match(false,target,Mathf.SmoothStep(0,1,brush));
        }
        public void Dispose()=>view.Dispose();
    }
}
#endif
