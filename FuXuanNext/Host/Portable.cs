#if NEXT_PORTABLE
using System;
using System.Diagnostics;
using System.Collections.Generic;
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}
namespace System.Text.Json.Serialization
{
    internal enum JsonIgnoreCondition { WhenWritingDefault }
    internal sealed class JsonIgnoreAttribute : Attribute
    {
        public JsonIgnoreCondition Condition { get; set; }
    }
}
namespace Next.Runtime
{
    public abstract class TimeProvider
    {
        public static readonly TimeProvider System = new Monotonic();
        public abstract long GetTimestamp();
        public abstract TimeSpan GetElapsedTime(long start, long end);
        private sealed class Monotonic : TimeProvider
        {
            public override long GetTimestamp() => Stopwatch.GetTimestamp();
            public override TimeSpan GetElapsedTime(long start, long end) =>
                TimeSpan.FromTicks((long)((end - start) * ((double)TimeSpan.TicksPerSecond / Stopwatch.Frequency)));
        }
    }
    internal sealed class ReferenceEqualityComparer : IEqualityComparer<object>
    {
        internal static readonly ReferenceEqualityComparer Instance = new();
        public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);
        public int GetHashCode(object obj) => global::System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }
}
#endif
