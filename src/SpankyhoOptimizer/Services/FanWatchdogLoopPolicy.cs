using System;

namespace SpankyhoOptimizer.Services;

public static class FanWatchdogLoopPolicy
{
    public static TimeSpan StartupGrace { get; } = TimeSpan.FromSeconds(4);
    public static TimeSpan PollInterval { get; } = TimeSpan.FromSeconds(15);

    public static bool ShouldRestartAgent(bool heartbeatFresh)
    {
        if (RustNativeCore.TryFanWatchdogShouldRestart(heartbeatFresh, out bool restart))
            return restart;
        return ManagedShouldRestartAgent(heartbeatFresh);
    }

    // FanAgent heartbeat/health refresh and fan-target reassertion must not
    // freeze for hours if the system UTC clock is corrected backwards.
    // First use and backwards jumps both start a new cadence window.
    public static bool IsPeriodicWorkDue(DateTime lastUtc, DateTime nowUtc, TimeSpan interval)
    {
        if (RustNativeCore.TryFanWatchdogPeriodicWorkDue(lastUtc, nowUtc, interval, out bool due))
            return due;
        return ManagedIsPeriodicWorkDue(lastUtc, nowUtc, interval);
    }

    // A reused PID cannot validate a heartbeat written before that process started.
    public static bool MatchesHeartbeatProcessStart(DateTime startedUtc, DateTime heartbeatWrittenUtc)
    {
        if (RustNativeCore.TryFanWatchdogMatchesProcessStart(
                startedUtc, heartbeatWrittenUtc, out bool matches))
            return matches;
        return ManagedMatchesHeartbeatProcessStart(startedUtc, heartbeatWrittenUtc);
    }

    // A future-dated heartbeat must never keep a failed fan agent marked alive.
    public static bool IsHeartbeatTimestampFresh(DateTime writtenUtc, DateTime nowUtc, TimeSpan maxAge)
    {
        if (RustNativeCore.TryFanWatchdogHeartbeatTimestampFresh(
                writtenUtc, nowUtc, maxAge, out bool fresh))
            return fresh;
        return ManagedIsHeartbeatTimestampFresh(writtenUtc, nowUtc, maxAge);
    }

    internal static bool ManagedShouldRestartAgent(bool heartbeatFresh) => !heartbeatFresh;

    internal static bool ManagedIsPeriodicWorkDue(DateTime lastUtc, DateTime nowUtc, TimeSpan interval) =>
        lastUtc == DateTime.MinValue ||
        nowUtc < lastUtc ||
        nowUtc - lastUtc >= interval;

    internal static bool ManagedMatchesHeartbeatProcessStart(
        DateTime startedUtc, DateTime heartbeatWrittenUtc) =>
        startedUtc != default && heartbeatWrittenUtc != default &&
        startedUtc <= heartbeatWrittenUtc.AddSeconds(2);

    internal static bool ManagedIsHeartbeatTimestampFresh(
        DateTime writtenUtc, DateTime nowUtc, TimeSpan maxAge) =>
        writtenUtc != default && maxAge > TimeSpan.Zero &&
        writtenUtc <= nowUtc.AddSeconds(2) && nowUtc - writtenUtc <= maxAge;
}
