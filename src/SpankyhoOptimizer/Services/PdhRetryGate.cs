using System;

namespace SpankyhoOptimizer.Services;

// A PDH provider can be rejected transiently during a driver reload. Each
// service owns one gate so a permanently unsupported provider cannot reopen a
// query on every four-second telemetry frame, while a disk rejection still
// leaves the GPU counter retryable. Callers hold their own lock.
internal sealed class PdhRetryGate
{
    internal const int RetryAfterSeconds = 60;
    private bool _unavailable;
    private long _retryAfterTicks;

    internal static bool RetryDue(long nowTicks, long retryAfterTicks) =>
        retryAfterTicks == 0 || nowTicks >= retryAfterTicks;

    internal bool IsTemporarilyUnavailable()
    {
        if (!_unavailable) return false;
        if (!RetryDue(System.Diagnostics.Stopwatch.GetTimestamp(), _retryAfterTicks))
        {
            Reset();
            return false;
        }
        return true;
    }

    internal void MarkUnavailable()
    {
        _unavailable = true;
        _retryAfterTicks = System.Diagnostics.Stopwatch.GetTimestamp() +
            System.Diagnostics.Stopwatch.Frequency * RetryAfterSeconds;
    }

    internal void Reset()
    {
        _unavailable = false;
        _retryAfterTicks = 0;
    }
}
