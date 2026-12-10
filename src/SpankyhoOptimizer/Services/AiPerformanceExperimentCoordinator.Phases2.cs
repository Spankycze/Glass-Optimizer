using System;
using System.Diagnostics;
using System.IO;

namespace SpankyhoOptimizer.Services;

public static partial class AiPerformanceExperimentCoordinator
{

    public static bool TryAcquirePhase(string owner)
    {
        lock (Gate)
        {
            DateTime now = DateTime.UtcNow;
            ExpireStaleLeaseNoLock(now);

            if (_owner != null)
            {
                if (!string.Equals(_owner, owner, StringComparison.Ordinal) ||
                    !HasLiveNativeLease(_processLease))
                    return false; // label alone never authorizes another trial tick
            }
            else
            {
                // A dangling native handle must not be overwritten/leaked.
                if (_processLease != null) return false;
                _processLease = TryAcquireFileLease(LeasePath);
                if (!HasLiveNativeLease(_processLease))
                {
                    _processLease?.Dispose();
                    _processLease = null;
                    return false;
                }
            }
            _owner = owner;
            _lastTouchUtc = now;
            _lastTouchStamp = Stopwatch.GetTimestamp();
            return true;
        }
    }
}
