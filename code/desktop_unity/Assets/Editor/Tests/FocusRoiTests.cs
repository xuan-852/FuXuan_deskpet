using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FuXuanPet.Core.Perception;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

public sealed class FocusRoiTests
{
    private static readonly DesktopRect Region = new DesktopRect(1, 2, 500, 500);
    private static readonly IntPtr Foreground = new IntPtr(42);

    [Test]
    public void AuthorizationIsExplicitAndConsumedAtMostOnce()
    {
        var grant = new FocusRoiAuthorization();
        Assert.That(grant.Authorize(Region, Foreground, 1, false, false), Is.Null);
        var ticket = grant.Authorize(Region, Foreground, 1, true, false);
        Assert.That(grant.Complete(ticket, "early", 1, false), Is.False);
        Assert.That(grant.TryTake(ticket, 1, false), Is.True);
        Assert.That(grant.TryTake(ticket, 1, false), Is.False);
        Assert.That(grant.Complete(ticket, "  local\r\n line\u202e  ", 2, false), Is.True);
        Assert.That(grant.Complete(ticket, "twice", 2, false), Is.False);
        Assert.That(grant.ReadSummary(Foreground, 3, false), Is.EqualTo("local line"));
        Assert.That(grant.ReadSummary(Foreground, 22.1, false), Is.Null);
    }

    [Test]
    public void RevocationDropsInFlightThenNewGrantCannotBeOverwrittenByOldCompletion()
    {
        var grant = new FocusRoiAuthorization();
        var first = grant.Authorize(Region, Foreground, 0, true, false);
        Assert.That(grant.TryTake(first, .1, false), Is.True);
        using var release = new ManualResetEventSlim(false);
        var completion = Task.Run(() =>
        {
            if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            return grant.Complete(first, "discard", .8, false);
        });
        try
        {
            grant.Revoke();
            Assert.That(grant.IsInFlight(first, .4, false), Is.False);
            var second = grant.Authorize(Region, Foreground, .5, true, false);
            Assert.That(grant.TryTake(second, .6, false), Is.True);
            Assert.That(grant.Complete(second, "current", .7, false), Is.True);
        }
        finally { release.Set(); }
        Assert.That(completion.GetAwaiter().GetResult(), Is.False);
        Assert.That(grant.ReadSummary(Foreground, 1, false), Is.EqualTo("current"));
        grant.Revoke();
        Assert.That(grant.ReadSummary(Foreground, 1, false), Is.Null);
    }

    [Test]
    public void PrivacyAndWindowChangesClearBothPendingAndPublishedContent()
    {
        var grant = new FocusRoiAuthorization();
        Assert.That(grant.Authorize(Region, Foreground, 0, true, true), Is.Null);
        var ticket = grant.Authorize(Region, Foreground, 0, true, false);
        Assert.That(grant.TryTake(ticket, 0, true), Is.False);
        Assert.That(grant.TryTake(ticket, 0, false), Is.False);
        ticket = grant.Authorize(Region, Foreground, 1, true, false);
        Assert.That(grant.TryTake(ticket, 1, false), Is.True);
        Assert.That(grant.Complete(ticket, "protected", 2, true), Is.False);
        ticket = grant.Authorize(Region, Foreground, 3, true, false);
        Assert.That(grant.TryTake(ticket, 3, false), Is.True);
        Assert.That(grant.Complete(ticket, "exposed", 4, false), Is.True);
        Assert.That(grant.ReadSummary(new IntPtr(9), 4, false), Is.Null);
        Assert.That(grant.ReadSummary(Foreground, 4, false), Is.Null);
    }

    [Test]
    public void RoiIsClampedToTheSelectedPhysicalDisplayAndExpiredGrantCannotStart()
    {
        var monitor = new DesktopRect(-2600, 20, 0, 1800);
        Assert.That(FocusRoiAuthorization.Around(-3, 22, monitor), Is.EqualTo(new DesktopRect(-512, 20, 0, 532)));
        Assert.That(FocusRoiAuthorization.Around(200, 22, monitor).Valid, Is.False);
        var gate = new FocusRoiAuthorization();
        Assert.That(gate.Authorize(new DesktopRect(0, 0, 513, 512), Foreground, 0, true, false), Is.Null);
        var ticket = gate.Authorize(Region, Foreground, 0, true, false);
        Assert.That(gate.TryTake(ticket, 12.1, false), Is.False);
    }

    [Test]
    public void TextIsBoundedInMemoryAndWireAndNeverSerializedUnderPrivacy()
    {
        var geometry = new DesktopGeometry(new DesktopRect(-3120, -1360, 2000, 1900), 1920, 1080);
        var windows = Enumerable.Repeat(new VisibleDesktopWindow(new DesktopRect(-1300, -110, 1910, 1200), geometry), 5).ToArray();
        var app = new ForegroundApp("editor", new string('汉', 96));
        var text = string.Concat(Enumerable.Repeat("符玄😀 \n", 250));
        var snapshot = new WorldStateSnapshot(DateTime.UtcNow, false, ApertureMode.Curious, app, windows,
            new DesktopRect(0, 1528, 2560, 1600), default, null, geometry, false, focusRoiSummary: text);
        string wire = snapshot.Serialize();
        Assert.That(snapshot.FocusRoiSummary.Length, Is.LessThanOrEqualTo(300));
        Assert.That(Encoding.UTF8.GetByteCount(wire), Is.LessThanOrEqualTo(500));
        Assert.That(JObject.Parse(wire).Value<string>("focusRoiSummary"), Does.StartWith("符玄"));
        Assert.That(JObject.Parse(snapshot.WithoutFocusSummary().Serialize())["focusRoiSummary"].Type, Is.EqualTo(JTokenType.Null));
        var protectedSnapshot = new WorldStateSnapshot(DateTime.UtcNow, true, ApertureMode.Curious, app, windows,
            default, default, null, geometry, false, focusRoiSummary: text);
        Assert.That(protectedSnapshot.FocusRoiSummary, Is.Null);
        Assert.That(JObject.Parse(protectedSnapshot.Serialize())["focusRoiSummary"], Is.Null);
    }
}
