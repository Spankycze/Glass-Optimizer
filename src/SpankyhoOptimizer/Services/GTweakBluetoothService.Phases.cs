using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Radios;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakBluetoothService
{

    private static void QueueUiRefreshLockedPhase(int generation)
    {
        _uiRefreshTask = Task.Run(async () =>
        {
            try
            {
                Radio? radio = await GetBluetoothAsync(CancellationToken.None).ConfigureAwait(false);
                bool enabled;
                if (radio == null)
                {
                    // Cache refresh runs off the UI thread. A user-opted-out
                    // PnP device must invalidate a formerly cached "On";
                    // never call synchronous WMI from the UI fast path.
                    var physical = BluetoothAdapterHealthService.Read();
                    if (!physical.Available || physical.Adapters.Count == 0 ||
                        physical.Adapters.Any(x => x.ErrorCode != 22))
                        return;
                    enabled = false;
                }
                else enabled = radio.State == RadioState.On;
                lock (CacheLock)
                {
                    if (generation != _generation) return;
                    _cachedState = enabled;
                    _cachedStateAt = DateTime.UtcNow;
                }
                PersistentHardwareCacheService.WriteMachineStable(PersistentKey, new BluetoothPersistentState(enabled));
            }
            catch (Exception ex)
            {
                LogService.Info("performance", "BLUETOOTH_UI_BACKGROUND_REFRESH_FAIL " + ex.Message);
            }
        });
    }
}
