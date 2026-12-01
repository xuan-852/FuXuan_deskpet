using System;
using GrabBodySnapshot = FuXuanPet.Core.M0.BodyStateSnapshot;
using UnityEngine;

namespace FuXuanPet.Core.M1
{
    // Consumes committed body state. A grounded side pull must not play a landing.
    public sealed class DesktopLandingFeed : IM1LandingSource
    {
        private readonly M1LandingProfile _profile;
        private float _apex;
        private bool _airborne;
        public event Action<M1LandingImpact> OnLanded;
        public bool IsGrounded { get; private set; }
        public float VerticalVelocity { get; private set; }
        public float NormalizedDropHeight { get; private set; }
        public bool Landed { get; private set; }

        public DesktopLandingFeed(M1LandingProfile profile) => _profile = profile;

        public void Reset()
        {
            _apex = 0f;
            _airborne = Landed = false;
            IsGrounded = true;
            VerticalVelocity = NormalizedDropHeight = 0f;
        }

        public void Read(GrabBodySnapshot state, float incomingVelocity)
        {
            Observe(state.LeftFoot.HasContact || state.RightFoot.HasContact, state.ActiveGrab.HasValue,
                state.RootPose.position.y, state.LinearVelocity.y, incomingVelocity);
        }

        public void Observe(bool grounded, bool grabbed, float height, float velocity, float incomingVelocity)
        {
            IsGrounded = grounded;
            VerticalVelocity = velocity;
            if (!grounded)
            {
                _apex = _airborne ? Mathf.Max(_apex, height) : height;
                _airborne = true;
                NormalizedDropHeight = Mathf.Clamp01((_apex - height) / _profile.fullDrop);
                return;
            }

            if (grabbed || !_airborne || Landed) return;
            _airborne = false;
            Landed = true;
            NormalizedDropHeight = Mathf.Clamp01((_apex - height) / _profile.fullDrop);
            float speed = Mathf.Max(0f, -incomingVelocity);
            float weight = Mathf.InverseLerp(_profile.quietImpact, _profile.fullImpact, speed);
            OnLanded?.Invoke(new M1LandingImpact(weight, speed, NormalizedDropHeight));
        }
    }

    // One presentation owner for a desktop travel/turn chunk or a landing chunk.
    // The normal idle pose resumes whenever neither chunk owns the rig.
    internal sealed class DesktopActionChunks : IDisposable, IPoseSource
    {
        private readonly Animator _rig;
        private readonly M1LandingProfile _landing;
        private M1AnimationBridge _landingBridge;
        private M1LocomotionSampler _travelSampler;
        private PoseFrame _frame;
        private float _presentationRemainder;
        private double _presentationTime;
        public DesktopLandingFeed Contact { get; }
        public M1LocomotionDemo Travel { get; private set; }
        public bool LandingOwnsPose => _landingBridge != null && Contact.Landed;
        public bool LandingPlaying => _landingBridge?.IsPlaying ?? false;
        public bool HasPose => LandingOwnsPose || Travel != null;

        public DesktopActionChunks(Animator rig, M1LandingProfile landing)
        {
            _rig = rig;
            _landing = landing;
            Contact = new DesktopLandingFeed(landing);
        }

        public void BeginGrab()
        {
            EndGrab();
            Contact.Reset();
            _landingBridge = new M1AnimationBridge(_rig, Contact, _landing.landingCushionClip,
                _landing.fadeIn, _landing.fadeOut, _landing.blendCurve);
        }

        public void EndGrab()
        {
            _landingBridge?.Dispose();
            _landingBridge = null;
        }

        public void BeginTravel(Transform root, LocomotionProfile profile, Vector3 forward, Pose[] restFeet,
            float signedDistance, bool traceSteps)
        {
            EndTravel();
            _travelSampler ??= new M1LocomotionSampler(_rig, profile);
            Travel = new M1LocomotionDemo(root, _rig, profile, false, forward, restFeet, signedDistance,
                _travelSampler, traceSteps);
        }

        public void EndTravel()
        {
            Travel?.Dispose();
            Travel = null;
        }

        public void UpdatePose(float dt, float remainder, double now)
        {
            _presentationRemainder = remainder;
            _presentationTime = now;
            if (LandingOwnsPose) _landingBridge.UpdatePose(dt, restoreBodyTranslations: true);
        }

        public void BindFrame(PoseFrame frame) => _frame = frame;

        public void WritePose(PoseFrame frame)
        {
            if (frame == null) return;
            if (LandingOwnsPose) _landingBridge.WritePose(frame);
            else Travel?.Present(_presentationRemainder, _presentationTime, frame);
        }

        public void Dispose()
        {
            EndTravel();
            _travelSampler?.Dispose();
            EndGrab();
        }
    }
}
