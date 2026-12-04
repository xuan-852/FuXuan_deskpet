using System;
using UnityEngine;

/// <summary>Generates a bounded wrist path between two live targets using fitted motion statistics.</summary>
[Serializable]
public sealed class HandReachPrior
{
    [SerializeField] private int schema;
    [SerializeField] private Vector3[] coefficients;
    [SerializeField] private Vector3[] variation;

    public static HandReachPrior LoadDefault()
    {
        var asset = Resources.Load<TextAsset>("M4/HandReachPrior");
        return asset == null ? null : FromJson(asset.text);
    }

    public static HandReachPrior FromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var prior = JsonUtility.FromJson<HandReachPrior>(json);
            return prior != null && prior.schema == 1 &&
                HasFiniteCoefficients(prior.coefficients, 8) && HasFiniteCoefficients(prior.variation, 4) ? prior : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public Vector3 Evaluate(Vector3 start, Vector3 target, Vector3 outward, Vector3 forward,
        float progress, Vector2 style)
    {
        float u = Mathf.Clamp01(progress);
        Vector3 linear = Vector3.LerpUnclamped(start, target, u);
        Vector3 displacement = target - start;
        if (u <= 0f || u >= 1f || displacement.sqrMagnitude < 1e-6f) return linear;

        Vector3 front = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
        if (front.sqrMagnitude < .01f) return linear;
        Vector3 side = Vector3.Cross(Vector3.up, front);
        if (Vector3.Dot(side, outward) < 0f) side = -side;
        Vector3 direction = displacement.normalized;
        Vector3 chord = new Vector3(Vector3.Dot(direction, side), direction.y, Vector3.Dot(direction, front));
        float late = 2f * u - 1f;
        float envelope = 16f * u * u * (1f - u) * (1f - u);
        Vector3 curve = Coefficient(coefficients, 0, late) + Coefficient(coefficients, 2, late) * chord.x +
            Coefficient(coefficients, 4, late) * chord.y + Coefficient(coefficients, 6, late) * chord.z;
        curve += Coefficient(variation, 0, late) * Mathf.Clamp(style.x, -1.25f, 1.25f) +
            Coefficient(variation, 2, late) * Mathf.Clamp(style.y, -1.25f, 1.25f);
        Vector3 bend = side * curve.x + Vector3.up * curve.y + front * curve.z;
        bend = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(bend, direction), .25f);
        return linear + bend * (displacement.magnitude * envelope);
    }

    private static Vector3 Coefficient(Vector3[] values, int start, float late) => values[start] + values[start + 1] * late;

    private static bool HasFiniteCoefficients(Vector3[] values, int count)
    {
        if (values == null || values.Length != count) return false;
        foreach (Vector3 value in values)
            if (!(value.sqrMagnitude <= 16f)) return false;
        return true;
    }
}
