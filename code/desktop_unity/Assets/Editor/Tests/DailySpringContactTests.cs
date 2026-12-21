using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class DailySpringContactTests
{
    [TestCase(0f)]
    [TestCase(1024f)]
    [TestCase(-10000f)]
    public void CachedColliderMatchesOriginalCapsuleProjection(float origin)
    {
        var type = typeof(FuXuanSpringBone);
        var collider = type.GetNestedType("ColliderNode", BindingFlags.NonPublic);
        var instance = Activator.CreateInstance(collider, true);
        var prepare = collider.GetMethod("PrepareSegment");
        var cached = type.GetMethod("PushPointOutOfCollider", BindingFlags.Static | BindingFlags.NonPublic);
        var original = type.GetMethod("PushPointOutOfSegment", BindingFlags.Static | BindingFlags.NonPublic);
        var random = new System.Random(120);
        float Next() => (float)random.NextDouble() * 2 - 1;
        Vector3 Offset() => new Vector3(Next(), Next(), Next());
        int hits = 0, misses = 0;
        for (int i = 0; i < 128; i++)
        {
            Vector3 a = Vector3.one * origin + Offset();
            Vector3 b = a + Offset() * (i % 3 == 0 ? 0f : .4f);
            float radius = .005f + .15f * Mathf.Abs(Next());
            collider.GetField("WorldP0").SetValue(instance, a);
            collider.GetField("WorldP1").SetValue(instance, b);
            prepare.Invoke(instance, null);
            foreach (var p in new[] { a, b, a + Vector3.up * radius, b - Vector3.right * radius,
                a + Offset(), (a + b) * .5f + Offset().normalized * radius * .9999f })
            {
                var expected = (Vector3)original.Invoke(null, new object[] { p, a, b, radius });
                var actual = (Vector3)cached.Invoke(null, new object[] { p, instance, radius });
                Assert.IsTrue(expected.Equals(actual), $"Projection mismatch at {i}, {p}");
                if (p.Equals(expected)) misses++;
                else hits++;
            }
        }
        Assert.Greater(hits, 0);
        Assert.Greater(misses, 0);
    }
}
