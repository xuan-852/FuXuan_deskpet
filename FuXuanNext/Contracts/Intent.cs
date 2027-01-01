namespace Next.Contracts;

public enum BodyIntentKind { None, Yield, Activity, ContinueYield }

// A single scheduling instant. Yield requests a displacement, Activity carries an
// existing planner ticket. A yield ID is the start tick + 1, scoped to Key's owner,
// generation and epoch. ContinueYield only renews an accepted displacement for
// one more interval. It never starts a move or extends its destination.
// Withdraw, expiry, owner change, or a different goal ends the old move.
// No proposal is evidence of acceptance or presentation.
public readonly record struct BodyIntent(ObservationKey Key, BodyIntentKind Kind, int RequestPixels,
    ActivityChoice Choice, long Workshop, bool Private = false, bool Flow = false, bool AllowTravel = false,
    long YieldId = 0);
