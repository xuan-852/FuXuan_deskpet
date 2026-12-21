using System.Linq;
using FuXuanPet.Core.M0;
using FuXuanPet.Core.M2;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

public sealed class ScreenAttentionTests
{
    private ScreenPerceptionProfile _profile;
    private readonly RectInt _region = new RectInt(100, 80, 96, 64);

    [SetUp]
    public void CreateProfile() => _profile = ScriptableObject.CreateInstance<ScreenPerceptionProfile>();

    [TearDown]
    public void DestroyProfile() => Object.DestroyImmediate(_profile);

    [Test]
    public void OnlySilentCallsMayHandOffToAGestureFromNaturalStance()
    {
        var lines = new System.Collections.Generic.List<string>();
        var attention = new ScreenAttention(_profile, lines.Add, 43);
        var s = new ScreenChanges(_profile);
        s.Authorize(_region, new Vector2Int(500,400));
        s.TryBegin(out var ticket);
        s.Submit(ticket,Frame(false),1);
        s.Submit(ticket,Frame(true),1.5);
        Assert.True(s.TryConsume(1.5,out var hit));
        Assert.True(attention.Offer(hit,new StagePoint(Vector3.one,1),.8f,1.6,default,default,0));
        Assert.True(attention.Call(1.65,"test"));
        attention.Tick(1.85,.02f,default,default,9,true,true);
        Assert.IsTrue(attention.Busy);
        attention.Tick(2.05,.02f,default,default,9);
        Assert.IsTrue(attention.Busy);
        attention.Tick(2.1,.02f,default,default,64,true,true);
        Assert.IsTrue(attention.Busy);
        attention.Tick(2.15,.02f,new Vector2(16,8),default,9,true,true);
        Assert.IsTrue(attention.Busy);
        attention.Tick(2.2,.02f,default,default,9,true,true);
        Assert.IsFalse(attention.Busy);
        Assert.IsTrue(lines.Any(l=>l.Contains("listener_ready")));
        Assert.IsFalse(lines.Any(l=>l.Contains("user_facing")));
    }

    [Test]
    public void RevocationDiscardsPendingHotspotAndInFlightFrameEvenAfterReauthorization()
    {
        var changes = new ScreenChanges(_profile);
        var screen = new Vector2Int(500, 400);
        Assert.That(changes.Authorize(_region, screen), Is.True);
        Assert.That(changes.TryBegin(out var ticket), Is.True);
        Assert.That(changes.Submit(ticket, Frame(false), 1d), Is.True);
        Assert.That(changes.Submit(ticket, Frame(true), 1.5d), Is.True);

        changes.Revoke();
        Assert.That(changes.TryConsume(1.5d, out _), Is.False);
        Assert.That(changes.TryBegin(out _), Is.False);
        Assert.That(changes.Authorize(_region, screen), Is.True);
        byte[] lateFrame = Frame(true);
        Assert.That(changes.Submit(ticket, lateFrame, 1.6d), Is.False);
        Assert.That(lateFrame.All(pixel => pixel == 0), Is.True);
        Assert.That(changes.TryConsume(1.6d, out _), Is.False);
    }

    [Test]
    public void HotspotTracksActualChangeAndTtlReleasesAcceptedObservation()
    {
        var changes = new ScreenChanges(_profile);
        changes.Authorize(_region, new Vector2Int(500, 400));
        changes.TryBegin(out var ticket);
        changes.Submit(ticket, Frame(false), 1d);
        changes.Submit(ticket, Frame(true), 1.5d);
        Assert.That(changes.TryConsume(1.5d, out var hit), Is.True);
        Assert.That(hit.Pixel.x, Is.InRange(170f, 178f));
        Assert.That(hit.Pixel.y, Is.InRange(88f, 96f));

        var rows = new System.Collections.Generic.List<JObject>();
        var attention = new ScreenAttention(_profile, line => rows.Add(JObject.Parse(line)), 15);
        var point = new StagePoint(new Vector3(1f, 1f, 1f), 1);
        Assert.That(attention.Offer(hit, point, .8f, 1.6d, default, default, 0f), Is.True);
        attention.Tick(hit.ExpiresAt, .02f, default, default, 0f);
        Assert.That(attention.Target, Is.Null);
        Assert.That(attention.Busy, Is.False);
        Assert.That(rows.Last()["stage"].Value<string>(), Is.EqualTo("idle_restored"));
    }

    [Test]
    public void SameSeedReplaysUtilitySamplingAndFatigue()
    {
        var first = new ScreenAttention(_profile, _ => {}, 42);
        var repeat = new ScreenAttention(_profile, _ => {}, 42);
        var other = new ScreenAttention(_profile, _ => {}, 24);
        bool differs = false;
        for (int i = 0; i < 60; i++)
        {
            float offAxis = i % 7 / 6f;
            ObservationMode mode = first.SelectMode(.7f, offAxis);
            Assert.That(repeat.SelectMode(.7f, offAxis), Is.EqualTo(mode));
            differs |= other.SelectMode(.7f, offAxis) != mode;
        }
        Assert.That(differs, Is.True);
    }

    private byte[] Frame(bool changed)
    {
        var bgra = new byte[_region.width * _region.height * 4];
        if (changed)
            for (int y = 8; y < 16; y++)
            for (int x = 68; x < 80; x++)
            {
                int pixel = ((_region.height - 1 - y) * _region.width + x) * 4;
                bgra[pixel] = bgra[pixel + 1] = bgra[pixel + 2] = 255;
            }
        return bgra;
    }
}
