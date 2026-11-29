using FuXuanPet.Core.M1;
using NUnit.Framework;
using UnityEngine;

public sealed class MicroLifeTests
{
    private MicroLifeProfile _profile;

    [SetUp]
    public void CreateProfile() => _profile = ScriptableObject.CreateInstance<MicroLifeProfile>();

    [TearDown]
    public void DestroyProfile() => Object.DestroyImmediate(_profile);

    [Test]
    public void SeedReplaysBlinkBreathSwayAndEyes()
    {
        var first = new MicroLifeSignals(_profile, 19585);
        var replay = new MicroLifeSignals(_profile, 19585);
        var other = new MicroLifeSignals(_profile, 31667);
        bool differentBreath = false;
        for (int i = 0; i < 3600; i++)
        {
            MicroLifeOccupancy state = i >= 250 && i < 500
                ? MicroLifeOccupancy.Gaze | MicroLifeOccupancy.Body : MicroLifeOccupancy.Free;
            first.Advance(1f / 60f, state);
            replay.Advance(1f / 60f, state);
            other.Advance(1f / 60f, state);
            Assert.That(first.Blink, Is.EqualTo(replay.Blink));
            Assert.That(first.Breath, Is.EqualTo(replay.Breath));
            Assert.That(first.Sway, Is.EqualTo(replay.Sway));
            Assert.That(first.EyeOffset, Is.EqualTo(replay.EyeOffset));
            differentBreath |= Mathf.Abs(first.Breath - other.Breath) > 0.001f;
        }

        Assert.That(first.BlinkCount, Is.GreaterThan(4));
        Assert.That(first.DoubleBlinkCount, Is.EqualTo(replay.DoubleBlinkCount));
        Assert.That(differentBreath, Is.True);
    }

    [Test]
    public void GazeAndBodyYieldIndependentlyAndFadeBackIn()
    {
        var signals = new MicroLifeSignals(_profile, 19585);
        signals.Advance(1f, MicroLifeOccupancy.Free);
        signals.Advance(_profile.fadeOutSeconds / 2f, MicroLifeOccupancy.Gaze);
        Assert.That(signals.EyeWeight, Is.InRange(0.1f, 0.9f));
        Assert.That(signals.SwayWeight, Is.EqualTo(1f));

        signals.Advance(_profile.fadeOutSeconds, MicroLifeOccupancy.Gaze | MicroLifeOccupancy.Body);
        Assert.That(signals.EyeWeight, Is.Zero);
        Assert.That(signals.EyeOffset, Is.EqualTo(Vector2.zero));
        Assert.That(signals.SwayWeight, Is.Zero);
        Assert.That(signals.BreathWeight, Is.EqualTo(1f));

        signals.Advance(_profile.fadeInSeconds / 2f, MicroLifeOccupancy.Body | MicroLifeOccupancy.Vigorous);
        Assert.That(signals.EyeWeight, Is.InRange(0.1f, 0.9f));
        Assert.That(signals.SwayWeight, Is.Zero);
        Assert.That(signals.BreathWeight, Is.LessThan(1f));
        signals.Advance(_profile.fadeInSeconds, MicroLifeOccupancy.Free);
        Assert.That(signals.EyeWeight, Is.EqualTo(1f));
        Assert.That(signals.SwayWeight, Is.EqualTo(1f));
        Assert.That(signals.BreathWeight, Is.EqualTo(1f));
    }

    [Test]
    public void BlinkRunsDuringVigorousMovementAndCompletesPairedBlink()
    {
        _profile.blinkIntervalSeconds = new Vector2(0.35f, 0.35f);
        _profile.doubleBlinkProbability = 1f;
        var signals = new MicroLifeSignals(_profile, 19585);
        float peakClosure = 0f;
        for (int i = 0; i < 100; i++)
        {
            signals.Advance(0.01f, MicroLifeOccupancy.Body | MicroLifeOccupancy.Vigorous);
            peakClosure = Mathf.Max(peakClosure, signals.Blink);
        }
        Assert.That(signals.BlinkCount, Is.EqualTo(2));
        Assert.That(signals.DoubleBlinkCount, Is.EqualTo(1));
        Assert.That(peakClosure, Is.EqualTo(1f));
    }
}
