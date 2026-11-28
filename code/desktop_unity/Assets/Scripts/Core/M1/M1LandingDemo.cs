using System;
using UnityEngine;

namespace FuXuanPet.Core.M1
{
    // A repeatable, test-only lift/drop using the normal FixedUpdate/PhysX clock.
    public sealed class M1LandingDemo : MonoBehaviour
    {
        private const float SoleHeight = 0.06f;
        private const float LiftTime = 0.86f;
        private const float HoldTime = 0.40f;
        private static readonly float[] Heights = { 0.17f, 0.68f };

        private Rigidbody _body;
        private Collider _floor;
        private PhysicMaterial _material;
        private M1LandingContactSource _contact;
        private int _cycle;
        private float _stageTime;
        private bool _lifting;
        private bool _waitingForContact;
        private bool _wasDropped;
        private bool _finished;

        public IM1LandingSource Contact => _contact;
        public float VisualHeight => _body != null ? Mathf.Max(0f, transform.position.y - SoleHeight) : 0f;
        public bool Finished => _finished;

        public static M1LandingDemo Create()
        {
            var origin = new Vector3(360f, 0f, 0f);
            var floor = new GameObject("M1 landing floor");
            floor.transform.position = origin - Vector3.up * 0.10f;
            var floorBox = floor.AddComponent<BoxCollider>();
            floorBox.size = new Vector3(3f, 0.20f, 3f);

            var proxy = new GameObject("M1 landing physics body");
            proxy.transform.position = origin + Vector3.up * SoleHeight;
            var shape = proxy.AddComponent<BoxCollider>();
            shape.size = new Vector3(0.29f, SoleHeight * 2f, 0.22f);
            var body = proxy.AddComponent<Rigidbody>();
            body.mass = 45f;
            body.constraints = RigidbodyConstraints.FreezeRotation | RigidbodyConstraints.FreezePositionX |
                RigidbodyConstraints.FreezePositionZ;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            var surface = new PhysicMaterial("M1 landing floor") { bounciness = 0f, bounceCombine = PhysicMaterialCombine.Minimum };
            shape.sharedMaterial = floorBox.sharedMaterial = surface;
            var demo = proxy.AddComponent<M1LandingDemo>();
            var contact = proxy.AddComponent<M1LandingContactSource>();
            contact.Bind(body, floorBox);
            demo._body = body;
            demo._floor = floorBox;
            demo._material = surface;
            demo._contact = contact;
            demo._contact.OnLanded += demo.Landed;
            return demo;
        }

        private void FixedUpdate()
        {
            if (_body == null || _finished || _waitingForContact)
                return;

            _stageTime += Time.fixedDeltaTime;
            if (!_lifting)
            {
                if (_stageTime < (_wasDropped ? 1.28f : 0.55f) || !_contact.IsGrounded)
                    return;
                if (_cycle == Heights.Length)
                {
                    _finished = true;
                    return;
                }
                _stageTime = 0f;
                _lifting = true;
            }

            if (_stageTime >= LiftTime + HoldTime)
            {
                _lifting = false;
                _waitingForContact = true;
                Debug.Log($"[M1Landing] released height={_body.position.y - SoleHeight:F3}m");
                return;
            }

            float apex = SoleHeight + Heights[_cycle];
            float target = Mathf.Lerp(SoleHeight, apex, Mathf.SmoothStep(0f, 1f, _stageTime / LiftTime));
            float acceleration = Mathf.Clamp((target - _body.position.y) * 135f - _body.velocity.y * 22f, -25f, 30f);
            _body.AddForce(Vector3.up * (acceleration - Physics.gravity.y), ForceMode.Acceleration);
        }

        private void Landed(M1LandingImpact impact)
        {
            if (!_waitingForContact)
                return;
            _waitingForContact = false;
            _wasDropped = true;
            _stageTime = 0f;
            _cycle++;
            Debug.Log($"[M1Landing] contact={_cycle} speed={impact.ImpactSpeed:F2}m/s intensity={impact.ImpactIntensity:F3} drop={impact.NormalizedDropHeight:F3}");
        }

        private void OnDestroy()
        {
            if (_contact != null) _contact.OnLanded -= Landed;
            if (_floor != null) Destroy(_floor.gameObject);
            if (_material != null) Destroy(_material);
        }
    }
}
