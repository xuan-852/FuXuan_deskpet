using System;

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

    // The same five cells are usable on both .NET 8 and the engine Mono runtime.
    public struct Buffer
    {
        private WindowBox _a, _b, _c, _d, _e;
        public WindowBox this[int slot]
        {
            readonly get => slot switch
            {
                0 => _a, 1 => _b, 2 => _c, 3 => _d, 4 => _e, _ => throw new IndexOutOfRangeException()
            };
            set
            {
                switch (slot)
                {
                    case 0: _a = value; break;
                    case 1: _b = value; break;
                    case 2: _c = value; break;
                    case 3: _d = value; break;
                    case 4: _e = value; break;
                    default: throw new IndexOutOfRangeException();
                }
            }
        }
    }

    public DesktopFacts Desktop;
    public int Width, Height, Count;
    public Buffer Boxes;
}
