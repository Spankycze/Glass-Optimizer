using System;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BcdEditStateService
{

    public static async Task<string> GetCurrentForUiAsyncPhase(CancellationToken token, Task<string>? foregroundFlight)
    {
        lock (Sync)
        {
            if (_snapshot != null)
            {
                TimeSpan age = DateTime.UtcNow - _snapshotAt;
                if (age < Ttl)
                    return _snapshot;
                if (age < UiStaleTtl)
                {
                    QueueBackgroundRefreshLocked();
                    LogService.Info("performance", $"BCD_UI_STALE_MEMORY_HIT ageMs={age.TotalMilliseconds:0}");
                    return _snapshot;
                }
            }

            if (PersistentHardwareCacheService.TryReadMachineStable<string>(
                    PersistentKey, UiStaleTtl, out var persisted, out var persistedAge) &&
                !string.IsNullOrEmpty(persisted))
            {
                _snapshot = persisted;
                _snapshotAt = DateTime.UtcNow - persistedAge;
                if (persistedAge >= Ttl)
                    QueueBackgroundRefreshLocked();
                LogService.Info("performance", $"BCD_UI_PERSISTENT_HIT ageMs={persistedAge.TotalMilliseconds:0}");
                return persisted;
            }

            int generation = _generation;
            _flight ??= LoadAsync(generation);
            foregroundFlight = _flight;
        }

        return await foregroundFlight.WaitAsync(token).ConfigureAwait(false);
    }
}
