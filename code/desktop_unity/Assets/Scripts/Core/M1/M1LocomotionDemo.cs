using System;
using System.Collections.Generic;
using UnityEngine;
using Shot = FuXuanPet.Core.M1.M1LocomotionSampler.Shot;

namespace FuXuanPet.Core.M1
{
    // Fixed-step support planning with a single Update owner for the visible pose.
    internal sealed class M1LocomotionDemo : IDisposable, IPoseSource
    {
        private enum Operation { Turn, Travel, Hold }
        private readonly struct Goal
        {
            public Operation Kind { get; }
            public float Value { get; }

            public Goal(Operation operation, float value)
            {
                Kind = operation;
                Value = value;
            }
        }

        private sealed class Foot
        {
            public M0.M0TwoBoneLeg Link;
            public Transform Thigh;
            public float Reach;
            public Pose Rest;
            public Pose Plant;
            public float Yaw;
        }

        private sealed class Step
        {
            public Shot Clip;
            public int Swing;
            public Vector3 FromRoot;
            public Vector3 ToRoot;
            public float FromYaw;
            public float ToYaw;
            public Pose FromFoot;
            public Pose ToFoot;
            public float Duration;
            public float Age;
            public bool ShortTravel;
            public float LoopOffset;
        }

        private readonly LocomotionProfile _profile;
        private readonly Transform _root;
        private readonly Vector3 _origin;
        private readonly Quaternion _facing;
        private readonly Vector3 _forward;
        private readonly M1LocomotionSampler _sampler;
        private readonly bool _ownsSampler;
        private readonly bool _traceDesktop;
        private bool TraceSteps => !_desktopCommand || _traceDesktop;
        private readonly Queue<Goal> _goals = new Queue<Goal>();
        private readonly Foot[] _feet = new Foot[2];
        private Vector3 _position;
        private float _yaw;
        private int _lastSwing = 1;
        private Goal? _goal;
        private Step _step;
        private Step _previousStep;
        private float _holdAge;
        private float _remaining;
        private bool _travelAnnounced;
        private bool _stopping;
        private bool _stopApplied;
        private int _travelSteps;
        private float _error;
        private int _plantCount;
        private float _presentationRemainder;
        private double _presentationTime;
        private bool _poseFrameActive;

        public bool FullBody { get; }
        private bool _desktopCommand;
        private bool _desktopStopping;
        public float DesktopFixedX => PelvisX(_step, _step?.Age ?? 0f);
        public float DesktopVisualX(float remainder) => PelvisX(_previousStep ?? _step,
            (_previousStep ?? _step)?.Age + remainder - Time.fixedDeltaTime ?? 0f);
        public bool Finished { get; private set; }
        public static Pose[] CaptureRestFeet(Transform root, Animator rig)
        {
            return new[]
            {
                RestAnkle(root, rig.GetBoneTransform(HumanBodyBones.LeftFoot)),
                RestAnkle(root, rig.GetBoneTransform(HumanBodyBones.RightFoot))
            };
        }

        private static Pose RestAnkle(Transform root, Transform ankle) =>
            new Pose(root.InverseTransformPoint(ankle.position), Quaternion.Inverse(root.rotation) * ankle.rotation);

        public M1LocomotionDemo(Transform root, Animator rig, LocomotionProfile profile, bool full,
            Vector3 localForward, Pose[] restFeet, float? desktopTravel = null,
            M1LocomotionSampler sharedSampler = null, bool traceDesktop = false)
        {
            _profile = profile;
            _root = root;
            _origin = _position = root.position;
            _facing = root.rotation;
            _forward = Vector3.ProjectOnPlane(root.TransformDirection(localForward), Vector3.up).normalized;
            FullBody = full;
            _feet[0] = Bind(rig, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg,
                HumanBodyBones.LeftFoot, restFeet[0]);
            _feet[1] = Bind(rig, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg,
                HumanBodyBones.RightFoot, restFeet[1]);
            _sampler = sharedSampler ?? new M1LocomotionSampler(rig, profile);
            _ownsSampler = sharedSampler == null;
            _traceDesktop = traceDesktop;
            if (desktopTravel.HasValue)
            {
                _desktopCommand = true;
                _goals.Enqueue(new Goal(Operation.Travel, desktopTravel.Value));
                _goals.Enqueue(new Goal(Operation.Turn, 0f));
                return;
            }
            _goals.Enqueue(new Goal(Operation.Hold, 0.55f));
            _goals.Enqueue(new Goal(Operation.Turn, -71f));
            _goals.Enqueue(new Goal(Operation.Travel, 0.15f));
            _goals.Enqueue(new Goal(Operation.Turn, 0f));
            _goals.Enqueue(new Goal(Operation.Hold, 0.42f));
            _goals.Enqueue(new Goal(Operation.Travel, -1.12f));
            _goals.Enqueue(new Goal(Operation.Turn, 0f));
            _goals.Enqueue(new Goal(Operation.Hold, 0.90f));
        }

        private Foot Bind(Animator avatar, HumanBodyBones thigh, HumanBodyBones knee, HumanBodyBones ankle,
            Pose rest)
        {
            Transform upper = avatar.GetBoneTransform(thigh);
            Transform lower = avatar.GetBoneTransform(knee);
            Transform foot = avatar.GetBoneTransform(ankle);
            return new Foot
            {
                Link = new M0.M0TwoBoneLeg(upper, lower, foot),
                Thigh = upper,
                Reach = Vector3.Distance(upper.position, lower.position) + Vector3.Distance(lower.position, foot.position),
                Rest = rest,
                Plant = new Pose(_origin + _facing * rest.position, _facing * rest.rotation)
            };
        }

        public bool RequestStop()
        {
            if (_stopping || !_goal.HasValue || _goal.Value.Kind == Operation.Hold || Finished)
                return false;

            _stopping = true;
            _goals.Clear();
            _goals.Enqueue(new Goal(Operation.Turn, 0f));
            _goals.Enqueue(new Goal(Operation.Hold, 1.10f));
            Debug.Log($"[M1.2] user interrupt phase={_step?.Clip.ToString() ?? "alignment"}");
            return true;
        }

        public void StopDesktop()
        {
            if (!_desktopCommand || Finished || _desktopStopping) return;
            _desktopStopping = true;
            _goals.Clear();
            _goals.Enqueue(new Goal(Operation.Turn, 0f));
            if (_goal.HasValue && _goal.Value.Kind == Operation.Travel)
                _stopping = true;
        }

        public void AdvanceFixed(float dt)
        {
            if (Finished) return;
            _previousStep = null;
            if (_step != null)
            {
                _step.Age += dt;
                if (_step.Age < _step.Duration) return;
                CompleteStep();
            }

            if (_goal.HasValue && _goal.Value.Kind == Operation.Hold)
            {
                _holdAge += dt;
                if (_holdAge < _goal.Value.Value) return;
                _goal = null;
            }

            // A completed goal can lead immediately to the next supported step.
            while (_step == null)
            {
                if (!_goal.HasValue)
                {
                    if (_goals.Count == 0)
                    {
                        Finished = true;
                        if (TraceSteps) Debug.Log($"[M1.2] comparison complete plants={_plantCount} supportErrorMm={_error * 1000f:F2}");
                        return;
                    }
                    _goal = _goals.Dequeue();
                    _holdAge = 0f;
                    _remaining = 0f;
                    _travelSteps = 0;
                    _travelAnnounced = false;
                    _stopApplied = false;
                    if (_goal.Value.Kind == Operation.Hold) return;
                }
                PlanGoal(_goal.Value);
            }
        }

        private void PlanGoal(Goal goal)
        {
            if (goal.Kind == Operation.Turn)
            {
                if (_stopping)
                {
                    _stopping = false;
                    _goal = null;
                    return;
                }

                if (!PlanTurn(goal.Value, true)) _goal = null;
                return;
            }

            float targetYaw = -Mathf.Sign(goal.Value) * _profile.travelFacing;
            if (!_stopping && !_travelAnnounced && PlanTurn(targetYaw, true)) return;
            Vector3 heading = Quaternion.AngleAxis(_yaw, Vector3.up) * _forward;
            if (!_travelAnnounced)
            {
                _travelAnnounced = true;
                _remaining = Mathf.Abs(goal.Value) / Mathf.Max(0.35f, Mathf.Abs(heading.x));
                if (TraceSteps) Debug.Log($"[M1.2] travel start={(_profile.shortTravelDistance >= Mathf.Abs(goal.Value) ? "short" : "long")}");
            }

            if (_stopApplied)
            {
                _stopping = false;
                _goal = null;
                return;
            }
            float stride = Mathf.Max(0.04f, _profile.strideLength * _profile.rootMotionMatch);
            bool shortMove = Mathf.Abs(goal.Value) <= _profile.shortTravelDistance;
            if (_stopping || _remaining < stride * 0.31f || (shortMove && _travelSteps > 0))
            {
                float advance = _stopping ? Mathf.Min(_remaining, stride * _profile.stopStrideFraction) : _remaining;
                StartStep(Shot.WalkStop, 1 - _lastSwing, _position + heading * advance,
                    _yaw, _profile.stopStepSeconds, Vector3.zero, false);
                _stopApplied = true;
                return;
            }

            float distance = shortMove ? Mathf.Min(_remaining * 0.76f, stride) : Mathf.Min(_remaining, stride);
            _remaining -= distance;
            Shot shot = _travelSteps++ == 0 ? Shot.WalkStart : Shot.WalkLoop;
            float duration = Mathf.Max(0.25f, distance / Mathf.Max(0.05f, _profile.walkSpeed));
            StartStep(shot, 1 - _lastSwing, _position + heading * distance, _yaw, duration,
                heading * (distance * _profile.leadFootFraction), shortMove);
        }

        private bool PlanTurn(float target, bool alignFeet)
        {
            float difference = Mathf.DeltaAngle(_yaw, target);
            int swing = 1 - _lastSwing;
            if (Mathf.Abs(difference) > _profile.turnThreshold)
            {
                float yaw = _yaw + Mathf.Clamp(difference, -_profile.turnStepAngle, _profile.turnStepAngle);
                StartStep(difference < 0f ? Shot.TurnRight : Shot.TurnLeft, swing, _position,
                    yaw, _profile.turnStepSeconds, Vector3.zero, false);
                return true;
            }

            if (!alignFeet) return false;
            for (int i = 0; i < _feet.Length; i++)
            {
                Foot foot = _feet[i];
                float rotation = Mathf.Abs(Mathf.DeltaAngle(foot.Yaw, target));
                float drift = Vector3.Distance(foot.Plant.position, AnkleAt(i, _position, target).position);
                if (rotation <= _profile.turnThreshold && drift <= _profile.strideLength * 0.42f &&
                    Mathf.Abs(difference) <= 0.3f)
                    continue;

                StartStep(Mathf.DeltaAngle(foot.Yaw, target) < 0f ? Shot.TurnRight : Shot.TurnLeft,
                    i, _position, target, _profile.turnStepSeconds, Vector3.zero, false);
                return true;
            }
            return false;
        }

        private Pose AnkleAt(int index, Vector3 center, float yaw)
        {
            Foot foot = _feet[index];
            Quaternion rotation = Quaternion.AngleAxis(yaw, Vector3.up) * _facing;
            return new Pose(center + rotation * foot.Rest.position, rotation * foot.Rest.rotation);
        }

        private void StartStep(Shot shot, int swing, Vector3 next, float yaw, float seconds, Vector3 lead, bool shortMove)
        {
            // This fixture reserves a small stage volume inside the overlay camera.
            if (!_desktopCommand)
            {
                next.x = Mathf.Clamp(next.x, _origin.x - 0.98f, _origin.x + 0.98f);
                next.z = Mathf.Clamp(next.z, _origin.z - 1.15f, _origin.z + 1.15f);
            }
            Pose landing = AnkleAt(swing, next, yaw);
            landing.position += lead;
            float fixedStep = Time.fixedDeltaTime;
            float duration = Mathf.Ceil(Mathf.Max(0.16f, seconds) / fixedStep) * fixedStep;
            _step = new Step { Clip = shot, Swing = swing, FromRoot = _position, ToRoot = next,
                FromYaw = _yaw, ToYaw = yaw, FromFoot = _feet[swing].Plant, ToFoot = landing,
                Duration = duration, ShortTravel = shortMove, LoopOffset = _travelSteps % 2 == 0 ? 0f : 0.5f };
        }

        private void CompleteStep()
        {
            Step done = _step;
            _position = done.ToRoot;
            _yaw = done.ToYaw;
            _feet[done.Swing].Plant = done.ToFoot;
            _feet[done.Swing].Yaw = done.ToYaw;
            _lastSwing = done.Swing;
            _plantCount++;
            _previousStep = done;
            _step = null;
            if (TraceSteps) Debug.Log($"[M1.2] foot planted step={done.Clip} side={(done.Swing == 0 ? "left" : "right")} yaw={_yaw:F1}");
        }

        private float PelvisX(Step step, float age)
        {
            if (step == null) return _position.x;
            float u = Mathf.Clamp01(age / step.Duration);
            return Mathf.Lerp(step.FromRoot.x, step.ToRoot.x, TravelProgress(step, u, Mathf.SmoothStep(0f, 1f, u)));
        }

        private static float TravelProgress(Step step, float u, float ease) => step.Clip == Shot.WalkLoop ? u :
            step.Clip == Shot.WalkStart && !step.ShortTravel ? u * u * (2f - u) : ease;

        public void Present(float fixedRemainder, double now, PoseFrame frame = null)
        {
            _poseFrameActive = frame != null;
            Step step = _previousStep ?? _step;
            Vector3 pelvis = _position;
            float yaw = _yaw;
            Pose left = _feet[0].Plant;
            Pose right = _feet[1].Plant;
            if (step != null)
            {
                float u = Mathf.Clamp01((step.Age - (Time.fixedDeltaTime - fixedRemainder)) / step.Duration);
                float ease = Mathf.SmoothStep(0f, 1f, u);
                float travel = TravelProgress(step, u, ease);
                pelvis = Vector3.Lerp(step.FromRoot, step.ToRoot, travel);
                yaw = Mathf.LerpAngle(step.FromYaw, step.ToYaw, ease);
                float transfer = Mathf.Sin(Mathf.PI * u);
                pelvis.y -= _profile.supportPelvisDip * transfer * transfer;
                Vector3 towardSupport = Vector3.ProjectOnPlane(_feet[1 - step.Swing].Plant.position - pelvis, Vector3.up);
                pelvis += Vector3.ClampMagnitude(towardSupport, _profile.supportSway) * transfer;
                float phase = step.Clip == Shot.WalkLoop ? step.LoopOffset + u * 0.5f : u;
                _sampler.Apply(step.Clip, phase, now, frame);
                Pose swing = new Pose(Vector3.Lerp(step.FromFoot.position, step.ToFoot.position, ease) +
                    Vector3.up * (_sampler.SwingHeight(step.Swing) * transfer * transfer),
                    Quaternion.Slerp(step.FromFoot.rotation, step.ToFoot.rotation, ease));
                if (step.Swing == 0) left = swing; else right = swing;
            }
            else
            {
                _sampler.Apply(Shot.Idle, 0f, now, frame);
            }

            if (_desktopCommand)
            {
                // Desktop X is committed separately. Rebase the pose and both supports into the local render camera.
                Vector3 shift = Vector3.ProjectOnPlane(pelvis - _origin, Vector3.up);
                pelvis -= shift;
                left.position -= shift;
                right.position -= shift;
            }

            Quaternion turn = Quaternion.AngleAxis(yaw, Vector3.up);
            // Lower the body when the placed ankles would otherwise pull either leg past its reach.
            // Both targets are continuous across a footfall, so the vertical correction stays continuous.
            Quaternion rootRotation = turn * _facing;
            float drop = frame == null
                ? Mathf.Max(ReachDrop(_feet[0], _feet[0].Thigh.position, left.position),
                    ReachDrop(_feet[1], _feet[1].Thigh.position, right.position))
                : Mathf.Max(ReachDrop(_feet[0], pelvis + turn * _root.InverseTransformPoint(_feet[0].Thigh.position), left.position),
                    ReachDrop(_feet[1], pelvis + turn * _root.InverseTransformPoint(_feet[1].Thigh.position), right.position));
            pelvis -= Vector3.up * drop;
            if (frame == null) _root.SetPositionAndRotation(pelvis, rootRotation);
            else
            {
                frame.SetRootPose(pelvis, rootRotation);
                frame.LeftFootContact = step == null || step.Swing != 0 ? 1f : 0f;
                frame.RightFootContact = step == null || step.Swing != 1 ? 1f : 0f;
            }
            Vector3 pole = turn * _forward;
            float leftError = frame == null ? _feet[0].Link.Solve(left.position, pole, 1f, left.rotation) :
                frame.SolveLeg(0, left.position, pole, 1f, left.rotation);
            float rightError = frame == null ? _feet[1].Link.Solve(right.position, pole, 1f, right.rotation) :
                frame.SolveLeg(1, right.position, pole, 1f, right.rotation);
            if (step == null || step.Swing != 0) _error = Mathf.Max(_error, leftError);
            if (step == null || step.Swing != 1) _error = Mathf.Max(_error, rightError);
        }

        public void SetPresentationTime(float fixedRemainder, double now)
        {
            _presentationRemainder = fixedRemainder;
            _presentationTime = now;
        }

        public void WritePose(PoseFrame frame) => Present(_presentationRemainder, _presentationTime, frame);

        private static float ReachDrop(Foot foot, Vector3 thighPosition, Vector3 ankle)
        {
            Vector3 offset = thighPosition - ankle;
            float reach = foot.Reach - 0.004f;
            float height = Mathf.Sqrt(Mathf.Max(0f, reach * reach - offset.x * offset.x - offset.z * offset.z));
            return Mathf.Max(0f, offset.y - height);
        }

        public void Dispose()
        {
            if (_ownsSampler) _sampler.Dispose();
            else _sampler.ResetDesktopPose(applyToVisibleRig: !_poseFrameActive);
        }
    }
}
