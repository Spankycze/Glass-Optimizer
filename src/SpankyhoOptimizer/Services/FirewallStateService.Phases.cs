using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class FirewallStateService
{

    internal static bool AreAllActiveProfilesDisabledForUiPhase()
    {
        if (PersistentHardwareCacheService.TryReadMachineStable<FirewallPersistentState>(
                PersistentKey, UiStaleTtl, out var persisted, out var persistedAge) &&
            persisted != null)
        {
            lock (Gate)
            {
                _sessionValue = persisted.AllActiveProfilesDisabled;
                _sessionAt = DateTime.UtcNow - persistedAge;
                if (persistedAge >= CacheTtl)
                    QueueUiRefreshLocked();
            }
            LogService.Info("performance", $"FIREWALL_UI_PERSISTENT_HIT ageMs={persistedAge.TotalMilliseconds:0}");
            return persisted.AllActiveProfilesDisabled;
        }

        return AreAllActiveProfilesDisabled();
    }
}
