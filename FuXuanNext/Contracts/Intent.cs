namespace Next.Contracts;

public enum BodyIntentKind { None, Yield, Activity }

// A single scheduling instant. Yield requests a displacement, Activity carries an
// existing planner ticket. Neither is evidence of acceptance or presentation.
public readonly record struct BodyIntent(ObservationKey Key, BodyIntentKind Kind, int RequestPixels,
    ActivityChoice Choice, long Workshop, bool Private = false, bool Flow = false, bool AllowTravel = false);
