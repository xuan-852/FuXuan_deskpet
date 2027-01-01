using System;

namespace Next.Contracts;

// The pointer feed quantizes into this fixed grid. Window geometry may have a
// different resolution, so its boxes carry their own dimensions at conversion.
public readonly record struct PointerCell(int Column, int Row)
{
    public const int Columns = 64, Rows = 36;
    public bool Valid => Column is >= 0 and < Columns && Row is >= 0 and < Rows;

    public StagePoint Center()
    {
        if (!Valid) throw new InvalidOperationException("Pointer outside stage grid.");
        return new StagePoint((Column + .5f) / Columns, (Row + .5f) / Rows);
    }

    public int DistanceTo(PointerCell other)
    {
        if (!Valid || !other.Valid) throw new InvalidOperationException("Pointer outside stage grid.");
        return Math.Max(Math.Abs(Column - other.Column), Math.Abs(Row - other.Row));
    }
}

// Top-left origin. The edges belong to the stage. Out-of-range input is never
// clamped onto an edge or converted into a default observation at (0, 0).
public readonly record struct StagePoint(float X, float Y)
{
    public bool Valid => X is >= 0 and <= 1 && Y is >= 0 and <= 1;

    public bool AtLeast(StagePoint other, float distance)
    {
        float dx = X - other.X, dy = Y - other.Y;
        return dx * dx + dy * dy >= distance * distance;
    }

    public bool MatchesPulse(StagePoint pulse) => Valid && pulse.Valid &&
        Math.Abs(X - pulse.X) <= 1f / (PointerCell.Columns - 1) &&
        Math.Abs(Y - pulse.Y) <= 1f / PointerCell.Rows;
}

public readonly record struct PixelPoint(float X, float Y);
public readonly record struct Pixels(float Value);
public readonly record struct Metres(float Value);
public readonly record struct YawDegrees(float Value)
{
    public float Facing => MathF.Sin(Math.Clamp(Value, -90, 90) * (MathF.PI / 180f));
}
