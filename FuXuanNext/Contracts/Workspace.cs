namespace Next.Contracts;

// Fractions at cell centres. Keys counts input clock changes without coarse motion.
// No characters, native window identifiers or off-stage coordinates are required.
public readonly struct WorkSample
{
    public readonly float X, Y, CaretX, CaretY;
    public readonly int StillMs, Keys, Moves;
    public readonly bool Valid, Flow, FreshInput;
    public bool HasCaret => Valid && CaretX >= 0 && CaretX <= 1 && CaretY >= 0 && CaretY <= 1;
    public bool Busy => Flow || Keys > 0 || Moves >= 2;
    public bool MutePointer => !Valid || Busy || StillMs >= 1000;
    public bool Typing => Keys >= 2 && (HasCaret || Flow && StillMs >= 500 && StillMs <= 12000);

    public WorkSample(float x, float y, int stillMs, int keys, int moves, bool flow,
        float caretX = -1, float caretY = -1, bool freshInput = true)
    {
        X = x;
        Y = y;
        StillMs = stillMs;
        Keys = keys;
        Moves = moves;
        Flow = flow;
        CaretX = caretX;
        CaretY = caretY;
        FreshInput = freshInput;
        Valid = x >= 0 && x <= 1 && y >= 0 && y <= 1 && stillMs >= 0 && keys >= 0 && moves >= 0;
    }
}

// The stage owner supplies measured bounds and its actual walking limits in pixels.
public struct StageLayout
{
    public int Width, Height, Center, MinCenter, MaxCenter;
    public float Top, Bottom, HalfWidth, PixelsPerMetre;

    public StageLayout(int width, int height, int center, int minCenter, int maxCenter,
        float top, float bottom, float halfWidth, float pixelsPerMetre)
    {
        Width = width;
        Height = height;
        Center = center;
        MinCenter = minCenter;
        MaxCenter = maxCenter;
        Top = top;
        Bottom = bottom;
        HalfWidth = halfWidth;
        PixelsPerMetre = pixelsPerMetre;
    }

    public readonly bool Valid => Width > 0 && Height > 0 && Center >= MinCenter && Center <= MaxCenter &&
        MinCenter >= 0 && MaxCenter < Width && Top >= 0 && Top < Bottom && Bottom <= Height &&
        HalfWidth > 0 && HalfWidth < Width && PixelsPerMetre > 0 && PixelsPerMetre < Width * 10f;
}

public enum ExitState { Idle, Moving, Settling, Cleared, Recheck, Blocked, Lost }

// Accepted acknowledges the preceding request. Settled and Body describe the current observation.
public readonly record struct WorkRequest(ObservationKey Key, WorkSample Sample, StageLayout Body,
    bool Allowed, bool Ready, int WalkingDirection, int ProposedPixels, bool Settled, bool Accepted);

public readonly record struct WorkResult(ObservationKey Key, bool Reserved, bool Fallback, bool Covered,
    bool ClearForWork, ExitState State, int Attempts, bool Brake, bool Clearing, int RequestPixels);
