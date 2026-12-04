using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using FuXuanPet.Core.M1;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class DesktopSupportSurfaceTests
{
    private GameObject _rig;

    [TearDown]
    public void TearDown()
    {
        if (_rig != null) Object.DestroyImmediate(_rig);
        foreach (var item in Resources.FindObjectsOfTypeAll<GameObject>())
            if (item != null && (item.name == "Isolated desktop support surface" || item.name == "Committed palm contact probe"))
                Object.DestroyImmediate(item);
    }

    [Test]
    public void IsolatedSurfaceCalibratesPositiveAndSeparatedColliderQueries()
    {
        System.Type type = SurfaceType;
        LogAssert.Expect(LogType.Log, new Regex("\\[SupportCalibration\\].*positive=True separated=False"));
        object surface = CreateSurface(type);
        AssertCalibration(type);
        GameObject edge = Find("Isolated desktop support surface");
        GameObject probe = Find("Committed palm contact probe");
        var collider = edge.GetComponent<BoxCollider>();
        Vector3 top = edge.transform.position + Vector3.up * (collider.size.y * .5f);
        object[] overlap = { top + Vector3.up * .005f, Vector3.zero, 0f };
        Assert.That(Invoke(type, surface, "ProbeContact", overlap), Is.True);
        Assert.That(((Vector3)overlap[1]).y, Is.GreaterThan(.9f));
        Assert.That((float)overlap[2], Is.GreaterThan(0f));
        object[] gap = { top + Vector3.up * .036f, Vector3.zero, 0f };
        Assert.That(Invoke(type, surface, "ProbeContact", gap), Is.False);

        Object.DestroyImmediate(probe);
        Object.DestroyImmediate(edge);
        Assert.DoesNotThrow(() => Invoke(type, surface, "Dispose", new object[0]));
        Assert.DoesNotThrow(() => Invoke(type, surface, "Dispose", new object[0]));
    }

    [UnityTest]
    public IEnumerator CommittedPalmContactTransitionsAreReportedSeparatelyFromExpectedSupport()
    {
        _rig = Object.Instantiate(Resources.Load<GameObject>("FuXuan_Official"));
        Assert.That(_rig, Is.Not.Null);
        var animator = _rig.GetComponentInChildren<Animator>(true);
        var body = _rig.AddComponent<BodyPoseCommit>();
        body.Initialize(animator);
        System.Type type = SurfaceType;
        LogAssert.Expect(LogType.Log, new Regex("\\[SupportCalibration\\].*positive=True separated=False"));
        object surface = CreateSurface(type);
        AssertCalibration(type);

        GameObject edge = Find("Isolated desktop support surface");
        GameObject probe = Find("Committed palm contact probe");
        var edgeCollider = edge.GetComponent<BoxCollider>();
        Vector3 top = edge.transform.position + Vector3.up * (edgeCollider.size.y * .5f);
        Vector3 palm = top + Vector3.up * .005f;
        Vector3 wrist = palm + Vector3.forward * .10f;
        Transform hand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
        Transform finger = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
        body.Frame.SetWorldPose(hand, wrist, Quaternion.identity);
        body.Frame.SetWorldPose(finger, FingerPositionForPalm(wrist, palm), Quaternion.identity);

        LogAssert.Expect(LogType.Log, new Regex("\\[SupportReadback\\].*hand=0 expected=0\\.000 observed=True changed=True.*loadKnown=False"));
        Observe(type, surface, body.Frame, "test", true);
        Assert.That(HasContact(type, surface), Is.True);

        yield return new WaitForSecondsRealtime(.11f);
        Vector3 moved = palm + Vector3.right * .03f;
        body.Frame.SetWorldPose(finger, FingerPositionForPalm(wrist, moved), Quaternion.identity);
        LogAssert.Expect(LogType.Log, new Regex("\\[SupportReadback\\].*hand=0 expected=0\\.000 observed=True changed=False.*slip=[0-9.]+.*loadKnown=False"));
        Observe(type, surface, body.Frame, "test", true);

        Vector3 separated = moved + Vector3.up * .036f;
        body.Frame.SetWorldPose(finger, FingerPositionForPalm(wrist, separated), Quaternion.identity);
        LogAssert.Expect(LogType.Log, new Regex("\\[SupportReadback\\].*hand=0 expected=0\\.000 observed=False changed=True.*loadKnown=False"));
        Observe(type, surface, body.Frame, "test", false);
        Assert.That(HasContact(type, surface), Is.False);

        Object.DestroyImmediate(probe);
        Object.DestroyImmediate(edge);
        Assert.DoesNotThrow(() => Invoke(type, surface, "Dispose", new object[0]));
        Assert.DoesNotThrow(() => Invoke(type, surface, "Dispose", new object[0]));
        Assert.DoesNotThrow(() => Observe(type, surface, body.Frame, "test", false));
    }

    private static System.Type SurfaceType => typeof(Model3DRenderer).Assembly.GetType("DesktopSupportSurface");
    private static object CreateSurface(System.Type type) => System.Activator.CreateInstance(type,
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
        new object[] { new Vector3(0f, -200f, 0f), Vector3.forward, .72f }, null);
    private static void AssertCalibration(System.Type type) =>
        Assert.That(type.GetProperty("LastCalibrationPassed", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null), Is.True);
    private static bool HasContact(System.Type type, object surface) =>
        (bool)type.GetProperty("HasContact", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(surface);
    private static void Observe(System.Type type, object surface, PoseFrame frame, string intent, bool responding) =>
        Invoke(type, surface, "Observe", new object[] { frame, intent, "MotionCerebellum", "Autonomous", 3L, responding });
    private static object Invoke(System.Type type, object target, string name, object[] args) =>
        type.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).Invoke(target, args);

    private static Vector3 FingerPositionForPalm(Vector3 wrist, Vector3 palm) => wrist + (palm - wrist) / .65f;

    private static GameObject Find(string name)
    {
        foreach (var item in Resources.FindObjectsOfTypeAll<GameObject>())
            if (item != null && item.name == name) return item;
        Assert.Fail("Missing support fixture: " + name);
        return null;
    }
}
