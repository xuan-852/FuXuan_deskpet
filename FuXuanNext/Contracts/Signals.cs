namespace Next.Contracts;

// Synthetic one-dimensional positioning task. Units are arbitrary, time is the graph tick.
public readonly record struct Observation(int Position);
public readonly record struct Goal(int Position);
public readonly record struct Presented(int Position);
