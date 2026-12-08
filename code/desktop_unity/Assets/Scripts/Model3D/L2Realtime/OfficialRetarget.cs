using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Poc = FuXuan.RealtimeBridgePoc;

/// <summary>Converts neutral-Plant axes and segment directions to the actual Avatar bind pose.</summary>
internal sealed class OfficialRetarget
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
    private readonly Animator _rig;
    private readonly Vector3 _feetRest;
    private Vector3 _sourceOrigin;
    private readonly float _soleLift;
    private bool _ready;
    public float VerticalOffset { get; private set; }

    public OfficialRetarget(Animator rig, string bindFile,
                            float soleLift)
    {
        _rig=rig;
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
        _feetRest=new Vector3(Ankle(HumanBodyBones.LeftFoot).y,Ankle(HumanBodyBones.RightFoot).y,0f) - Vector3.one * rig.transform.position.y;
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

    public void Apply(PoseFrame frame, Poc.SharedMemoryPoseSource source, Vector3 anchor, Quaternion heading)
    {
        source.CopyLastValidPose(_pose);
        var raw = _pose.RootWorldPosition;
        var position = new Vector3(raw.X, raw.Y, raw.Z);
        if (!_ready) _sourceOrigin = position;
        Vector3 offset = heading * (position - _sourceOrigin);
        frame.SetRootPose(anchor + offset + Vector3.up * VerticalOffset, heading);
        _world[(int)Poc.HumanBodyBones.Hips] = ToUnity(_pose.RootWorldRotation);
        foreach (var link in _links)
        {
            var delta = _world[(int)link.Parent] * ToUnity(_pose.GetRotation(link.Source));
            _world[(int)link.Source] = delta;
            if (link.Bone == null) continue;
            Quaternion desired = heading * delta * link.BindWorld;
            frame.SetRotation(link.Target, frame.GetRotation(link.Target) *
                Quaternion.Inverse(frame.WorldRotation(link.Target)) * desired);
        }
        if (!_ready)
        {
            float left = frame.WorldMatrix(HumanBodyBones.LeftFoot).GetColumn(3).y - anchor.y - _feetRest.x;
            float right = frame.WorldMatrix(HumanBodyBones.RightFoot).GetColumn(3).y - anchor.y - _feetRest.y;
            VerticalOffset = -Mathf.Min(left, right) + _soleLift;
            frame.SetRootPose(anchor + offset + Vector3.up * VerticalOffset, heading);
            _ready = true;
        }
        AddSoleTrim(frame, HumanBodyBones.LeftFoot, .00012f);
        AddSoleTrim(frame, HumanBodyBones.RightFoot, -.00005f);
        frame.LeftFootContact = _pose.LeftFootContact;
        frame.RightFootContact = _pose.RightFootContact;
    }
    private void AddSoleTrim(PoseFrame frame, HumanBodyBones side, float offset)
    {
        var bone = _rig.GetBoneTransform(side);
        var world = frame.WorldMatrix(side);
        frame.SetWorldPose(bone,(Vector3)world.GetColumn(3)+offset*Vector3.up,world.rotation);
    }

    private static Quaternion ToUnity(Poc.Quat q) => new Quaternion(q.X,q.Y,q.Z,q.W);
}
