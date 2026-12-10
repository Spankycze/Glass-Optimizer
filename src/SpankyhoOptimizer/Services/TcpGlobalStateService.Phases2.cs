using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class TcpGlobalStateService
{

    private static async Task LoadNativeValuesAsyncPhase(int generation)
    {
        try
        {
            if (!RustNativeCore.TryGetTcpGlobalState(out int rss, out int autoTuning, out int ecn))
            {
                await GetSnapshotAsync(CancellationToken.None).ConfigureAwait(false);
                return;
            }
            string snapshot =
                $"Receive-Side Scaling State          : {(rss == 1 ? "enabled" : "disabled")}\n" +
                $"Receive Window Auto-Tuning Level    : {AutoTuningName(autoTuning)}\n" +
                $"ECN Capability                      : {(ecn == 1 ? "enabled" : "disabled")}\n";
            Dictionary<string, string> values = ParseSnapshot(snapshot);
            lock (Sync)
            {
                if (generation == _generation)
                {
                    _snapshot = null;
                    _values = values;
                    _snapshotAt = DateTime.UtcNow;
                    PersistentHardwareCacheService.WriteMachineStable(PersistentKey, snapshot);
                }
            }
        }
        finally
        {
            lock (Sync)
            {
                if (generation == _generation)
                    _nativeValuesFlight = null;
            }
        }
    }
}
