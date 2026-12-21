﻿#if UNITY_EDITOR || FX_DAILY
using UnityEngine;

namespace FuXuanPet.Core.M4
{
    // Continuous, zero-allocation carry-over of prior body orientation and intent
    // across attention shifts, plus short-term surprise dwell on observation mismatch.
    public sealed class AttentionCarry
    {
        const float MaxRetainedYawDeg = 45f;
        const float FacingDeadzoneDeg = 2f;
        const float YawSaturationScaleDeg = 50f;

        const float InvestmentWeight = 0.62f;
        const float HandLoadWeight = 0.52f;
        const float OverlapPenalty = 0.14f;

        const float BaseRetentionDecayRate = 0.20f;
        const float EngagementRetentionDecayRate = 0.55f;
        const float BaseYawDecayRate = 0.28f;
        const float EngagementYawDecayRate = 0.72f;
        const float DiscrepancyBreakRate = 0.90f;

        const float SurpriseRiseRate = 12f;
        const float SurpriseDecayRate = 0.65f;
        const float EngagementSurpriseDecayRate = 0.35f;

        const float MaxStepSeconds = 120f;
        const float WeightStopEpsilon = 1e-4f;
        const float YawStopEpsilonDeg = 0.01f;

        float _yawAnchor;
        float _yawCarry;
        float _retention;
        float _surprise;

        public float Yaw => _yawAnchor * _yawCarry;
        public float Retention => _retention;
        public float Surprise => _surprise;

        public void Capture(float facingDegrees, float handLoad, float investment)
        {
            float load = Sanitize01(handLoad);
            float invest = Sanitize01(investment);
            float carry = Mathf.Clamp01(InvestmentWeight * invest + HandLoadWeight * load - OverlapPenalty * invest * load);
            if (carry < WeightStopEpsilon)
            {
                _yawAnchor = 0f;
                _yawCarry = 0f;
                _retention = 0f;
                return;
            }

            _retention = carry;
            _yawAnchor = ComputeYawAnchor(NormalizeSignedDegrees(facingDegrees));
            _yawCarry = _yawAnchor != 0f ? carry : 0f;
        }

        public void Step(float dt, float engagement, float discrepancy)
        {
            if (float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f) return;

            float stepDt = Mathf.Min(dt, MaxStepSeconds);
            float engage = Sanitize01(engagement);
            float disc = Sanitize01(discrepancy);

            if (_retention > 0f)
            {
                float retentionRate = BaseRetentionDecayRate + EngagementRetentionDecayRate * engage + DiscrepancyBreakRate * disc;
                _retention *= Mathf.Exp(-retentionRate * stepDt);
                if (_retention < WeightStopEpsilon) _retention = 0f;
            }

            if (_yawCarry > 0f)
            {
                float yawRate = BaseYawDecayRate + EngagementYawDecayRate * engage + DiscrepancyBreakRate * disc;
                _yawCarry = Mathf.Min(_retention, _yawCarry * Mathf.Exp(-yawRate * stepDt));
                if (_yawCarry < WeightStopEpsilon || Mathf.Abs(_yawAnchor * _yawCarry) < YawStopEpsilonDeg)
                {
                    _yawCarry = 0f;
                    _yawAnchor = 0f;
                }
            }
            else if (_yawAnchor != 0f)
            {
                _yawAnchor = 0f;
            }

            if (disc > _surprise)
            {
                _surprise = disc - (disc - _surprise) * Mathf.Exp(-SurpriseRiseRate * stepDt);
            }
            else if (_surprise > disc)
            {
                float surpriseDecay = SurpriseDecayRate + EngagementSurpriseDecayRate * engage;
                _surprise = disc + (_surprise - disc) * Mathf.Exp(-surpriseDecay * stepDt);
            }

            if (_surprise < WeightStopEpsilon) _surprise = 0f;
            else if (_surprise > 1f) _surprise = 1f;
        }

        public void Clear()
        {
            _yawAnchor = 0f;
            _yawCarry = 0f;
            _retention = 0f;
            _surprise = 0f;
        }

        static float ComputeYawAnchor(float signedFacingDeg)
        {
            float absFacing = Mathf.Abs(signedFacingDeg);
            if (absFacing <= FacingDeadzoneDeg) return 0f;

            float saturated = MaxRetainedYawDeg * (1f - Mathf.Exp(-(absFacing - FacingDeadzoneDeg) / YawSaturationScaleDeg));
            float magnitude = Mathf.Min(absFacing, saturated);
            return Mathf.Sign(signedFacingDeg) * magnitude;
        }

        static float NormalizeSignedDegrees(float degrees)
        {
            if (float.IsNaN(degrees) || float.IsInfinity(degrees)) return 0f;
            if (degrees >= -180f && degrees <= 180f) return degrees;

            float wrapped = Mathf.Repeat(degrees + 180f, 360f) - 180f;
            return wrapped == -180f && degrees > 0f ? 180f : wrapped;
        }

        static float Sanitize01(float value) =>
            float.IsNaN(value) || float.IsInfinity(value) ? 0f : Mathf.Clamp01(value);
    }
}
#endif
