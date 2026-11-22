using System;
using System.Management;

namespace SpankyhoOptimizer.Services;

public static class HardwareChangeMonitorService
{
    private const string DeviceChangeQuery = "SELECT * FROM Win32_DeviceChangeEvent";
    private const string CimScope = @"\\.\root\cimv2";
    private static readonly object Gate = new();
    private static ManagementEventWatcher? _watcher;
    private static bool _started;
    private static bool _nativeOwned;
    private static bool _exitHooked;
    private static long _lastInvalidationTick;
    private static long _startedTick;

    public static void Start()
    {
        lock (Gate)
        {
            if (_started) return;
            try
            {
                // The native subscription is preferred: it delivers an
                // indication without building a managed event object, and WMI
                // keeps it registered for the life of the process. Anything
                // else falls back to the watcher below unchanged.
                int native = RustNativeCore.TryStartWmiEvents(
                    CimScope, DeviceChangeQuery, _ => InvalidateCaches());
                if (native == 0)
                {
                    _nativeOwned = true;
                    FinishStart("PnP change monitor started natively");
                    return;
                }
                LogService.Info("hardware",
                    $"PnP change monitor native subscription refused code={native} " +
                    $"status=0x{RustNativeCore.TryGetWmiEventStatus():X8}");
                _nativeOwned = false;
                _watcher = WatcherStartupGuard.Start(
                    () => new ManagementEventWatcher(new WqlEventQuery(DeviceChangeQuery)),
                    watcher => watcher.EventArrived += OnDeviceChanged,
                    watcher => watcher.Start(),
                    watcher => watcher.EventArrived -= OnDeviceChanged);
                FinishStart("PnP change monitor started");
            }
            catch (Exception ex) { LogService.Error("hardware", "PnP change monitor unavailable", ex); }
        }
    }

    private static void FinishStart(string message)
    {
        _startedTick = Environment.TickCount64;
        if (!_exitHooked)
        {
            AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
            _exitHooked = true;
        }
        _started = true;
        LogService.Info("hardware", message);
    }

    private static void OnProcessExit(object? sender, EventArgs e) => Stop();

    private static void OnDeviceChanged(object sender, EventArrivedEventArgs e) => InvalidateCaches();

    private static void InvalidateCaches()
    {
        long now = Environment.TickCount64;
        if (!HardwareInvalidationDebounce.TryAcquire(now, ref _lastInvalidationTick)) return;
        try
        {
            GpuDriverService.InvalidateDetectionCache();
            PerformanceProfilesService.InvalidateNicCache();
            SystemInsightService.InvalidateNetwork(dropPersistent: false, invalidateAnalyzer: false);
            SystemInsightService.InvalidateStorage(dropPersistent: false);
            bool startupSettle = _startedTick != 0 && now - _startedTick < 1500;
            HardwareSnapshotService.InvalidateVolatile(dropPersistentDevices: !startupSettle);
            DriverInventoryService.Invalidate();
            LogService.Info(
                "hardware",
                startupSettle
                    ? "PnP startup-settle event -> volatile caches invalidated; persistent present-device inventory retained"
                    : "PnP change -> volatile hardware caches invalidated; persistent present-device inventory dropped");
        }
        catch (Exception ex) { LogService.Error("hardware", "PnP invalidation failed", ex); }
    }

    public static void Stop()
    {
        lock (Gate)
        {
            if (!_started) return;
            if (_nativeOwned)
            {
                RustNativeCore.TryStopWmiEvents();
                _nativeOwned = false;
                _started = false;
                System.Threading.Interlocked.Exchange(ref _lastInvalidationTick, 0);
                return;
            }
            try { _watcher?.Stop(); } catch (Exception ex) { LogService.Error("hardware", "PnP monitor stop failed", ex); }
            try { if (_watcher != null) _watcher.EventArrived -= OnDeviceChanged; } catch { }
            try { _watcher?.Dispose(); } catch { }
            _watcher = null;
            _started = false;
            System.Threading.Interlocked.Exchange(ref _lastInvalidationTick, 0);
        }
    }
}
