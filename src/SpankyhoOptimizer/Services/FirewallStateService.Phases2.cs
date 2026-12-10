using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class FirewallStateService
{

    internal static bool AreAllActiveProfilesDisabledPhase()
    {
        if (PersistentHardwareCacheService.TryReadMachineStable<FirewallPersistentState>(
                PersistentKey, CacheTtl, out var persisted) &&
            persisted != null)
        {
            lock (Gate)
            {
                _sessionValue = persisted.AllActiveProfilesDisabled;
                _sessionAt = DateTime.UtcNow;
            }
            LogService.Info("performance", $"FIREWALL_STATE_PERSISTENT_HIT disabled={persisted.AllActiveProfilesDisabled}");
            return persisted.AllActiveProfilesDisabled;
        }

        bool disabled = ReadFresh();
        lock (Gate)
        {
            _sessionValue = disabled;
            _sessionAt = DateTime.UtcNow;
        }
        PersistentHardwareCacheService.WriteMachineStable(
            PersistentKey,
            new FirewallPersistentState(disabled));
        return disabled;
    }
}
