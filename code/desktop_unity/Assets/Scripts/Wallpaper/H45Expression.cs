using System;
using UnityEngine;

// Facial effort only. H41 still owns all morph writes, blink, call and weather.
// No goal ID or receipt is created here. The only visual input is measured
// alignment, not a request to look, nor a choice of which object to look at.
public struct H45Expression
{
    public static bool Enabled(string[] args) => H45ActingPhase.ExpressionEnabled(args) &&
        Array.IndexOf(args, "-h45posture") >= 0 && Array.IndexOf(args, "-h45face") >= 0;

    // Inverse of H41Act's corner target. Keep at least the controller's gentle
    // default (24) when settling a smile which was stronger than that.
    const float CornerBase = 13f, CornerRange = 58f;
    const float Rest = (24f - CornerBase) / CornerRange;

    // These are proposed artistic response parameters for the isolated A/B,
    // not inferred human timing. Only relax the excess over the resting smile.
    const float Ease = .70f;
    float aligned, upperEase, mouthEase;
    bool acknowledged;

    public float Upper { get; private set; }
    public float Mouth { get; private set; }
    public float Settled { get; private set; }

    // Consume once, on the same update as the prior committed shoulder reading.
    // A closed/self-soothing posture makes no claim about an open smile.
    public void Acknowledge(float measured)
    {
        acknowledged = measured >= .1f && measured <= 1;
    }

    static float Track(float value, float target, float tau, float dt) =>
        Mathf.Lerp(value, target, 1 - Mathf.Exp(-dt / tau));

    public void Advance(float dt, float mood, float emphasis, float external, float corner, bool acquired)
    {
        bool shoulders = acknowledged;
        acknowledged = false;
        if (!(mood >= 0 && mood <= 1 && emphasis >= 0 && emphasis <= 1 &&
              external >= 0 && external <= 1))
        {
            Upper = Mouth = aligned = 0;
            return;
        }
        if (!(dt > 0 && dt <= .12f))
        {
            aligned = 0;
            Present(mood, emphasis, external);
            return;
        }

        // One lucky frame of eye alignment is insufficient. Loss of alignment
        // clears the evidence immediately, never the expression itself.
        aligned = acquired ? Track(aligned, 1, .125f, dt) : 0;
        float visible = (corner - CornerBase) / CornerRange;
        // Only a real change of the underlying mood re-arms the same smile.
        // Emphasis can briefly vanish for a step, an interruption, or a call.
        if (mood <= Rest)
            Settled = 0;
        else if ((shoulders || aligned >= .75f) && external < mood * emphasis &&
                 emphasis >= .85f && corner <= 100 && visible >= .85f * mood)
            Settled = Mathf.Max(Settled, Mathf.Min(mood, visible));

        // Causal attenuation. The upper face relaxes first, the smile follows.
        // A constant signal converges once and never drives an idle cycle.
        float excess = Mathf.Max(0, Mathf.Min(mood, Settled) - Rest);
        upperEase = Track(upperEase, Ease * excess, .28f, dt);
        mouthEase = Track(mouthEase, upperEase, .43f, dt);
        Present(mood, emphasis, external);
    }

    void Present(float mood, float emphasis, float external)
    {
        // Preserve live reactions, even when they interrupt a settled expression.
        float available = Mathf.Max(0, mood - Rest);
        Upper = Mathf.Max(external, (mood - Mathf.Min(upperEase, available)) * emphasis);
        Mouth = Mathf.Max(external, (mood - Mathf.Min(mouthEase, available)) * emphasis);
    }
}
