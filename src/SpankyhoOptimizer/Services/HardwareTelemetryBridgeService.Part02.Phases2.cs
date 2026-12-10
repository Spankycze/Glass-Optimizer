using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class HardwareTelemetryBridgeService
{

    private static bool RunOnMutexOwnerThreadPhase(CancellationToken token, System.Threading.Mutex mutex, bool failed, int snapshotIoFailures)
    {
        try
        {
            // Cancellation can race with mutex acquisition. Release the lock
            // via this same thread's finally without waking the sensor stack.
            if (token.IsCancellationRequested) return true;
            CpuTemperatureService.ConfigureCpuAndMotherboardMode();
            // Immutable for the lifetime of this elevated background process.
            // Avoid token/principal construction and assembly-version probing
            // on every two-second sensor loop. Registration file still read
            // fresh on every tick so upgraded bridge processes stop promptly.
            string bridgeVersion = CurrentVersion();
            bool bridgeElevated = IsCurrentProcessElevated();
            string? expectedRegistration = ExpectedCurrentRegistration();
            LogService.Info("hardware", "HARDWARE_BRIDGE_READY version=" + bridgeVersion + " mode=cpu-only");
            // Process-only resource diagnostics are unnecessary in this sensor loop.
            snapshotIoFailures = RunOnMutexLoopPhase(token, expectedRegistration, bridgeVersion, bridgeElevated, snapshotIoFailures);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            failed = true;
            LogService.Error("hardware", "Hardware telemetry bridge failed", ex);
        }
        finally
        {
            try { mutex.ReleaseMutex(); }
            catch (ApplicationException ex)
            {
                failed = true;
                LogService.Error("hardware", "HARDWARE_BRIDGE_MUTEX_RELEASE_FAILED", ex);
            }
            LogService.Info("hardware", "HARDWARE_BRIDGE_STOPPED version=" + CurrentVersion());
        }
        return !failed;
    }
}
