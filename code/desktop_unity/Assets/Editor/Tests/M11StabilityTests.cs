using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class M11StabilityTests
{
    GameObject root;
    Transform tip;
    FuXuanSpringBone solver;

    [SetUp]
    public void CreatePendulum()
    {
        root = new GameObject("Impulse test");
        Transform strand = new GameObject("馬尾_test").transform;
        strand.SetParent(root.transform, false);
        strand.localPosition = Vector3.up;
        tip = new GameObject("tip").transform;
        tip.SetParent(strand, false);
        tip.localPosition = Vector3.down * .05f;
        solver = root.AddComponent<FuXuanSpringBone>();
        solver.windStrength = 0;
        solver.substeps = 1;
        solver.Initialize(root);
        solver.Step(1f / 120f);
    }

    [TearDown]
    public void DestroyPendulum() => Object.DestroyImmediate(root);

    [Test]
    public void LengthProjectionDoesNotInjectRadialVelocity()
    {
        tip.parent.position += Vector3.up * .01f;
        solver.Step(1f / 120f);
        var nodes = (IList)typeof(FuXuanSpringBone).GetField("_nodes",
            BindingFlags.Instance | BindingFlags.NonPublic).GetValue(solver);
        var node = nodes[0];
        var v = (Vector3)node.GetType().GetField("VelocityWorld").GetValue(node);
        Assert.That(v.magnitude, Is.LessThan(1e-5f));
        Assert.That(Vector3.Distance(tip.position, tip.parent.position), Is.EqualTo(.05f).Within(1e-6f));
    }

    [TestCase(-1f)]
    [TestCase(1f)]
    public void SmallTangentialImpulseMovesTipWithoutDeadZone(float sign)
    {
        solver.AddExternalImpulse(Vector3.right * (sign * .0005f));
        solver.Step(1f / 120f);
        Assert.Greater(sign * tip.position.x, 1e-8f);
        Assert.Less(Mathf.Abs(tip.position.x), 1e-5f);
    }

    [Test]
    public void EqualPanelContactsDoNotChangeSideOnAMicronOfMotion()
    {
        var fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var panels = (IList)typeof(FuXuanSpringBone).GetField("_skirtSegments", fields).GetValue(solver);
        var type = panels.GetType().GetGenericArguments()[0];
        foreach (Vector3 offset in new[] { Vector3.left, Vector3.right })
        {
            object panel = System.Activator.CreateInstance(type, true);
            Vector3 start = offset * .02f;
            type.GetField("Radius").SetValue(panel, .04f);
            type.GetField("AnchorWorld").SetValue(panel, start);
            type.GetField("CurTipWorld").SetValue(panel, start + Vector3.down);
            panels.Add(panel);
        }
        var separate = typeof(FuXuanSpringBone).GetMethod("SkirtSeparation", fields);
        Vector3 Offset(float x) => (Vector3)separate.Invoke(solver,
            new object[] { new Vector3(x, -.5f, .015f), .04f });
        Vector3 a = Offset(-1e-6f), b = Offset(1e-6f);
        Assert.Less((a - b).magnitude, 1e-5f);
        Assert.Greater(a.z, .005f, "Contact must still push the sleeve away.");
    }
}
