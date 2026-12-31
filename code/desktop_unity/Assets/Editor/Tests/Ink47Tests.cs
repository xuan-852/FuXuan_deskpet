#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using FuXuanPet.Soul;
using UnityEngine;

public sealed class Ink47Tests
{
    // The provider returns the same assembly-private R41Bloom as the older studies.
    static readonly Type Ink = typeof(R41Notice).Assembly.GetType("R41Bloom", true);
    const BindingFlags Factory = BindingFlags.Static | BindingFlags.NonPublic;
    static IDisposable Load(string key) =>
        (IDisposable)Ink.GetMethod("Star47", Factory).Invoke(null, new object[] { key });

    static IDisposable Decode(byte[] bytes) =>
        (IDisposable)Ink.GetMethod("Decode47", Factory).Invoke(null, new object[] { "unseen", bytes });

    static Vector3[] Points(IDisposable ink) => (Vector3[])Ink.GetProperty("Points").GetValue(ink);

    static void CheckSites(IDisposable ink, int n)
    {
        Assert.NotNull(ink);
        var points = Points(ink);
        Assert.AreEqual(n, points.Length);
        var details = (Vector3[])Ink.GetProperty("Details").GetValue(ink);
        Assert.AreEqual(10, details.Distinct().Count());
        Assert.True(details.All(point => Array.IndexOf(points, point) >= 0));
        Assert.True(points.All(p => p.magnitude <= .96f));
        Assert.Greater(points.Max(p => p.z) - points.Min(p => p.z), .1f);
        var art = new R40Orbit(points, Vector3.zero, false);
        Assert.AreEqual(n, art.Total);
        Assert.Zero(art.Count);
        art.Observe(1, Vector3.zero, Vector3.zero, false, false, .02f, Vector3.zero, .5f);
        Assert.Zero(art.Count, "No mark without an authorised pose receipt");
    }

    [TestCase("butterfly")]
    [TestCase("koi")]
    [TestCase("feather")]
    public void CatalogueTargetsAreRepeatableAndFitTheOriginalBrush(string key)
    {
        using var first = Load(key);
        using var second = Load(key);
        CheckSites(first, 800);
        CollectionAssert.AreEqual(Points(first), Points(second));
        Assert.AreNotSame(Points(first), Points(second));
    }

    static byte[] Unseen(Func<int, Vector3, Vector3> adjust = null, bool reverse = false)
    {
        // A coloured ring with three folds, independent of all bundled images.
        using var buffer = new MemoryStream();
        using var w = new BinaryWriter(buffer);
        w.Write(new byte[] { 70, 88, 73, 52, 55, 1, 48, 0 });
        for (int i = 0; i < 48; ++i)
        {
            int site = reverse ? 47 - i : i;
            float angle = site * Mathf.PI / 24;
            var p = new Vector3(22000 * Mathf.Cos(angle), 22000 * Mathf.Sin(angle), 3800 * Mathf.Cos(3 * angle));
            if (adjust != null) p = adjust(site, p);
            w.Write((short)p.x);
            w.Write((short)p.y);
            w.Write((short)p.z);
            w.Write(new byte[] { (byte)(180+i), 120, 255, 210, 1 });
        }
        return buffer.ToArray();
    }

    [Test]
    public void NewGeometryRequiresNoCatalogueEntryAndKeepsTheExistingFireflyField()
    {
        using var ink = Decode(Unseen());
        CheckSites(ink, 48);
        var field = Ink.GetField("field", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(ink);
        Assert.NotNull(field);
        var type = field.GetType();
        Assert.IsNull(type.GetField("log", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(field));
        var lights = (R43Flight.Light[])type.GetField("Lights").GetValue(field);
        Assert.AreEqual(96, lights.Length);
        var lit = new bool[48];
        lit[12] = true;
        var centre = new Vector3(1, 0, 0);
        Ink.GetMethod("AfterPose", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(ink,
            new object[] { 1, 0f, .02f, true, true, false, false, -1, 0, Vector3.zero,
                centre, .15f, Quaternion.identity, lit });
        Assert.AreEqual(2, lights.Count(l => l.Position != Vector3.zero),
            "Only the marked point and its companion should receive positions");
    }

    [Test]
    public void UnknownKeysAndUnsafeOrMalformedVolumesAreRejected()
    {
        Assert.IsNull(Load("../other"));
        Assert.IsNull(Decode(null));
        Assert.IsNull(Decode(new byte[8]));
        var good = Unseen();
        Assert.IsNull(Decode(good.Take(good.Length - 1).ToArray()));
        Assert.IsNull(Decode(good.Concat(new byte[] { 0 }).ToArray()));
        foreach (var change in new[] { (5, 2), (7, 255), (17, 0), (18, 2), (9, 127) })
        {
            var bad = (byte[])good.Clone();
            bad[change.Item1] = (byte)change.Item2;
            Assert.IsNull(Decode(bad));
        }
        for (int offset = 8; offset < good.Length; offset += 11) Array.Clear(good, offset, 6);
        Assert.IsNull(Decode(good), "An empty extent has no usable feature set");
    }

    static Delegate Gallery(Func<byte[]> read = null) => (Delegate)Ink.GetMethod("GalleryFactory47", Factory)
        .Invoke(null, new object[] { read ?? new Func<byte[]>(() => null) });

    static void Prepare(Delegate gallery, int seed, long ticket, float energy = .5f,
        float interest = .5f, float room = .5f, string theme = null)
    {
        var grant = new Activity47Choice { Active = true, Ticket = ticket, Engagement = interest };
        var state = new Activity47State { Interest = interest, Energy = energy };
        Ink.GetMethod("Prepare47", Factory).Invoke(null,
            new object[] { gallery, seed, grant, state, room, theme });
    }

    static void Conclude(Delegate gallery, IDisposable ink, bool success) =>
        Ink.GetMethod("Conclude47", Factory).Invoke(null,
            new object[] { gallery, ink, success ? 1f : .2f, success, !success });

    static string Key(IDisposable ink) => (string)Ink.GetProperty("StarKey47",
        BindingFlags.Instance | BindingFlags.NonPublic).GetValue(ink);

    [Test]
    public void GalleryReplaysTheSameGrantsAndDoesNotConsultLocalInputWhilePreparing()
    {
        int reads = 0;
        var first = Gallery(() => { ++reads; return null; });
        var second = Gallery();
        string previous = null;
        for (int i = 1; i <= 7; ++i)
        {
            Prepare(first, 715, i);
            Prepare(second, 715, i);
            Assert.AreEqual(i - 1, reads);
            using var a = (IDisposable)first.DynamicInvoke();
            using var b = (IDisposable)second.DynamicInvoke();
            Assert.AreEqual(i, reads);
            Assert.AreEqual(Key(a), Key(b));
            Assert.AreNotEqual(previous, Key(a));
            previous = Key(a);
            Conclude(first, a, i % 2 == 0);
            Conclude(first, a, i % 2 != 0); // A duplicate terminal receipt must be ignored.
            Conclude(second, a, false); // A stale or other resident's receipt also has no effect.
            Conclude(second, b, i % 2 == 0);
        }
    }

    [Test]
    public void ARecolouredImportDoesNotEvadeRecencyAndAnAcceptedTopicCanBeRecalled()
    {
        var packet = Unseen();
        var gallery = Gallery(() => packet);
        Prepare(gallery, 311, 1);
        using var imported = (IDisposable)gallery.DynamicInvoke();
        Assert.AreEqual("local", Key(imported));
        Conclude(gallery, imported, true);
        packet[14] ^= 127; // RGB only; the same set of positions.
        Prepare(gallery, 311, 2);
        using var later = (IDisposable)gallery.DynamicInvoke();
        Assert.AreNotEqual("local", Key(later));
        Prepare(gallery, 311, 3, theme: "lotus");
        using var flower = (IDisposable)gallery.DynamicInvoke();
        Assert.AreEqual("lotus", Key(flower));
        Prepare(gallery, 311, 4, theme: "local");
        using var recalled = (IDisposable)gallery.DynamicInvoke();
        Assert.AreEqual("local", Key(recalled));
    }

    // Compare the exact same geometry and grant with and without the local
    // label. The winner alone doesn't establish whether a first-use bonus fired.
    static float LocalBonus(Delegate gallery, byte[] packet)
    {
        var parse = Ink.GetMethod("Parse47", Factory);
        var owner = gallery.Target;
        var score = owner.GetType().GetMethod("Score", BindingFlags.Instance | BindingFlags.NonPublic);
        float Value(string key)
        {
            var design = parse.Invoke(null, new object[] { key, packet });
            Assert.NotNull(design);
            return (float)score.Invoke(owner, new[] { design });
        }
        return Value("local") - Value("control");
    }

    [Test]
    public void ReorderedAndLightlyResampledImportDoesNotRenewFirstUse()
    {
        var packet = Unseen();
        var gallery = Gallery(() => packet);
        Prepare(gallery, 311, 1);
        using var original = (IDisposable)gallery.DynamicInvoke();
        Assert.AreEqual("local", Key(original));
        Conclude(gallery, original, true);
        // Resample across grid boundaries, change point order and reassign hues.
        packet = Unseen((i, p) => p + new Vector3((i % 3 - 1) * 18, i % 2 == 0 ? 15 : -15,
            (i % 5 - 2) * 9), reverse: true);
        Prepare(gallery, 311, 2);
        Assert.That(LocalBonus(gallery, packet), Is.EqualTo(0f).Within(.0001f));
        using var next = (IDisposable)gallery.DynamicInvoke();
        Assert.AreNotEqual("local", Key(next));
        Conclude(gallery, next, true);

        // After the original leaves the five-item recent list, the still
        // installed local motif must not be treated as a fresh import either.
        for (int n = 3; n <= 8; ++n)
        {
            string topic = n % 2 == 0 ? "koi" : "feather";
            Prepare(gallery, 311, n, theme: topic);
            using var chosen = (IDisposable)gallery.DynamicInvoke();
            Assert.AreEqual(topic, Key(chosen));
            Conclude(gallery, chosen, true);
        }
        Prepare(gallery, 311, 9);
        Assert.That(LocalBonus(gallery, packet), Is.EqualTo(0f).Within(.0001f));
    }

    [TestCase("mirror")]
    [TestCase("near-mirror")]
    [TestCase("scale")]
    [TestCase("folds")]
    [TestCase("detail")]
    public void DifferentImportGetsItsOwnOpportunity(string change)
    {
        var packet = change == "near-mirror" ? Unseen((i,p) => p + Vector3.up * 42) : Unseen();
        var gallery = Gallery(() => packet);
        Prepare(gallery, 311, 1);
        using var original = (IDisposable)gallery.DynamicInvoke();
        Assert.AreEqual("local", Key(original));
        Conclude(gallery, original, true);
        packet = Unseen((i, p) => change switch {
            "mirror" => new Vector3(-p.x, p.y, p.z),
            "near-mirror" => new Vector3(p.x, -p.y - 42, p.z),
            "scale" => p * .80f,
            "folds" => new Vector3(p.x, p.y, 3800 * Mathf.Cos(5 * i * Mathf.PI / 24)),
            "detail" => i == 4 ? p + Vector3.forward * 3700 : p,
            _ => throw new ArgumentException(nameof(change))
        });
        Prepare(gallery, 311, 2);
        Assert.That(LocalBonus(gallery, packet), Is.EqualTo(1.35f).Within(.0001f));
        using var next = (IDisposable)gallery.DynamicInvoke();
        Assert.AreEqual("local", Key(next));
    }

    [Test]
    public void OpportunityAndEffortChangeTheFirstWorkWithoutChangingTheGrant()
    {
        var low = Gallery();
        var high = Gallery();
        Prepare(low, 21, 9, 0, 0, 0);
        Prepare(high, 21, 9, 1, 1, 1);
        using var spare = (IDisposable)low.DynamicInvoke();
        using var rich = (IDisposable)high.DynamicInvoke();
        Assert.AreNotEqual(Key(spare), Key(rich));
    }

    [Test]
    public void ActualOutcomeChangesAffinityForRelatedGeometry()
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var gallery = Gallery();
        Prepare(gallery, 242, 1, theme: "feather");
        using var prior = (IDisposable)gallery.DynamicInvoke();
        Assert.AreEqual("feather", Key(prior));
        object owner = gallery.Target;
        var designs = (Array)owner.GetType().GetField("catalogue", instance).GetValue(owner);
        var related = designs.Cast<object>().First(d =>
            (string)d.GetType().GetField("Key", instance).GetValue(d) == "koi");
        float Score() => (float)owner.GetType().GetMethod("Score", instance).Invoke(owner, new[] { related });
        float before = Score();
        Conclude(gallery, prior, true);
        float after = Score();
        Assert.Greater(after, before);
        Conclude(gallery, prior, false);
        Assert.AreEqual(after, Score());
    }
}
#endif
