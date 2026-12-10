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
        var (acquireHandled, acquireResult, mutex) = RunOnMutexAcquirePhase(token);
        if (acquireHandled) return acquireResult;
        using var mutexOwner = mutex;
        bool failed = false;
        int snapshotIoFailures = 0;
        return RunOnMutexOwnerThreadPhase(token, mutex, failed, snapshotIoFailures);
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
        return TryReadFreshCorePhase(maxAge, requireCurrentVersion);
    }
}
