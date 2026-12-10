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
    // Return an explicit health outcome. The RuntimeHost must exit nonzero on
    // unexpected telemetry failures so Task Scheduler can restart this
    // CPU-only bridge; cancellation is graceful, but mutex startup timeout
    // exits nonzero to let Task Scheduler retry after a delayed handoff.
    // A Windows named Mutex is owned by the OS thread that called WaitOne.
    // An async Task.Delay continuation can move to a different thread, making
    // ReleaseMutex fail and leaving cross-process writer exclusivity unsafe.
    // A dedicated background thread holds the mutex for the entire bridge loop.
    public static Task<bool> RunAsync(CancellationToken token = default) =>
        RunOnBridgeThread(() => RunOnMutexOwnerThread(token));

    private static Task<bool> RunOnBridgeThread(Func<bool> run)
    {
        var completion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { completion.TrySetResult(run()); }
            catch (Exception ex) { completion.TrySetException(ex); }
        })
        {
            Name = "Spanky Hardware Bridge Mutex Owner",
            IsBackground = true
        };
        thread.Start();
        return completion.Task;
    }

    // Wait for cross-process writer ownership or cancellation on the *same*
    // thread that will release the mutex. Prevents a five-second cancellation
    // stall when an old bridge instance still owns the writer lock.
    private static bool TryAcquireOwnerMutex(Mutex mutex, CancellationToken token,
        TimeSpan timeout, out bool cancelled)
    {
        cancelled = token.IsCancellationRequested;
        if (cancelled) return false;
        try
        {
            int signaled = WaitHandle.WaitAny(
                new WaitHandle[] { mutex, token.WaitHandle }, timeout);
            if (signaled == 0) return true;
            cancelled = signaled == 1 || token.IsCancellationRequested;
            return false;
        }
        catch (AbandonedMutexException ex) when (ex.MutexIndex == 0)
        {
            // WaitAny has acquired the abandoned mutex for the current OS
            // thread, which still owns and releases it in the normal finally.
            return true;
        }
    }

    private static bool RunOnMutexOwnerThread(CancellationToken token)
    {
        if (!IsCurrentBridgePrincipalAuthorized())
        {
            try
            {
                LogService.Info("hardware",
                    "HARDWARE_BRIDGE_NON_SYSTEM_EXIT protectedWrites=0 sensorReads=0 mutexOpens=0");
            }
            catch { /* Rejection must not depend on optional logging. */ }
            return false;
        }
        using var mutex = new Mutex(false, MutexName);
        // Cancellation can interrupt contention immediately; the intentional
        // cancellation and old-writer handoff are normal exit outcomes.
        bool owns = TryAcquireOwnerMutex(mutex, token,
            TimeSpan.FromSeconds(5), out bool cancelledDuringWait);
        if (!owns)
        {
            if (cancelledDuringWait) return true;
            // A timed-out new writer must exit NONZERO so Task Scheduler's
            // RestartOnFailure can retry once the previous mutex owner ends.
            // Treating this as success silently lost the replacement bridge.
            try { LogService.Error("hardware", "HARDWARE_BRIDGE_MUTEX_START_TIMEOUT retryByScheduler=true"); }
            catch { /* A failed diagnostic must not change the exit status. */ }
            return false;
        }

        bool failed = false;
        int snapshotIoFailures = 0;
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

    public static CpuTemperatureService.CpuTelemetrySample ReadBestTelemetry()
    {
        HardwareTelemetryBridgeSnapshot? bridge = TryReadFresh(TimeSpan.FromSeconds(6));
        if (bridge != null)
        {
            return new CpuTemperatureService.CpuTelemetrySample(
                bridge.CpuTempC,
                bridge.CpuSensor,
                bridge.CpuName,
                bridge.CpuLoadPercent,
                bridge.EffectiveClockMHz,
                bridge.PackagePowerW);
        }

        try
        {
            return CpuTemperatureService.ReadTelemetry();
        }
        catch
        {
            return new CpuTemperatureService.CpuTelemetrySample(
                null,
                "CPU senzor nedostupný",
                "CPU",
                null,
                null,
                null);
        }
    }

    public static CpuTemperatureService.CpuTemperatureSample ReadBestTemperature()
    {
        CpuTemperatureService.CpuTelemetrySample sample = ReadBestTelemetry();
        return new CpuTemperatureService.CpuTemperatureSample(
            sample.Celsius,
            sample.TemperatureSensor,
            sample.CpuName);
    }

    public static HardwareTelemetryBridgeSnapshot? TryReadFresh(TimeSpan maxAge) =>
        TryReadFreshCore(maxAge, requireCurrentVersion: false);

    public static HardwareTelemetryBridgeSnapshot? TryReadFreshCurrentVersion(TimeSpan maxAge) =>
        TryReadFreshCore(maxAge, requireCurrentVersion: true);

    private static HardwareTelemetryBridgeSnapshot? TryReadFreshCore(
        TimeSpan maxAge,
        bool requireCurrentVersion)
    {
        try
        {
            HardwareTelemetryBridgeSnapshot? snapshot = SnapshotReadCache.Read();
            if (snapshot == null)
                return null;

            DateTime nowUtc = DateTime.UtcNow;
            string currentVersion = CurrentVersion();
            if (RustNativeCore.TryTelemetryBridgeValidateSnapshotRead(
                snapshot.Elevated,
                SnapshotReadCache.LastWriteUtc,
                nowUtc,
                maxAge,
                requireCurrentVersion,
                snapshot.SchemaVersion,
                snapshot.Version,
                currentVersion,
                out bool nativeValid))
            {
                return nativeValid ? snapshot : null;
            }

            if (!snapshot.Elevated ||
                // The snapshot file's OS-stamped write time is the freshness
                // reference: the writing host's wall clock runs with a
                // per-process offset (28. 11.), its UpdatedUtc does not.
                !OverviewTemperatureReadingPolicy.IsFresh(
                    SnapshotReadCache.LastWriteUtc, nowUtc, maxAge))
            {
                return null;
            }

            if (requireCurrentVersion)
                return IsCurrentVersionSnapshot(snapshot, currentVersion)
                    ? snapshot
                    : null;

            return IsSnapshotCompatible(snapshot, currentVersion)
                ? snapshot
                : null;
        }
        catch
        {
            return null;
        }
    }
}
