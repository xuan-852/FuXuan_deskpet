using System.Runtime.CompilerServices;

namespace Next.Contracts;

// Bounds are in stage cells, top-left origin, with exclusive right and bottom edges.
public readonly record struct WindowBox(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;

    public StagePoint Center(int columns, int rows)
    {
        if (Left < 0 || Left >= Right || Right > columns || Top < 0 || Top >= Bottom || Bottom > rows)
            throw new System.ArgumentException("Window must be clipped to its measured grid.");
        return new StagePoint(.5f * ((long)Left + Right) / columns, .5f * ((long)Top + Bottom) / rows);
    }
}

// One complete measurement in front-to-back order. Count zero is an observed
// empty stage. Omit the publication altogether if the measurement is missing.
public struct WindowBatch
{
    public const int Limit = 5;

    [InlineArray(Limit)]
    public struct Buffer { private WindowBox _first; }

    public DesktopFacts Desktop;
    public int Width, Height, Count;
    public Buffer Boxes;
}
