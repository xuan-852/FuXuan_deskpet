#if UNITY_EDITOR
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using H = UnityEngine.HumanBodyBones;

public sealed class PalmCradleTests
{
    [Test]
    public void LeftPalmFacesUpWhenIndexIsOutsideAndFingersPointForward()
    {
        Vector3 ray = .068f * Vector3.back;
        Vector3 fan = .046f * Vector3.right;
        Assert.IsTrue(PalmCradle.TryLeftNormal(ray, fan, out var normal));
        Assert.That(Vector3.Dot(normal, Vector3.up), Is.GreaterThan(.9999f));
        Assert.That(Vector3.Dot(Vector3.Cross(ray, fan).normalized, normal), Is.LessThan(-.9999f));
        Assert.IsTrue(PalmCradle.TryLeftNormal(ray, -fan, out var flipped));
        Assert.That(Vector3.Dot(flipped, Vector3.up), Is.LessThan(-.9999f));
    }

    [Test]
    public void RejectsIncompleteAndCollapsedLandmarks()
    {
        Vector3 ray = .068f * Vector3.back;
        Assert.IsFalse(PalmCradle.TryLeftNormal(ray, Vector3.zero, out _));
        Assert.IsFalse(PalmCradle.TryLeftNormal(ray, ray * .8f, out _));
        Assert.IsFalse(PalmCradle.TryLeftNormal(.001f * Vector3.down, ray, out _));
        Assert.IsFalse(PalmCradle.TryLeftNormal(ray, Vector3.right * float.NaN, out _));
        Assert.IsFalse(PalmCradle.TrySolve(new PoseFrame(), ray, ray, ray, .95f, 1f));
    }

    [Test]
    public void SideFollowsShouldersAndRejectsCrossBodyTargets()
    {
        Vector3 left = Vector3.back;
        Assert.IsTrue(PalmCradle.OnLeft(left, left, left, left, 1f));
        Assert.IsFalse(PalmCradle.OnLeft(left, -left, left, left, 1f));
        Assert.IsFalse(PalmCradle.OnLeft(left, left, -left, left, 1f));
        Assert.IsFalse(PalmCradle.OnLeft(left, left, left, -left, 1f));
        Assert.IsFalse(PalmCradle.OnLeft(Vector3.zero, left, left, left, 1f));
    }

    [Test]
    public void RollIsWeightedAtTheForearmAndDoesNotChaseAHiddenCenter()
    {
        var ray = Vector3.back;
        var normal = Vector3.left;
        Assert.IsTrue(PalmCradle.TryRoll(ray, normal, Vector3.up, .95f, 1f, out var arm, out var wrist));
        Assert.AreEqual(68.4f, arm, .001f);
        Assert.AreEqual(17.1f, wrist, .001f);
        var target = new Vector3(.1f, .02f, 0f);
        Assert.IsTrue(PalmCradle.TryRoll(ray, normal, target, .95f, 0f, out var a, out var w));
        Assert.AreEqual(arm + wrist, a + w, .001f);
        Assert.IsTrue(PalmCradle.TryRoll(ray, normal, target, .95f, 1f, out a, out w));
        Assert.That(a + w - arm - wrist, Is.InRange(0.1f, 12f));
        Assert.IsTrue(PalmCradle.TryRoll(ray, normal, -target, .95f, 1f, out a, out w));
        Assert.AreEqual(arm + wrist, a + w, .001f);
        Assert.IsFalse(PalmCradle.TryRoll(ray, normal, target, 0f, 1f, out _, out _));
        Assert.IsFalse(PalmCradle.TryRoll(ray, normal, target, float.NaN, 1f, out _, out _));
    }

    [Test]
    public void NoSignJumpWhenPalmFacesDownAndNoRollOnVerticalAxis()
    {
        Vector3 d = .001f * Vector3.right;
        Assert.IsTrue(PalmCradle.TryRoll(Vector3.back, Vector3.down + d, Vector3.up, 1f, 1f,
            out var a, out var w));
        Assert.IsTrue(PalmCradle.TryRoll(Vector3.back, Vector3.down - d, Vector3.up, 1f, 1f,
            out var b, out var x));
        Assert.AreEqual(a + w, b + x, .01f);
        Assert.That(a, Is.InRange(0f, 88f));
        Assert.That(w, Is.InRange(0f, 22f));
        Assert.IsTrue(PalmCradle.TryRoll(Vector3.down, Vector3.left, Vector3.up, 1f, 1f, out a, out w));
        Assert.AreEqual(0f, a + w);
    }

    [Test]
    public void SyntheticArmKeepsPalmPointAndHeadAndRespectsWithdrawal()
    {
        // 空白变换只提供父子关系。位置和旋转只写入测试 PoseFrame。
        var root = new GameObject("PalmCradleTest");
        try
        {
            var f = new PoseFrame();
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(PoseFrame).GetField("_root", flags).SetValue(f, root.transform);
            var bones = (Transform[])typeof(PoseFrame).GetField("_bones", flags).GetValue(f);
            void Joint(H id, Transform parent, Vector3 position)
            {
                var t = new GameObject("joint").transform;
                t.SetParent(parent, false);
                bones[(int)id] = t;
                f.SetWorldPose(t, position, Quaternion.identity);
            }

            var joint = new Vector3(.19f, -.08f, -.12f);
            var wrist = joint + .2f * Vector3.back;
            var middle = wrist + .068f * Vector3.back;
            var palm = Vector3.Lerp(wrist, middle, .84f);
            Joint(H.Chest, root.transform, Vector3.zero);
            Joint(H.Head, root.transform, .32f * Vector3.up);
            Joint(H.RightUpperArm, root.transform, new Vector3(-.13f, .1f, 0f));
            Joint(H.LeftUpperArm, root.transform, new Vector3(.13f, .1f, 0f));
            Joint(H.LeftLowerArm, bones[(int)H.LeftUpperArm], joint);
            Joint(H.LeftHand, bones[(int)H.LeftLowerArm], wrist);
            var hand = bones[(int)H.LeftHand];
            Joint(H.LeftMiddleProximal, hand, middle);
            Joint(H.LeftIndexProximal, hand, middle + .024f * Vector3.up);
            Joint(H.LeftLittleProximal, hand, middle - .024f * Vector3.up);

            Vector3 P(H id) => f.WorldMatrix(id).GetColumn(3);
            Vector3 direction = (Vector3.back + .05f * Vector3.right).normalized;
            Vector3 center = palm + .2f * Vector3.up;
            Assert.IsTrue(PalmCradle.TrySolve(f, palm, direction, center, .95f, 1f));
            Vector3 end = P(H.LeftHand);
            Vector3 ray = P(H.LeftMiddleProximal) - end;
            Vector3 fan = P(H.LeftIndexProximal) - P(H.LeftLittleProximal);
            Assert.IsTrue(PalmCradle.TryLeftNormal(ray, fan, out var inward));
            Assert.That(inward.y, Is.GreaterThan(.95f));
            Assert.That(Vector3.Distance(end + ray * .84f, palm), Is.LessThan(.001f));
            Assert.AreEqual(Quaternion.identity, f.GetRotation(H.Head));
            Assert.AreEqual(Quaternion.identity, f.GetRotation(H.Chest));

            Quaternion visible = f.GetRotation(H.LeftHand);
            Assert.IsFalse(PalmCradle.TrySolve(f, palm, direction, center, 0f, 1f));
            Assert.IsFalse(PalmCradle.TrySolve(f, palm, direction, -center, .95f, 1f));
            f.SetHandSupport(true, new PoseFrame.HandSupport(end, palm, Vector3.up, 1f));
            Assert.IsFalse(PalmCradle.TrySolve(f, palm, direction, center, .95f, 1f));
            Assert.AreEqual(visible, f.GetRotation(H.LeftHand));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }
}
#endif
