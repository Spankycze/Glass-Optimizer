using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsFeatureStateService
{

    private static async Task<bool> GetClientFeatureEnabledAsyncPhase(string feature, CancellationToken token, Task<Dictionary<string, bool>> snapshotWork)
    {
        lock (ClientLock)
        {
            if (ClientSnapshotFlight == null)
            {
                var created = ReadClientSnapshotNativeAsync();
                ClientSnapshotFlight = created;
                snapshotWork = created;
                _ = created.ContinueWith(t =>
                {
                    if (t.IsFaulted) _ = t.Exception;
                    lock (ClientLock)
                        if (ReferenceEquals(ClientSnapshotFlight, created))
                            ClientSnapshotFlight = null;
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
            else
            {
                snapshotWork = ClientSnapshotFlight;
            }
        }

        var snapshot = await snapshotWork.WaitAsync(token).ConfigureAwait(false);
        if (snapshot.Count > 0) PersistentHardwareCacheService.WriteMachineStable(PersistentKey, snapshot);
        lock (ClientLock)
        {
            ClientSnapshot = snapshot; ClientSnapshotAt = DateTime.UtcNow;
            foreach (var pair in snapshot) ClientFeatureCache[pair.Key] = (pair.Value, ClientSnapshotAt);
            if (snapshot.TryGetValue(feature, out bool enabled)) return enabled;
        }

        Task<bool> work;
        lock (ClientLock)
        {
            if (!ClientFeatureFlights.TryGetValue(feature, out work!))
            {
                work = ReadClientFeatureEnabledAsync(feature);
                ClientFeatureFlights[feature] = work;
                var created = work;
                _ = created.ContinueWith(t =>
                {
                    if (t.IsFaulted) _ = t.Exception;
                    lock (ClientLock)
                    {
                        if (ClientFeatureFlights.TryGetValue(feature, out var current) && ReferenceEquals(current, created))
                            ClientFeatureFlights.Remove(feature);
                    }
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
        bool fallbackEnabled = await work.WaitAsync(token).ConfigureAwait(false);
        lock (ClientLock)
            ClientFeatureCache[feature] = (fallbackEnabled, DateTime.UtcNow);
        return fallbackEnabled;
    }
}
