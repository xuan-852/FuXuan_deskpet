#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;

public sealed class CourtyardTests
{
    [TestCase(1280,720)]
    [TestCase(2560,1600)]
    [TestCase(1080,1920)]
    public void FitsDesktopLeavingEscapeSpace(int w,int h)
    {
        int width = CourtyardProjection.Width(w,h);
        Assert.That(width%32, Is.Zero);
        Assert.That(width,Is.LessThan(w));
        Assert.That(width*9/16,Is.LessThan(h));
    }

    [TestCase(220)]
    [TestCase(440)]
    public void RoundTripIncludesPointsOutsideTheActor(int pixels)
    {
        var p = new CourtyardProjection(new Vector2(917,971),new Vector2(.55f,.15f),pixels,.45f);
        var pixel = new Vector2(254,623);
        Assert.That((p.ToDesktop(p.Project(pixel))-pixel).magnitude,Is.LessThan(.001f));
        var d = p.Project(pixel+new Vector2(pixels,-pixels))-p.Project(pixel);
        Assert.That(d.x*16,Is.EqualTo(d.y*9).Within(.0001f));
        Assert.That(d.y,Is.EqualTo(.45f).Within(.0001f));
    }

    [TestCase("M4/Courtyard")]
    [TestCase("M4/CourtyardBreeze")]
    [TestCase("M4/CourtyardLooks")]
    [TestCase("M4/CourtyardNormals")]
    [TestCase("M4/CourtyardSet")]
    public void GalleryShaderCompiles(string name)
    {
        var shader = Resources.Load<Shader>(name);
        Assert.That(shader,Is.Not.Null);
        Assert.IsFalse(UnityEditor.ShaderUtil.ShaderHasError(shader));
    }

    [Test]
    public void VisibleSurfacesReceiveTheRayButOpenSpacesDoNot()
    {
        using var study = new CourtyardSet();
        Assert.AreEqual("lamp",study.Touch(new Vector2(.075f,.425f),1));
        Assert.AreEqual("desk",study.Touch(new Vector2(.137f,.294f),2));
        Assert.AreEqual("post",study.Touch(new Vector2(.875f,.422f),3));
        Assert.IsNull(study.Touch(new Vector2(.5f,.42f),4));
        // The lower shelf is 0.88 deep. At y=.275 the ray grazes its rear edge;
        // at y=.297 it crosses the full depth of the opening between the legs.
        Assert.AreEqual("post",study.Touch(new Vector2(.875f,.275f),5));
        Assert.IsNull(study.Touch(new Vector2(.875f,.297f),5));
        Assert.IsNull(study.Touch(new Vector2(-.075f,.425f),6));
    }

    [TestCase(2560,294)]
    [TestCase(1920,455)]
    [TestCase(1366,250)]
    public void ActorAndElbowsRemainInsideTheFrame(int w, float pixels)
    {
        var floor = CourtyardProjection.Floor(w,pixels);
        var map = new CourtyardProjection(new Vector2(w/2f,0),
            new Vector2(CourtyardProjection.Centre,0),pixels,CourtyardProjection.Body);
        float left = map.Project(new Vector2(floor.Left,0)).x;
        float right = map.Project(new Vector2(floor.Right,0)).x;
        Assert.Greater(left,.14f);
        Assert.Less(right,.90f);
        Assert.Less(left,right);
    }
}
#endif
