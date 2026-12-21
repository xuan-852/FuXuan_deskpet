#if UNITY_EDITOR
using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

public class LifeReminderTests
{
    static readonly long Start = new DateTime(2026, 12, 21, 23, 59, 0, DateTimeKind.Utc).Ticks;
    const long Second = TimeSpan.TicksPerSecond;
    const long Minute = TimeSpan.TicksPerMinute;

    [TestCase(5)]
    [TestCase(25)]
    [TestCase(45)]
    public void FocusExpiresByUtcAcrossMidnightAndSurvivesRestart(int minutes)
    {
        var timer = new LifeReminder.Timer();
        Assert.AreEqual(-1f, timer.Fraction(Start));
        Assert.IsTrue(timer.Apply("start", Start, minutes * 60));
        long finish = Start + minutes * Minute;
        var restored = JsonUtility.FromJson<LifeReminder.Timer>(JsonUtility.ToJson(timer));
        Assert.AreEqual($"{minutes:00}:00", restored.Remaining(Start));
        Assert.AreEqual(.5f, restored.Fraction(Start + minutes * Minute / 2));
        Assert.AreEqual("00:01", restored.Remaining(finish - 1));
        Assert.IsFalse(restored.IsDue(finish - 1));
        Assert.IsTrue(restored.IsDue(finish));
        Assert.AreEqual("00:00", restored.Remaining(finish + Minute));
        Assert.AreEqual(1f, restored.Fraction(finish + Minute));
        Assert.IsTrue(restored.Apply("ack", finish + Minute));
        Assert.IsFalse(restored.Armed);
        Assert.AreEqual(-1f, restored.Fraction(finish + Minute));
    }

    [Test]
    public void AnOldReleaseCannotCancelANewlyDueTimerOrReplaceARunningOne()
    {
        var timer = new LifeReminder.Timer();
        Assert.IsTrue(timer.Apply("start", Start, 5));
        Assert.IsFalse(timer.Apply("start", Start + Second, 300));
        Assert.IsFalse(timer.Apply("extend", Start + Second));
        Assert.IsFalse(timer.Apply("ack", Start + Second));
        Assert.IsFalse(timer.Apply("cancel", Start + 5 * Second));
        Assert.IsTrue(timer.IsDue(Start + 5 * Second));
        long afterSleep = Start + TimeSpan.TicksPerDay;
        Assert.IsTrue(timer.Apply("extend", afterSleep));
        Assert.AreEqual("05:00", timer.Remaining(afterSleep));
        Assert.IsTrue(timer.Apply("cancel", afterSleep + Second));
        Assert.IsFalse(timer.IsDue(afterSleep + 10 * Minute));
    }

    [Test]
    public void InvalidDurationsAndBackwardsClockDoNotWrapOrOverwrite()
    {
        var timer = new LifeReminder.Timer();
        Assert.IsFalse(timer.Apply("start", Start, 0));
        Assert.IsFalse(timer.Apply("start", Start, 2701));
        Assert.IsFalse(timer.Apply("start", DateTime.MaxValue.Ticks, 1));
        Assert.IsTrue(timer.Apply("start", Start, 300));
        Assert.AreEqual(0, timer.Fraction(Start - Minute));
        Assert.AreEqual("05:00", timer.Remaining(Start - Minute));
        Assert.IsFalse(timer.Apply("unknown", Start));
        Assert.IsTrue(timer.Armed);
    }

    [TestCase(false, 0)]
    [TestCase(true, 0)]
    [TestCase(false, 1220)]
    [TestCase(true, 1220)]
    public void FocusStaysOnScreenBesideThePet(bool open, int left)
    {
        var pet = new Rect(left, 500, 146, 268);
        var card = LifeReminder.Place(pet, open, 1366, 768);
        Assert.That(card.xMin, Is.GreaterThanOrEqualTo(0));
        Assert.That(card.yMin, Is.GreaterThanOrEqualTo(0));
        Assert.That(card.xMax, Is.LessThanOrEqualTo(1366));
        Assert.That(card.yMax, Is.LessThanOrEqualTo(768));
        Assert.IsFalse(pet.Overlaps(card));
    }

    [Test]
    public void ACharacterPassingUnderAParkedPointerNeverRevealsTheTag()
    {
        var hover = new LifeReminder.HoverIntent();
        var point = new Vector2(460, 680);
        Assert.IsFalse(hover.Observe(point, 0, false));
        for (int i = 1; i <= 30; ++i)
            Assert.IsFalse(hover.Observe(point, .1f * i, i >= 12));
        Assert.IsFalse(hover.Observe(point + Vector2.one, 3.1f, true));
        Assert.IsFalse(hover.Observe(point, 3.4f, true));
        Assert.IsFalse(hover.Observe(point, 3.7f, true));
    }

    [Test]
    public void PassingAcrossHerDoesNotRevealButSettlingOnHerRevealsOnce()
    {
        var hover = new LifeReminder.HoverIntent();
        for (int i = 0; i <= 10; ++i)
            Assert.IsFalse(hover.Observe(new Vector2(10 * i, 80), .1f * i, true));
        var end = new Vector2(100, 80);
        Assert.IsFalse(hover.Observe(end, 1.3f, true));
        Assert.IsTrue(hover.Observe(end, 1.6f, true));
        Assert.IsFalse(hover.Observe(end, 1.7f, true));
        Assert.IsFalse(hover.Observe(end + Vector2.right * 8, 1.8f, true));
        Assert.IsFalse(hover.Observe(end, 1.9f, false));
        Assert.IsFalse(hover.Observe(end, 2.2f, true));
        Assert.IsFalse(hover.Observe(end, 2.5f, true));
    }

    [Test]
    public void InterruptedSamplingCannotCompleteAHover()
    {
        var hover = new LifeReminder.HoverIntent();
        Assert.IsFalse(hover.Observe(Vector2.zero, 0, false));
        Assert.IsFalse(hover.Observe(new Vector2(50, 85), .1f, true));
        Assert.IsFalse(hover.Observe(new Vector2(50, 85), 2, true));
    }

    [Test]
    public void ClosingADueTagKeepsItAvailableWithoutAcknowledgingOrRestarting()
    {
        var timer = new LifeReminder.Timer();
        Assert.IsTrue(timer.Apply("start", Start, 5));
        timer.Dismiss(Start);
        Assert.IsFalse(timer.Dismissed);
        timer.Dismiss(Start + 6 * Second);
        Assert.IsTrue(timer.Dismissed);
        timer = JsonUtility.FromJson<LifeReminder.Timer>(JsonUtility.ToJson(timer));
        Assert.IsTrue(timer.Dismissed);
        Assert.IsTrue(timer.IsDue(Start + Minute));
        Assert.IsFalse(timer.Apply("start", Start + Minute, 60));
        Assert.IsTrue(timer.Apply("extend", Start + Minute));
        Assert.IsFalse(timer.Dismissed);
        Assert.AreEqual("05:00", timer.Remaining(Start + Minute));
        timer.Dismiss(Start + 6 * Minute);
        Assert.IsTrue(timer.Apply("ack", Start + 6 * Minute));
        Assert.IsFalse(timer.Armed);
        Assert.IsFalse(timer.Dismissed);
    }

    [Test]
    public void OnlyCompletedMinutesBelongToTheLocalDayOfTheDeadline()
    {
        var t = new LifeReminder.Timer();
        long start = new DateTime(2026,12,20,23,59,0,DateTimeKind.Local).ToUniversalTime().Ticks;
        long end = start + 5*Minute;
        Assert.True(t.Apply("start",start,300));
        Assert.Zero(t.Today(end-1));
        t.Dismiss(end);
        Assert.AreEqual(5,t.Today(end));
        Assert.True(t.Apply("extend",end));
        Assert.False(t.Dismissed);
        Assert.AreEqual(5,t.Today(end));
        t = JsonUtility.FromJson<LifeReminder.Timer>(JsonUtility.ToJson(t));
        Assert.AreEqual(10,t.Today(end+5*Minute));
        Assert.True(t.Apply("ack",end+5*Minute));
        Assert.False(t.Apply("ack",end+5*Minute));
        Assert.True(t.Apply("start",end+6*Minute,2700));
        Assert.True(t.Apply("cancel",end+10*Minute));
        Assert.AreEqual(10,t.Today(end+11*Minute));
        Assert.Zero(t.Today(end+TimeSpan.TicksPerDay));
        Assert.True(t.Apply("start",end+12*Minute,300));
        Assert.True(t.Apply("ack",end+TimeSpan.TicksPerDay));
        Assert.Zero(t.Today(end+TimeSpan.TicksPerDay));
    }

    [Test]
    public void InvisiblePixelsAndReleasedWindowsDoNotOwnAnInputOrGazeTarget()
    {
        var tag = new Rect(180, 120, 110, 36);
        var moved = new Rect(188, 120, 110, 36);
        Assert.IsFalse(LifeReminder.Hit(tag, tag.position + Vector2.one, 18, 255));
        Assert.IsFalse(LifeReminder.Hit(tag, tag.center, 18, 0));
        Assert.IsTrue(LifeReminder.Hit(tag, tag.center, 18, 255));
        Assert.AreEqual(tag, LifeReminder.VerifiedBounds(moved, tag, true));
        Assert.AreEqual(default(Rect), LifeReminder.VerifiedBounds(tag, tag, false));
        Assert.AreEqual(default(Rect), LifeReminder.VerifiedBounds(tag, default, true));
        Assert.AreEqual(default(Rect), LifeReminder.VerifiedBounds(new Rect(0, 0, 254, 146), tag, true));
    }

    [TestCase(1366, 768, 96, 1f)]
    [TestCase(2560, 1440, 144, 1.25f)]
    [TestCase(3840, 2160, 192, 1.5f)]
    public void OpeningKeepsTheSameSideAndPhysicalPointerUnderThePanel(int width, int height, int dpi, float scale)
    {
        Assert.AreEqual(scale, LifeReminder.DisplayScale(width, height, dpi));
        foreach (int x in new[] { 0, width - 162 })
        {
            var pet = new Rect(x, height - 286, 162, 286);
            var tag = LifeReminder.Place(pet, false, width, height, scale);
            var panel = LifeReminder.Place(pet, true, width, height, scale);
            Assert.IsTrue(panel.Contains(tag.center));
            Assert.IsFalse(panel.Overlaps(pet));
            Assert.IsTrue(LifeReminder.Hit(panel, tag.center, 17 * scale, 255));
            Assert.IsFalse(LifeReminder.Hit(tag, tag.position + Vector2.one, 18 * scale, 255));
        }
    }

    [Test]
    public void DisplayChoicesNeverAcknowledgeOrResetTheClock()
    {
        long now = System.DateTime.UtcNow.Ticks;
        var a = new LifeReminder.Timer();
        Assert.True(a.Apply("start",now,300));
        Assert.True(a.Apply("roam",now));
        long end = a.dueUtc;
        Assert.True(a.Apply("light",end));
        Assert.True(a.IsDue(end));
        var b = JsonUtility.FromJson<LifeReminder.Timer>(JsonUtility.ToJson(a));
        Assert.True(b.stayNearby && b.hideLight && b.IsDue(end));
        Assert.True(b.Apply("ack",end));
        Assert.False(b.Armed);
        Assert.True(b.stayNearby && b.hideLight);
        Assert.True(b.Apply("light",end));
        Assert.False(b.hideLight);
        Assert.True(b.stayNearby);
    }

    [Test]
    public void DailyAccountCannotUseLegacyOrPreviewSiblings()
    {
        var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData);
        string profile = DailyMotion.ChooseProfile(home, @"C:\previous-profile");
        Assert.AreEqual(Path.Combine(home, "FuXuan", "DailyData"),profile);
        Assert.Throws<InvalidDataException>(() => DailyMotion.ChooseProfile(home, @"E:\FuXuanLab\scratch\..\previous"));
    }

}
#endif
