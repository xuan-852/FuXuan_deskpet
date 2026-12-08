using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Poc = FuXuan.RealtimeBridgePoc;

/// <summary>Converts neutral-Plant axes and segment directions to the actual Avatar bind pose.</summary>
internal sealed class OfficialRetarget : IPoseSource
{
    private struct Link
    {
        public Poc.HumanBodyBones Source, Parent;
        public Transform Bone;
        public HumanBodyBones Target;
        public Quaternion BindWorld;
    }

    [Serializable] private sealed class Ray { public string bone; public Vector3 direction; }
    [Serializable] private sealed class Bind { public Ray[] rays; }
    private readonly List<Link> _links = new List<Link>(24);
    private readonly Poc.PoseFrame _pose = new Poc.PoseFrame();
    private readonly Quaternion[] _world = new Quaternion[Poc.PoseFrame.BoneCount];
    private readonly Poc.SharedMemoryPoseSource _source;
    private readonly Animator _rig;
    private readonly Vector3 _feetRest;
    private Vector3 _sourceOrigin;
    private readonly float _floor;
    private readonly float _soleLift;
    private bool _ready;
    public float VerticalOffset { get; private set; }

    public OfficialRetarget(Animator rig, Poc.SharedMemoryPoseSource source, string bindFile,
                            float floor, float soleLift = 0f)
    {
        _source=source;
        _rig=rig;
        _floor=floor;
        _soleLift=soleLift;
        var bind=JsonUtility.FromJson<Bind>(File.ReadAllText(bindFile));
        var rays=new Dictionary<string,Vector3>();
        foreach(var ray in bind.rays) rays.Add(ray.bone,ray.direction);
        var common = new (string bone,string parent,string child)[] {
            ("Spine","Hips",null),("Chest","Spine",null),("UpperChest","Chest",null),
            ("Neck","UpperChest",null),("Head","Neck",null),
        };
        foreach(var link in common) Add(link.bone,link.parent,link.child,rays);
        foreach(var s in new[]{"Left","Right"})
        {
            Add(s+"Shoulder","UpperChest",null,rays);
            Add(s+"UpperArm",s+"Shoulder",s+"LowerArm",rays);
            Add(s+"LowerArm",s+"UpperArm",s+"Hand",rays);
            Add(s+"Hand",s+"LowerArm",null,rays);
            Add(s+"UpperLeg","Hips",s+"LowerLeg",rays);
            Add(s+"LowerLeg",s+"UpperLeg",s+"Foot",rays);
            Add(s+"Foot",s+"LowerLeg",s+"Toes",rays);
            Add(s+"Toes",s+"Foot",null,rays);
        }
        _feetRest=new Vector3(Ankle(HumanBodyBones.LeftFoot).y,Ankle(HumanBodyBones.RightFoot).y,0f);
    }

    private Vector3 Ankle(HumanBodyBones id) => _rig.GetBoneTransform(id).position;

    private void Add(string bone,string parent,string child,Dictionary<string,Vector3> rays)
    {
        var target=(HumanBodyBones)Enum.Parse(typeof(HumanBodyBones),bone);
        var mapped=_rig.GetBoneTransform(target);
        var next=child==null ? null : _rig.GetBoneTransform((HumanBodyBones)Enum.Parse(typeof(HumanBodyBones),child));
        var inv=Quaternion.Inverse(_rig.transform.rotation);
        rays.TryGetValue(bone,out var sourceDirection);
        var bindWorld = mapped==null ? Quaternion.identity : inv*mapped.rotation;
        if (mapped!=null && next!=null && sourceDirection.sqrMagnitude>0f)
            bindWorld = Quaternion.FromToRotation(inv*(next.position-mapped.position),sourceDirection)*bindWorld;
        _links.Add(new Link{
            Source=(Poc.HumanBodyBones)Enum.Parse(typeof(Poc.HumanBodyBones),bone),
            Parent=(Poc.HumanBodyBones)Enum.Parse(typeof(Poc.HumanBodyBones),parent),
            Target=target,Bone=mapped,BindWorld=bindWorld,
        });
    }

    public void WritePose(PoseFrame frame)
    {
        _source.WritePose(_pose);
        if (!_pose.HasRootPose) return;
        var raw=_pose.RootWorldPosition;
        var sourcePosition=new Vector3(raw.X,raw.Y,raw.Z);
        var root=ToUnity(_pose.RootWorldRotation);
        if (!_ready) _sourceOrigin=sourcePosition;
        Vector3 p=sourcePosition-_sourceOrigin;
        p.y+=VerticalOffset;
        frame.SetRootPose(p,root);
        _world[(int)Poc.HumanBodyBones.Hips]=root;
        foreach (var link in _links)
        {
            var delta=_world[(int)link.Parent]*ToUnity(_pose.GetRotation(link.Source));
            _world[(int)link.Source]=delta;
            if (link.Bone==null) continue;
            var desired=delta*link.BindWorld;
            var currentWorld=frame.WorldRotation(link.Target);
            frame.SetRotation(link.Target,frame.GetRotation(link.Target)*Quaternion.Inverse(currentWorld)*desired);
        }
        // Set one translation anchor when the first fully-live pose arrives.
        // The render plane stays fixed and all subsequent root motion comes from physics.
        if (!_ready && _source.State==Poc.BridgeConsumerState.Live)
        {
            float left=frame.WorldMatrix(HumanBodyBones.LeftFoot).GetColumn(3).y-_feetRest.x;
            float right=frame.WorldMatrix(HumanBodyBones.RightFoot).GetColumn(3).y-_feetRest.y;
            VerticalOffset=_floor-Mathf.Min(left,right)+_soleLift;
            p.y+=VerticalOffset;
            frame.SetRootPose(p,root);
            _ready=true;
        }
        if (_soleLift != 0f)
        {
            AddSoleTrim(frame,HumanBodyBones.LeftFoot,.00012f);
            AddSoleTrim(frame,HumanBodyBones.RightFoot,-.00005f);
        }
        frame.LeftFootContact=_pose.LeftFootContact;
        frame.RightFootContact=_pose.RightFootContact;
    }

    private void AddSoleTrim(PoseFrame frame, HumanBodyBones side, float offset)
    {
        var bone = _rig.GetBoneTransform(side);
        var world = frame.WorldMatrix(side);
        frame.SetWorldPose(bone,(Vector3)world.GetColumn(3)+offset*Vector3.up,world.rotation);
    }

    private static Quaternion ToUnity(Poc.Quat q) => new Quaternion(q.X,q.Y,q.Z,q.W);
}
