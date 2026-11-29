using FuXuanPet.Core.M1;
using FuXuanPet.Core.M2;
using FuXuanPet.Core.M3;
using NUnit.Framework;
using UnityEngine;

public sealed class V1CompositionTests
{
    [Test]
    public void DesktopProfilesResolveCompleteAuthoredSlots()
    {
        var landing = Resources.Load<M1LandingProfile>("M1/LandingProfile");
        Assert.That(landing, Is.Not.Null);
        Assert.That(landing.landingCushionClip, Is.Not.Null);
        Assert.That(landing.fullImpact, Is.GreaterThan(landing.quietImpact));
        Assert.That(landing.grabRadiusOfHeight, Is.Positive);

        var movement = Resources.Load<LocomotionProfile>("M1/LocomotionProfile");
        Assert.That(movement, Is.Not.Null);
        foreach (var clip in new[] { movement.turnLeftClip, movement.turnRightClip, movement.walkStartClip,
                     movement.walkLoopClip, movement.walkStopClip })
            Assert.That(clip, Is.Not.Null);

        Assert.That(Resources.Load<MicroLifeProfile>("M1/MicroLifeProfile"), Is.Not.Null);
        Assert.That(Resources.Load<CharacterRigProfile>("M1/CharacterRigProfile"), Is.Not.Null);
        Assert.That(Resources.Load<ScreenPerceptionProfile>("M2/ScreenPerceptionProfile"), Is.Not.Null);
        Assert.That(Resources.Load<ExpressionProfile>("M2/ExpressionProfile"), Is.Not.Null);
        Assert.That(Resources.Load<CharacterRigProfile>("M2/DialogueCharacterRig"), Is.Not.Null);
        Assert.That(Resources.Load<StageBoundaryProfile>("M3/StageBoundaryProfile"), Is.Not.Null);
    }

    [Test]
    public void ExistingBubbleAndMouthShareOneTimelineThroughPunctuationAndRelease()
    {
        var host = new GameObject("product bubble", typeof(ChatBubble));
        var profile = ScriptableObject.CreateInstance<ExpressionProfile>();
        try
        {
            var bubble = host.GetComponent<ChatBubble>();
            var turn = new DialoguePerformance(profile);
            turn.Start("我，在听");
            bubble.PresentDialogue(turn, profile, Vector2.one);
            AdvanceTo(turn, "我");
            turn.Step(.06f);
            Assert.That(bubble.CurrentText, Is.EqualTo("我"));
            Assert.That(turn.MouthQuiet, Is.False);

            AdvanceTo(turn, "我，");
            Assert.That(bubble.CurrentText, Is.EqualTo("我，"));
            Assert.That(turn.MouthQuiet, Is.True);
            AdvanceTo(turn, "我，在听");
            Assert.That(turn.MouthQuiet, Is.True);
            Assert.That(bubble.IsShowing, Is.True);

            turn.Cancel();
            turn.Step(.8f);
            Assert.That(bubble.IsShowing, Is.False);
            Assert.That(bubble.CurrentText, Is.Empty);
        }
        finally
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(profile);
        }
    }

    [Test]
    public void SharedBubbleKeepsHighPriorityPromptWhenPresetIsActive()
    {
        var host = new GameObject("product bubble", typeof(ChatBubble));
        var profile = ScriptableObject.CreateInstance<ExpressionProfile>();
        try
        {
            var bubble = host.GetComponent<ChatBubble>();
            bubble.ShowMessage("确认操作", 60f, ChatBubble.MsgPriority.High);
            var turn = new DialoguePerformance(profile);
            turn.Start("我在听");
            bubble.PresentDialogue(turn, profile, Vector2.one);
            AdvanceTo(turn, "我");
            Assert.That(bubble.CurrentText, Is.EqualTo("确认操作"));
            bubble.ClearDialogue(turn);
            Assert.That(bubble.CurrentText, Is.EqualTo("确认操作"));
        }
        finally
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(profile);
        }
    }


    [Test]
    public void DesktopGrabPublishesOneLandingOnlyAfterReleaseAndContact()
    {
        var profile = ScriptableObject.CreateInstance<M1LandingProfile>();
        try
        {
            var feed = new DesktopLandingFeed(profile);
            int count = 0;
            M1LandingImpact impact = default;
            feed.OnLanded += sample => { count++; impact = sample; };
            feed.Reset();
            feed.Observe(true, true, 0f, 0f, 0f);
            feed.Observe(true, false, 0f, 0f, 0f);
            Assert.That(count, Is.Zero);

            feed.Reset();
            feed.Observe(false, true, .3f, 0f, 0f);
            feed.Observe(false, false, .2f, -.9f, -.9f);
            Assert.That(feed.IsGrounded, Is.False);
            Assert.That(feed.VerticalVelocity, Is.Negative);
            feed.Observe(true, false, .02f, 0f, -2f);
            feed.Observe(true, false, .02f, 0f, -2f);
            Assert.That(count, Is.EqualTo(1));
            Assert.That(impact.ImpactIntensity, Is.InRange(.4f, .6f));
            Assert.That(impact.NormalizedDropHeight, Is.Positive);
        }
        finally
        {
            Object.DestroyImmediate(profile);
        }
    }

    private static void AdvanceTo(DialoguePerformance turn, string text)
    {
        for (int frame = 0; frame < 150 && turn.VisibleText != text; frame++) turn.Step(.02f);
        Assert.That(turn.VisibleText, Is.EqualTo(text));
    }
}
