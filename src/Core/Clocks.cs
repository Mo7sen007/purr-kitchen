using System;
using System.Diagnostics;

namespace PurrKitchen.Core
{
    /// <summary>
    /// Monotonic clock: only ever moves forward, immune to the user changing
    /// the device clock. This is the anti-cheat backbone of the focus timer
    /// (Android: SystemClock.elapsedRealtime equivalent).
    /// </summary>
    public interface IMonotonicClock
    {
        long ElapsedMilliseconds { get; }
    }

    public sealed class StopwatchClock : IMonotonicClock
    {
        private readonly Stopwatch _sw = Stopwatch.StartNew();
        public long ElapsedMilliseconds => _sw.ElapsedMilliseconds;
    }

    /// <summary>Deterministic clock for unit tests and the debug fast-forward.</summary>
    public sealed class FakeClock : IMonotonicClock
    {
        public long ElapsedMilliseconds { get; private set; }
        public void Advance(TimeSpan delta) => ElapsedMilliseconds += (long)delta.TotalMilliseconds;
        public void Set(long ms) => ElapsedMilliseconds = ms;
    }

    /// <summary>
    /// Wall clock. Used ONLY for calendar things (daily streaks, food-stock
    /// decay between launches, daily quests) — never for the session countdown.
    /// </summary>
    public interface IWallClock
    {
        DateTime UtcNow { get; }
        DateTime TodayLocal { get; }
    }

    public sealed class SystemWallClock : IWallClock
    {
        public DateTime UtcNow => DateTime.UtcNow;
        public DateTime TodayLocal => DateTime.Now.Date;
    }

    public sealed class FakeWallClock : IWallClock
    {
        public DateTime UtcNow { get; set; } = new DateTime(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);
        public DateTime TodayLocal => UtcNow.ToLocalTime().Date;
        public void AdvanceDays(double days) => UtcNow = UtcNow.AddDays(days);
    }
}
