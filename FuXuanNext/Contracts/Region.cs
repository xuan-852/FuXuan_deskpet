namespace Next.Contracts;

// An unreviewed region cannot be wired straight into the stage sensor.
public readonly record struct RawDesktop(DesktopFacts Measurement)
{
    public static bool Eligible(DesktopFacts d) =>
        d.Granted && d.Windows && d.Region && !d.OffStage && d.Key.Valid &&
        d.Subject.Kind == SubjectKind.Region && d.Subject.Change is > .02f and <= 1 &&
        new StagePoint(d.Subject.X, d.Subject.Y).Valid && new PointerCell(d.Column, d.Row).Valid;
}
public readonly record struct RegionReview(ObservationKey Acquired, StagePoint Position, float Strength);
