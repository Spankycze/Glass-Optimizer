using System;
using System.Collections.Generic;
using System.Linq;
using SpankyhoOptimizer.Services;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void QueueGlassActivationRepairPhase()
    {
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            try
            {
                // Closed may run after this repair was queued; never touch its disposed native window.
                if (_windowLifetimeCts.IsCancellationRequested) return;
                bool rebound = false;
                if (SystemBackdrop is not OptimizerGlassBackdrop backdrop ||
                    (DesktopAcrylicController.IsSupported() && !backdrop.IsControllerReady))
                {
                    SystemBackdrop = null;
                    SystemBackdrop = new OptimizerGlassBackdrop();
                    rebound = true;
                }

                // Only a genuinely recreated backdrop requires an extra native
                // region restoration; ordinary activation was already repaired
                // synchronously by ApplyWindowTitleBarTheme.
                if (rebound)
                {
                    UpdateGlassShell();
                    ApplyNativeGlassWindowShape();
                    LogService.Info("window", "GLASS_ACTIVATION_REPAIR_OK rebound=true");
                }
            }
            catch (Exception ex)
            {
                LogService.Error("window", "Glass activation repair failed", ex);
            }
            finally
            {
                System.Threading.Volatile.Write(ref _glassActivationRepairQueued, 0);
            }
        }))
        {
            System.Threading.Volatile.Write(ref _glassActivationRepairQueued, 0);
        }
    }
}
