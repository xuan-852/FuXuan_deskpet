using System;
using UnityEngine;

namespace FuXuanPet.Core.M1
{
    public readonly struct M1LandingImpact
    {
        public float ImpactIntensity { get; }
        public float ImpactSpeed { get; }
        public float NormalizedDropHeight { get; }

        public M1LandingImpact(float impactIntensity, float impactSpeed, float normalizedDropHeight)
        {
            ImpactIntensity = impactIntensity;
            ImpactSpeed = impactSpeed;
            NormalizedDropHeight = normalizedDropHeight;
        }
    }

    public interface IM1LandingSource
    {
        event Action<M1LandingImpact> OnLanded;
        bool IsGrounded { get; }
        float VerticalVelocity { get; }
        float NormalizedDropHeight { get; }
    }

    // Attach to the physics body's contact collider; presentation only listens to published state.
    public sealed class M1LandingContactSource : MonoBehaviour, IM1LandingSource
    {
        private Rigidbody _body;
        private Collider _support;
        private float _quietImpact;
        private float _fullImpact;
        private float _fullDrop;
        private float _incomingVelocity;
        private float _apex;
        private bool _wasAirborne;

        public event Action<M1LandingImpact> OnLanded;
        public bool IsGrounded { get; private set; }
        public float VerticalVelocity => _body != null ? _body.velocity.y : 0f;
        public float NormalizedDropHeight { get; private set; }

        public void Bind(Rigidbody body, Collider support, float quietImpact = 0.65f,
            float fullImpact = 3.45f, float fullDrop = 0.68f)
        {
            _body = body;
            _support = support;
            _quietImpact = Mathf.Max(0f, quietImpact);
            _fullImpact = Mathf.Max(_quietImpact + 0.01f, fullImpact);
            _fullDrop = Mathf.Max(0.01f, fullDrop);
            _apex = _body.position.y;
            _wasAirborne = false;
            IsGrounded = false;
            NormalizedDropHeight = 0f;
        }

        private void FixedUpdate()
        {
            if (_body == null)
                return;
            _incomingVelocity = Mathf.Min(0f, _body.velocity.y + Physics.gravity.y * Time.fixedDeltaTime);
            if (_wasAirborne)
            {
                _apex = Mathf.Max(_apex, _body.position.y);
                NormalizedDropHeight = Mathf.Clamp01((_apex - _body.position.y) / _fullDrop);
            }
        }

        private void OnCollisionEnter(Collision collision) => ReadSupport(collision);
        private void OnCollisionStay(Collision collision) => ReadSupport(collision);

        private void OnCollisionExit(Collision collision)
        {
            if (collision.collider != _support || !IsGrounded)
                return;
            IsGrounded = false;
            _wasAirborne = true;
            _apex = _body.position.y;
            NormalizedDropHeight = 0f;
        }

        private void ReadSupport(Collision collision)
        {
            if (collision.collider != _support)
                return;
            for (int i = 0; i < collision.contactCount; i++)
            {
                if (collision.GetContact(i).normal.y < 0.55f)
                    continue;
                IsGrounded = true;
                if (!_wasAirborne)
                    return;

                _wasAirborne = false;
                NormalizedDropHeight = Mathf.Clamp01((_apex - _body.position.y) / _fullDrop);
                float speed = Mathf.Max(-_incomingVelocity, -collision.relativeVelocity.y);
                OnLanded?.Invoke(new M1LandingImpact(
                    Mathf.InverseLerp(_quietImpact, _fullImpact, speed), speed, NormalizedDropHeight));
                return;
            }
        }
    }
}
