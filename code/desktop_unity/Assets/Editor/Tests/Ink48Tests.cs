#if UNITY_EDITOR
using System;
using System.Linq;
using System.Reflection;
using FuXuanPet.Soul;
using NUnit.Framework;
using UnityEngine;

public sealed class Ink48Tests
{
    static readonly Type Ink = typeof(R41Notice).Assembly.GetType("R41Bloom", true);
    const BindingFlags Factory = BindingFlags.Static | BindingFlags.NonPublic;
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;

    static Delegate Gallery(string version = "48") =>
        (Delegate)Ink.GetMethod("GalleryFactory" + version, Factory)
            .Invoke(null, new object[] { new Func<byte[]>(() => null) });

    static IDisposable Start(Delegate gallery, int ticket, string topic = null)
    {
        var grant = new Activity47Choice { Active = true, Ticket = ticket, Engagement = .6f };
        var state = new Activity47State { Interest = .62f, Energy = .65f };
        Ink.GetMethod("Prepare47", Factory).Invoke(null,
            new object[] { gallery, 517, grant, state, .82f, topic });
        return (IDisposable)gallery.DynamicInvoke();
    }

    static string Key(IDisposable ink) => (string)Ink.GetProperty("StarKey47", Instance).GetValue(ink);
    static Vector3[] ArrayOf(IDisposable ink, string property) =>
        (Vector3[])Ink.GetProperty(property).GetValue(ink);

    [TestCase("48", false)]
    [TestCase("52", true)]
    public void GalleryKeepsGrantAndOutcomeWhenInertiaChanges(string version, bool inertial)
    {
        var factory = Gallery(version);
        using var requested = Start(factory, 1, "koi");
        Assert.AreEqual("koi", Key(requested));
        Assert.AreEqual(inertial, Ink.GetProperty("Inertial52", Instance).GetValue(requested));
        var owner = Ink.GetField("gallery47", Instance);
        Assert.AreSame(factory.Target, owner.GetValue(requested));
        Ink.GetMethod("Conclude47", Factory).Invoke(null, new object[] { factory, requested, 1f, true, false });
        Assert.IsNull(owner.GetValue(requested));
    }

    [Test]
    public void DebutIsPerGalleryThenOrdinarySelectionAndAcceptedThemesStillWork()
    {
        var gallery = Gallery();
        using var first = Start(gallery, 1);
        Assert.AreEqual("orrery", Key(first));
        Ink.GetMethod("Conclude47", Factory).Invoke(null, new object[] { gallery, first, 1f, true, false });
        using var second = Start(gallery, 2);
        Assert.AreNotEqual("orrery", Key(second));
        using var recall = Start(gallery, 3, "orrery");
        Assert.AreEqual("orrery", Key(recall));
        using var fresh = Start(Gallery(), 9);
        Assert.AreEqual("orrery", Key(fresh));
        CollectionAssert.AreEqual(ArrayOf(first, "Points"), ArrayOf(fresh, "Points"));
        Assert.AreNotSame(ArrayOf(first, "Points"), ArrayOf(fresh, "Points"));
        using var requested = Start(Gallery(), 1, "koi");
        Assert.AreEqual("koi", Key(requested));
        using var old = Start(Gallery("47"), 1, "orrery");
        Assert.AreNotEqual("orrery", Key(old));
    }

    [Test]
    public void TiltedBandsAndOffAxisHandlesFitTheOrdinaryBrush()
    {
        using var ink = Start(Gallery(), 1);
        var points = ArrayOf(ink, "Points");
        var features = ArrayOf(ink, "Details");
        Assert.That(points.Length, Is.InRange(300, 900));
        Assert.True(points.All(p => p.magnitude <= .96f));
        Assert.AreEqual(10, features.Distinct().Count());
        Assert.True(features.All(p => p.magnitude > .45f && points.Contains(p)));
        Assert.Greater(features.Max(p => p.z) - features.Min(p => p.z), .95f);

        var art = new R40Orbit(points, Vector3.zero, false);
        var support = .14f * Vector3.down;
        art.Observe(0, Vector3.zero, support, false, true, .02f, Vector3.zero, .5f);
        Assert.Zero(art.Count);
        // Ideal post-commit samples, not a test of the avatar's IK.
        for (int i = 1; i <= points.Length + 1 && art.State == R40Orbit.Task.Gather; ++i)
            art.Observe(i, art.Goal, support, true, true, .02f, Vector3.zero, .5f);
        Assert.AreEqual(points.Length, art.Count);
        Assert.AreEqual(R40Orbit.Task.Approach, art.State);
    }

    [Test]
    public void StarStaysRegisteredWhileItsDustCanBePushedOffByContact()
    {
        using var ink = Start(Gallery(), 1);
        var points = ArrayOf(ink, "Points");
        var anchor = ArrayOf(ink, "Details")[0];
        var site = Array.IndexOf(points, anchor);
        var lit = new bool[points.Length];
        lit[site] = true;
        var centre = Vector3.right;
        var rotation = Quaternion.Euler(15, 26, -32);
        var target = centre + .43f * (rotation * anchor);
        var field = Ink.GetField("field", Instance).GetValue(ink);
        var lights = (R43Flight.Light[])field.GetType().GetField("Lights").GetValue(field);
        var pose = Ink.GetMethod("AfterPose", Instance);
        void Receive(int frame, Vector3 tip) => pose.Invoke(ink, new object[]
        {
            frame, frame * .02f, .02f, true, true, true, true, 0, 1, tip, centre, .43f, rotation, lit
        });
        Receive(1, target);
        Receive(2, target);
        Assert.Zero(lights[2 * site + 1].Freedom);
        Receive(3, target + .017f * Vector3.up);
        Assert.AreEqual(2, lights.Count(l => l.Position != Vector3.zero));
        Assert.Less(Vector3.Distance(target, lights[2 * site].Position), .00001f);
        Assert.Greater(lights[2 * site + 1].Freedom, 0f);
    }
}
#endif
