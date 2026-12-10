using System;
using System.Collections.Generic;
using System.Linq;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    internal void RunIdleCacheTrimSmokePhase()
    {
        var originalCache = _settingsPageCache;
        var originalCacheAt = _settingsPageCacheAt;
        var originalLastNavigationUtc = _lastNavigationUtc;
        try
        {
            int oldPending = System.Threading.Volatile.Read(ref _idleTrimDispatchPending);
            try
            {
                ReleaseIdleTrimDispatch();
                if (!TryReserveIdleTrimDispatch() || TryReserveIdleTrimDispatch())
                    throw new InvalidOperationException("Idle maintenance queued duplicate dispatch.");
                ReleaseIdleTrimDispatch();
                if (!TryReserveIdleTrimDispatch())
                    throw new InvalidOperationException("Idle maintenance reservation stuck after release.");
            }
            finally
            {
                System.Threading.Volatile.Write(ref _idleTrimDispatchPending, oldPending);
            }
            _settingsPageCache = new System.Collections.Generic.List<Microsoft.UI.Xaml.UIElement>
            {
                new Microsoft.UI.Xaml.Controls.Border()
            };
            _settingsPageCacheAt = DateTime.UtcNow;
            _lastNavigationUtc = DateTime.UtcNow - TimeSpan.FromMinutes(2);
            RunIdleCacheTrimOnce(allowMemoryPressureTrim: false);
            if (_settingsPageCache == null)
                throw new InvalidOperationException("Idle trim removed a non-expired settings cache.");

            _settingsPageCacheAt = DateTime.UtcNow - TimeSpan.FromMinutes(6);
            RunIdleCacheTrimOnce(allowMemoryPressureTrim: false);
            if (_settingsPageCache != null)
                throw new InvalidOperationException("Idle trim did not remove an expired settings cache.");

            // The background trim would change process memory during the smoke,
            // so only its gate is proven here, against fixed values.
            DateTime gateNow = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            long aboveFloor = 320L * 1024 * 1024;
            if (MemoryPressureService.BackgroundTrimAllowed(false, aboveFloor, gateNow, default))
                throw new InvalidOperationException("Working-set trim allowed while the window is in the foreground.");
            if (MemoryPressureService.BackgroundTrimAllowed(true, 160L * 1024 * 1024, gateNow, default))
                throw new InvalidOperationException("Working-set trim allowed below the working-set floor.");
            if (MemoryPressureService.BackgroundTrimAllowed(true, aboveFloor, gateNow, gateNow - TimeSpan.FromMinutes(1)))
                throw new InvalidOperationException("Working-set trim allowed inside the cooldown.");
            if (!MemoryPressureService.BackgroundTrimAllowed(true, aboveFloor, gateNow, gateNow - TimeSpan.FromMinutes(6)))
                throw new InvalidOperationException("Working-set trim blocked after the cooldown.");

            LogService.Info("IDLE_CACHE_TRIM_SMOKE_OK");
        }
        finally
        {
            _settingsPageCache = originalCache;
            _settingsPageCacheAt = originalCacheAt;
            _lastNavigationUtc = originalLastNavigationUtc;
        }
    }
}

