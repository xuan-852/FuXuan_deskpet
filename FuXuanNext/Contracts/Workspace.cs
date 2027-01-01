namespace Next.Contracts;

// Fractions at cell centres. Keys counts input clock changes without coarse motion.
// No characters, native window identifiers or off-stage coordinates are required.
public readonly struct WorkSample
{
    public readonly float X, Y, CaretX, CaretY;
    public readonly int StillMs, Keys, Moves;
    public readonly bool Valid, Flow, FreshInput;
    [System.Text.Json.Serialization.JsonIgnore] public StagePoint Pointer => new(X, Y);
    [System.Text.Json.Serialization.JsonIgnore] public StagePoint Caret => new(CaretX, CaretY);
    public bool HasCaret => Valid && Caret.Valid;
    public bool Busy => Flow || Keys > 0 || Moves >= 2;
    public bool MutePointer => !Valid || Busy || StillMs >= 1000;
    public bool Typing => Keys >= 2 && (HasCaret || Flow && StillMs >= 500 && StillMs <= 12000);

    public WorkSample(StagePoint pointer, int stillMs, int keys, int moves, bool flow,
        StagePoint? caret, bool freshInput)
        : this(pointer.X, pointer.Y, stillMs, keys, moves, flow, caret?.X ?? -1, caret?.Y ?? -1, freshInput) { }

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
        Valid = new StagePoint(x, y).Valid && stillMs >= 0 && keys >= 0 && moves >= 0;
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

    internal readonly bool IsEmpty => Width == 0 && Height == 0 && Center == 0 && MinCenter == 0 &&
        MaxCenter == 0 && Top == 0 && Bottom == 0 && HalfWidth == 0 && PixelsPerMetre == 0;

    public readonly PixelPoint ToPixels(StagePoint point)
    {
        if (!Valid || !point.Valid) throw new System.ArgumentException("Invalid stage or normalized point.");
        return new PixelPoint(point.X * Width, point.Y * Height);
    }

    public readonly Pixels ToPixels(Metres distance)
    {
        float value = distance.Value * PixelsPerMetre;
        if (!Valid || !float.IsFinite(value)) throw new System.ArgumentException("Invalid stage or distance.");
        return new Pixels(value);
    }

    public readonly Metres ToMetres(Pixels distance)
    {
        float value = distance.Value / PixelsPerMetre;
        if (!Valid || !float.IsFinite(value)) throw new System.ArgumentException("Invalid stage or distance.");
        return new Metres(value);
    }
}

public enum ExitState { Idle, Moving, Settling, Cleared, Recheck, Blocked, Lost }

// Host callbacks share one observation. Only Evaluate advances the evidence clock.
public enum WorkPhase { None, Reserve, Evaluate, Accepted, Reset }

// Accepted acknowledges the preceding request. Settled and Body describe the current observation.
public readonly record struct WorkRequest(ObservationKey Key, WorkSample Sample, StageLayout Body,
    bool Allowed, bool Ready, int WalkingDirection, int ProposedPixels, bool Settled, bool Accepted);

public readonly record struct WorkResult(ObservationKey Key, bool Reserved, bool Fallback, bool Covered,
    bool ClearForWork, ExitState State, int Attempts, bool Brake, bool Clearing, int RequestPixels);
