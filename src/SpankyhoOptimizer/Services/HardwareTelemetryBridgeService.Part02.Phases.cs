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

    private static (bool Handled, bool Result, Mutex Mutex) RunOnMutexAcquirePhase(CancellationToken token)
    {
        if (!IsCurrentBridgePrincipalAuthorized())
        {
            try
            {
                LogService.Info("hardware",
                    "HARDWARE_BRIDGE_NON_SYSTEM_EXIT protectedWrites=0 sensorReads=0 mutexOpens=0");
            }
            catch { /* Rejection must not depend on optional logging. */ }
            return (true, false, null!);
        }
        var mutex = new Mutex(false, MutexName);
        // Cancellation can interrupt contention immediately; the intentional
        // cancellation and old-writer handoff are normal exit outcomes.
        bool owns = TryAcquireOwnerMutex(mutex, token,
            TimeSpan.FromSeconds(5), out bool cancelledDuringWait);
        if (!owns)
        {
            if (cancelledDuringWait) return (true, true, null!);
            // A timed-out new writer must exit NONZERO so Task Scheduler's
            // RestartOnFailure can retry once the previous mutex owner ends.
            // Treating this as success silently lost the replacement bridge.
            try { LogService.Error("hardware", "HARDWARE_BRIDGE_MUTEX_START_TIMEOUT retryByScheduler=true"); }
            catch { /* A failed diagnostic must not change the exit status. */ }
            return (true, false, null!);
        }
        return (false, false, mutex);
    }

    private static int RunOnMutexLoopPhase(CancellationToken token, string? expectedRegistration, string bridgeVersion, bool bridgeElevated, int snapshotIoFailures)
    {
            while (!token.IsCancellationRequested)
            {
                // Sensor safety remains independent of performance telemetry.
                if (!RegistrationMatchesExpected(expectedRegistration))
                    break;

                CpuTemperatureService.CpuTelemetrySample sample =
                    CpuTemperatureService.ReadTelemetry();

                try
                {
                    WriteSnapshot(sample, bridgeVersion, bridgeElevated);
                    if (snapshotIoFailures > 0)
                    {
                        LogService.Info("hardware",
                            $"HARDWARE_BRIDGE_SNAPSHOT_IO_RECOVERED failures={snapshotIoFailures}");
                        snapshotIoFailures = 0;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A transient filter/antivirus reader can deny an atomic
                    // replace for one tick. Do not permanently kill the
                    // SYSTEM bridge: a restart task may itself be unavailable
                    // to a non-admin session. Continue to probe every 2s.
                    bool shouldLogIoRetry;
                    if (RustNativeCore.TryTelemetryBridgeStepIoFailure(
                        snapshotIoFailures, out int nextIoFailures, out bool nativeShouldLog))
                    {
                        snapshotIoFailures = nextIoFailures;
                        shouldLogIoRetry = nativeShouldLog;
                    }
                    else
                    {
                        snapshotIoFailures = Math.Min(snapshotIoFailures + 1, 1_000_000);
                        shouldLogIoRetry = snapshotIoFailures is 1 or 5 ||
                            snapshotIoFailures % 30 == 0;
                    }
                    if (shouldLogIoRetry)
                        LogService.Error("hardware",
                            $"HARDWARE_BRIDGE_SNAPSHOT_IO_RETRY failures={snapshotIoFailures}", ex);
                }
                // 2-second CPU sensor cadence avoids unnecessary native polling and JSON writes.
                // Readers accept telemetry up to 6 seconds old; fan control remains independent.
                // Cancellation-aware blocking wait stays on the mutex owner
                // thread; zero task continuations or thread switches per tick.
                if (token.WaitHandle.WaitOne(TimeSpan.FromSeconds(2)))
                    break;
            }
        return snapshotIoFailures;
    }
}

