using System.Reflection;
using NUnit.Framework;

public class DailyOverlayPixelsTests
{
    [TestCase(1, 1)]
    [TestCase(3, 2)]
    [TestCase(4, 3)]
    [TestCase(448, 416)]
    public void PackedPixelsMatchPremultipliedCharacterAndHitAlpha(int width, int height)
    {
        var pixels = new int[width * height];
        var expected = new byte[4 * pixels.Length];
        for (int i = 0; i < pixels.Length; i++)
        {
            byte r = (byte)((i + 1) & 255);
            byte g = (byte)((i * 13 + 2) & 255);
            byte b = (byte)((i * 17 + 3) & 255);
            byte a = (byte)((255 - i) & 255);
            pixels[i] = r | g << 8 | b << 16 | a << 24;
            int offset = ((height - 1 - i / width) * width + i % width) * 4;
            expected[offset] = b;
            expected[offset + 1] = g;
            expected[offset + 2] = r;
            expected[offset + 3] = a;
        }

        var convert = typeof(NativeLive2DOverlay).GetMethod("ToTopDownBgra",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(convert);
        convert.Invoke(null, new object[] { pixels, width, height });
        var actual = new byte[expected.Length];
        System.Buffer.BlockCopy(pixels, 0, actual, 0, actual.Length);
        for (int i = 0; i < actual.Length; i++)
            if (actual[i] != expected[i])
                Assert.Fail($"Unexpected component {i % 4} at pixel {i / 4}");
    }

    [Test]
    public void WindowRegionUsesCoverageNotBrightnessAndHonorsDesktopClip()
    {
        const int black = unchecked((int)0xff000000);
        int[] pixels = { black, 0x01000000, black, 0, 0x7f403020, black,
                         0, 0x00ffffff, 0, 0, 0, 0,
                         0, black, 0, black, 0, black };
        var build = typeof(NativeLive2DOverlay).GetMethod("BuildAlphaRegion",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(build);
        var data = (int[])build.Invoke(null, new object[] { pixels, 6, 3, 1, 5, null });
        CollectionAssert.AreEqual(new[] {
            32, 1, 4, 64, 1, 0, 5, 3,
            1, 0, 3, 1, 4, 0, 5, 1,
            1, 2, 2, 3, 3, 2, 4, 3
        }, new System.ArraySegment<int>(data, 0, 24));
        var empty = (int[])build.Invoke(null, new object[] { pixels, 6, 3, 4, 4, data });
        Assert.AreSame(data, empty);
        CollectionAssert.AreEqual(new[] { 32, 1, 0, 0, 0, 0, 0, 0 },
            new System.ArraySegment<int>(empty, 0, 8));
    }
}
