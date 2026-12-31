#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using UnityEngine;
using H=UnityEngine.HumanBodyBones;

public partial class Model3DRenderer
{
    // Measured from the submitted skeleton. No references to requested IK
    // targets, cached rotations or private gesture state.
    sealed class R44Hands : IDisposable
    {
        readonly StreamWriter output;
        internal R44Hands(bool integrated)
        {
            if(integrated || CeilingProbe.Mode!="C") return;
            output=new StreamWriter(Path.Combine(DataPathConfig.DataRoot,"hands44.csv"));
            output.WriteLine("frame,t,side,sx,sy,sz,ex,ey,ez,wx,wy,wz,tx,ty,tz,dx,dy,dz,nx,ny,nz,bend,index,middle,ring,pinky");
        }
        public void Dispose()=>output?.Dispose();
        internal void Record(Model3DRenderer host,int frame,float t,Vector3 offset)
        {
            if(output==null) return;
            for(int side=-1;side<=1;side+=2)
            {
                bool left=side>0;
                Vector3 At(H h)=>host.Joint38(h)+offset;
                var s=At(left?H.LeftUpperArm:H.RightUpperArm);
                var e=At(left?H.LeftLowerArm:H.RightLowerArm);
                var w=At(left?H.LeftHand:H.RightHand);
                var tip=host.Pad41(left)+offset;
                H index=left?H.LeftIndexProximal:H.RightIndexProximal;
                H middle=left?H.LeftMiddleProximal:H.RightMiddleProximal;
                H ring=left?H.LeftRingProximal:H.RightRingProximal;
                H pinky=left?H.LeftLittleProximal:H.RightLittleProximal;
                if(!host._animator.GetBoneTransform(pinky) || !host._animator.GetBoneTransform(middle)
                    || !host._animator.GetBoneTransform(ring)) continue;
                var d=(At(middle)-w).normalized;
                var normal=Vector3.Cross(d,At(index)-At(pinky)).normalized*(-side);
                float bend=Vector3.Angle(w-e,d);
                float Curl(H h)
                {
                    var end=host._animator.GetBoneTransform(h+2);
                    if(!end) return -1;
                    return Vector3.SignedAngle(d,end.position+offset-At(h),Vector3.Cross(d,normal));
                }
                output.WriteLine(FormattableString.Invariant($"{frame},{t:F4},{side},{s.x:R},{s.y:R},{s.z:R},{e.x:R},{e.y:R},{e.z:R},{w.x:R},{w.y:R},{w.z:R},{tip.x:R},{tip.y:R},{tip.z:R},{d.x:R},{d.y:R},{d.z:R},{normal.x:R},{normal.y:R},{normal.z:R},{bend:F3},{Curl(index):F3},{Curl(middle):F3},{Curl(ring):F3},{Curl(pinky):F3}"));
            }
            if(frame%24==0) output.Flush();
        }
    }
}
#endif
