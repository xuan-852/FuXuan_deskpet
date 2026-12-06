using FuXuanPet.Core.Perception;
using NUnit.Framework;
using UnityEngine;

public sealed class G0DesktopObservationTests
{
    private static readonly DesktopRect Viewport = new DesktopRect(100, 200, 500, 400);
    private static readonly Plane StagePlane = new Plane(Vector3.forward, Vector3.zero);

    [TestCase(G0LineState.Absent, G0Reason.TaskbarHidden)]
    [TestCase(G0LineState.Unknown, G0Reason.ClipUnconfirmed)]
    public void NonValidPixelLinePreservesStateAndReasonWithoutEndpoints(
        G0LineState state, G0Reason reason)
    {
        G0PixelLine pixels = state == G0LineState.Absent
            ? G0PixelLine.Absent(reason)
            : G0PixelLine.Unknown(reason);

        G0WorldLine result = pixels.ProjectToStage(Viewport, Matrix4x4.identity, StagePlane);

        Assert.That(result.State, Is.EqualTo(state));
        Assert.That(result.Reason, Is.EqualTo(reason));
        Assert.That(result.Left, Is.Null);
        Assert.That(result.Right, Is.Null);
    }

    [Test]
    public void ValidPixelLineProjectsExactlyOntoStagePlane()
    {
        G0WorldLine result = G0PixelLine.Horizontal(200, 400, 350)
            .ProjectToStage(Viewport, Matrix4x4.identity, StagePlane);

        Assert.That(result.State, Is.EqualTo(G0LineState.Valid));
        Assert.That(result.Reason, Is.EqualTo(G0Reason.None));
        Assert.That(result.Left, Is.EqualTo(new Vector3(-0.5f, -0.5f, 0f)));
        Assert.That(result.Right, Is.EqualTo(new Vector3(0.5f, -0.5f, 0f)));
    }

    [Test]
    public void ZeroHomogeneousWAtRightEndpointRejectsBothEndpoints()
    {
        var inverseViewProjection = Matrix4x4.identity;
        // w = 1 - 2x: nonzero on the left, zero on the right.
        inverseViewProjection.m30 = -2f;

        G0WorldLine result = G0PixelLine.Horizontal(200, 400, 350)
            .ProjectToStage(Viewport, inverseViewProjection, StagePlane);

        AssertProjectionRejected(result);
    }

    [Test]
    public void PlaneBehindProjectionRayRejectsBothEndpoints()
    {
        // With the identity matrix, the ray starts at z = -1 and points toward +z.
        var planeBehindRay = new Plane(Vector3.forward, new Vector3(0f, 0f, -2f));

        G0WorldLine result = G0PixelLine.Horizontal(200, 400, 350)
            .ProjectToStage(Viewport, Matrix4x4.identity, planeBehindRay);

        AssertProjectionRejected(result);
    }

    [TestCase(42L, 42L, true)]
    [TestCase(0L, 0L, false)]
    [TestCase(0L, 42L, false)]
    [TestCase(42L, 0L, false)]
    [TestCase(-1L, -1L, false)]
    [TestCase(-1L, 42L, false)]
    [TestCase(42L, -1L, false)]
    [TestCase(42L, 43L, false)]
    public void PresentationIdentityMatchesOnlyEqualPositiveTokens(
        long captured, long presented, bool expected)
    {
        Assert.That(G0PresentationIdentity.Matches(captured, presented), Is.EqualTo(expected));
    }

    private static void AssertProjectionRejected(G0WorldLine result)
    {
        Assert.That(result.State, Is.EqualTo(G0LineState.Unknown));
        Assert.That(result.Reason, Is.EqualTo(G0Reason.ProjectionUnconfirmed));
        Assert.That(result.Left, Is.Null);
        Assert.That(result.Right, Is.Null);
    }
}
