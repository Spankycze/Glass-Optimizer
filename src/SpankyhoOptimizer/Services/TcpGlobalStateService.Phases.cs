using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class TcpGlobalStateService
{

    public static async Task<string?> GetValueForUiAsyncPhase(string key, CancellationToken token, string normalized)
    {
        if (PersistentHardwareCacheService.TryReadMachineStable<string>(
                PersistentKey, UiStaleTtl, out var persisted, out var persistedAge) &&
            !string.IsNullOrWhiteSpace(persisted))
        {
            Dictionary<string, string> parsed = ParseSnapshot(persisted);
            lock (Sync)
            {
                _snapshot = null;
                _values = parsed;
                _snapshotAt = DateTime.UtcNow - persistedAge;
                if (persistedAge >= Ttl)
                    QueueBackgroundRefreshLocked();
            }
            LogService.Info("performance", $"TCP_GLOBAL_UI_PERSISTENT_HIT ageMs={persistedAge.TotalMilliseconds:0}");
            return parsed.TryGetValue(normalized, out string? persistedValue) ? persistedValue : null;
        }

        Task flight;
        lock (Sync)
        {
            if (_values != null && DateTime.UtcNow - _snapshotAt < Ttl)
                return _values.TryGetValue(normalized, out string? fresh) ? fresh : null;
            int generation = _generation;
            _nativeValuesFlight ??= LoadNativeValuesAsync(generation);
            flight = _nativeValuesFlight;
        }
        await flight.WaitAsync(token).ConfigureAwait(false);
        lock (Sync)
        {
            if (_values != null && _values.TryGetValue(normalized, out string? value))
                return value;
        }
        return await GetValueAsync(key, token).ConfigureAwait(false);
    }
}
