using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsActions
{
    private sealed record MemoryCompressionPersistentState(bool Enabled);
    private const string MemoryCompressionPersistentKey = "memory-compression-v1";
    private static readonly TimeSpan MemoryCompressionCacheTtl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan MemoryCompressionUiStaleTtl = TimeSpan.FromHours(1);
    private static readonly object MemoryCompressionLock = new();
    private static readonly SemaphoreSlim MemoryCompressionProviderGate = new(1, 1);
    private static readonly object ExplorerRestartLock = new();
    private const long RestoreThrottleWindowMs = 24L * 3_600_000L;
    private static Task? _explorerRestartInFlight;
    private static ManagementScope? _memoryCompressionScope;
    private static string? _memoryCompressionCache;
    private static DateTime _memoryCompressionCacheAt;
    private static Task<bool>? _memoryCompressionInFlight;
    private static readonly object RealtekSummaryLock = new();
    private const string RealtekSummaryPersistentKey = "realtek-summary-v1";
    private static readonly TimeSpan RealtekSummaryPersistentTtl = TimeSpan.FromMinutes(30);
    private static string? _realtekSummaryCache;
    private static DateTime _realtekSummaryCacheAt;
    private static Task<string>? _realtekSummaryInFlight;

    public static async Task<bool> EnsureRecentRestorePointAsync(string description, int maxAgeMinutes = 20)
    {
        try
        {
            bool recent = await Task.Run(() =>
            {
                // NativeCore reads the same SystemRestore records and reduces the
                // CIM timestamp to one instant, so freshness is compared against UTC
                // instead of a locally converted WMI value.
                var records = RustNativeCore.TryGetSystemRestoreRecords();
                if (records is null) return false;
                long limitMs = (long)maxAgeMinutes * 60_000L;
                long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                foreach (var (description, createdMs) in records)
                {
                    if (createdMs < 0) continue;
                    if (!description.StartsWith("Spankyho Optimizer", StringComparison.OrdinalIgnoreCase)) continue;
                    if (nowMs - createdMs <= limitMs) return true;
                }
                return false;
            });
            if (recent)
            {
                LogService.Info("restore", $"Recent restore point reused maxAge={maxAgeMinutes}m");
                return true;
            }
        }
        catch (Exception ex) { LogService.Error("Restore point freshness check", ex); }
        if (await CreateRestorePointAsync(description).ConfigureAwait(false)) return true;
        return RecentRollbackExists(description);
    }

    // The gate in front of irreversible work needs a rollback, not authorship of it.
    // Windows throttles manual checkpoints silently: measured 2026-12-01, both the WMI
    // method and Checkpoint-Computer answered success without writing a record while
    // the newest point was a third-party one from 10:01 the same day. A point younger
    // than that throttle window therefore is a real rollback. With no recent point at
    // all the caller has to stop.
    private static bool RecentRollbackExists(string description)
    {
        IReadOnlyList<(string Description, long CreationUnixMs)>? records =
            RustNativeCore.TryGetSystemRestoreRecords();
        if (records is null)
        {
            LogService.Info("restore", $"RESTORE_GATE_BLOCKED desc=\"{description}\" reason=native-unavailable");
            return false;
        }
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long newestMs = long.MinValue;
        foreach ((string _, long createdMs) in records)
        {
            if (createdMs >= 0 && createdMs > newestMs) newestMs = createdMs;
        }
        if (newestMs == long.MinValue)
        {
            LogService.Info("restore", $"RESTORE_GATE_BLOCKED desc=\"{description}\" reason=empty");
            return false;
        }
        double newestAgeH = (nowMs - newestMs) / 3_600_000.0;
        if (nowMs - newestMs <= RestoreThrottleWindowMs)
        {
            LogService.Info("restore", $"RESTORE_GATE_ROLLBACK_EXISTS desc=\"{description}\" newestAgeH={newestAgeH:0.0}");
            return true;
        }
        LogService.Info("restore", $"RESTORE_GATE_BLOCKED desc=\"{description}\" newestAgeH={newestAgeH:0.0}");
        return false;
    }

    public static async Task<bool> CreateRestorePointAsync(string description = "Spankyho Optimizer")
    {
        try
        {
            return await Task.Run(delegate
            {
                long createdMs;
                uint returnValue;
                ManagementScope managementScope = new ManagementScope("\\\\.\\root\\default");
                managementScope.Connect();
                using (ManagementClass managementClass = new ManagementClass(managementScope, new ManagementPath("SystemRestore"), null))
                using (ManagementBaseObject managementBaseObject = managementClass.GetMethodParameters("CreateRestorePoint"))
                {
                    managementBaseObject["Description"] = description;
                    managementBaseObject["RestorePointType"] = 12u;
                    managementBaseObject["EventType"] = 100u;
                    createdMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    using ManagementBaseObject managementResult = managementClass.InvokeMethod("CreateRestorePoint", managementBaseObject, null);
                    returnValue = Convert.ToUInt32(managementResult?["ReturnValue"] ?? ((object)1u));
                }
                if (returnValue != 0)
                {
                    LogService.Info("restore", $"RESTORE_CREATE_REJECTED ret={returnValue}");
                    return false;
                }
                return ConfirmRestorePointRecord(description, createdMs);
            });
        }
        catch (Exception ex)
        {
            LogService.Error("Create restore point", ex);
            return false;
        }
    }

    // The SystemRestore provider answers before the record is committed, so the
    // accepted ReturnValue has to be confirmed in the same enumeration the freshness
    // check reads. When the enumeration is unavailable there is nothing to compare
    // against and the accepted ReturnValue is all we have.
    private static bool ConfirmRestorePointRecord(string description, long requestedMs)
    {
        long bound = requestedMs - 5_000L;
        for (int attempt = 0; attempt < 16; attempt++)
        {
            IReadOnlyList<(string Description, long CreationUnixMs)>? records =
                RustNativeCore.TryGetSystemRestoreRecords();
            if (records is null)
            {
                LogService.Info("restore", "RESTORE_CREATE_UNVERIFIABLE native=missing");
                return true;
            }
            foreach ((string stored, long createdMs) in records)
            {
                if (createdMs < bound) continue;
                if (stored.Equals(description, StringComparison.OrdinalIgnoreCase) ||
                    stored.StartsWith("Spankyho Optimizer", StringComparison.OrdinalIgnoreCase))
                {
                    LogService.Info("restore", $"RESTORE_CREATE_VERIFIED attempt={attempt} ageMs={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - createdMs}");
                    return true;
                }
            }
            Thread.Sleep(500);
        }
        LogService.Info("restore", $"RESTORE_CREATE_NOT_VISIBLE desc=\"{description}\"");
        return false;
    }

    public static async Task RunIdleMaintenanceAsync(CancellationToken token = default(CancellationToken))
    {
        ProcessResult result = await ProcessRunner.RunAsync(
            "rundll32.exe", "advapi32.dll,ProcessIdleTasks", TimeSpan.FromSeconds(30L), token).ConfigureAwait(false);
        if (!result.Success)
            throw new InvalidOperationException(
                $"Idle maintenance selhala kódem {result.ExitCode}: {(result.StdErr + result.StdOut).Trim()}");
    }

    public static Task RestartExplorerAsync(CancellationToken token = default(CancellationToken))
    {
        lock (ExplorerRestartLock)
        {
            if (_explorerRestartInFlight is { IsCompleted: false })
            {
                LogService.Info("explorer", "Explorer restart joined existing in-flight operation.");
                return _explorerRestartInFlight;
            }

            _explorerRestartInFlight = RestartExplorerCoreAsync(token);
            return _explorerRestartInFlight;
        }
    }

    private static async Task RestartExplorerCoreAsync(CancellationToken token)
    {
        try
        {
            await Task.Run(async delegate
            {
                bool preserveManagedShortcutOverlay = ShortcutAppearanceService.PrepareManagedOverlayForExplorerRestart();
            IReadOnlySet<string> explorerName = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "explorer" };
            IReadOnlyList<(string Name, int Id)>? nativeExplorers =
                RustNativeCore.TryGetNamedProcessIds(explorerName);
            Process[]? processesByName = nativeExplorers is null
                ? Process.GetProcessesByName("explorer")
                : null;
            try
            {
            var exitTasks = new List<Task>(nativeExplorers?.Count ?? processesByName!.Length);
            if (nativeExplorers is not null)
            {
                foreach (var candidate in nativeExplorers)
                {
                    Process? process = null;
                    bool handedToExitWaiter = false;
                    try
                    {
                        process = Process.GetProcessById(candidate.Id);
                        if (!string.Equals(process.ProcessName, candidate.Name, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (process.HasExited) continue;
                        process.Kill();
                        exitTasks.Add(WaitForExplorerExitAndDisposeAsync(process, token));
                        handedToExitWaiter = true;
                    }
                    catch (InvalidOperationException)
                    {
                        // Process exited between the native snapshot and opening its managed handle.
                    }
                    catch (Exception ex) { LogService.Error("explorer", "Explorer kill failed", ex); }
                    finally { if (!handedToExitWaiter) process?.Dispose(); }
                }
            }
            else
            {
                foreach (Process process in processesByName!)
                {
                    try
                    {
                        if (!process.HasExited)
                        {
                            process.Kill();
                            exitTasks.Add(WaitForExplorerExitAsync(process, token));
                        }
                    }
                    catch (InvalidOperationException) { /* Process exited during enumeration. */ }
                    catch (Exception ex) { LogService.Error("explorer", "Explorer kill failed", ex); }
                }
            }
            if (exitTasks.Count > 0)
                await Task.WhenAll(exitTasks).ConfigureAwait(false);
            }
            finally
            {
                if (processesByName is not null)
                    ProcessSnapshotCleanup.DisposeAll(processesByName);
            }

            if (preserveManagedShortcutOverlay)
                PurgeExplorerIconCacheForManagedOverlay();

            string explorerExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            using var startedExplorer = Process.Start(new ProcessStartInfo(explorerExe) { UseShellExecute = true });
            if (startedExplorer == null) throw new InvalidOperationException("Explorer se nepodařilo spustit.");
            var until = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < until)
            {
                token.ThrowIfCancellationRequested();
                // Even if the first explorer is enough for verification, close
                // every wrapper returned by GetProcessesByName.
                var explorerPresence = RustNativeCore.TryGetNamedProcessAggregate(
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "explorer" },
                    includeCounters: false);
                bool explorerRunning = explorerPresence is not null
                    ? explorerPresence.Any(process => process.Count > 0)
                    : ProcessSnapshotCleanup.Inspect(
                        () => Process.GetProcessesByName("explorer"), matches => matches.Length > 0);
                if (explorerRunning) { LogService.Info("explorer", "Explorer restart verified."); return; }
                await Task.Delay(200, token);
            }
                throw new InvalidOperationException("Explorer se po restartu znovu nespustil.");
            }, token).ConfigureAwait(false);
        }
        finally
        {
            lock (ExplorerRestartLock)
            {
                _explorerRestartInFlight = null;
            }
        }
    }

    private static async Task WaitForExplorerExitAsync(Process process, CancellationToken token)
    {
        if (process.HasExited) return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            if (!process.HasExited)
                throw new TimeoutException("Původní Explorer se po ukončení do 2 sekund nezavřel.");
        }
    }

    private static async Task WaitForExplorerExitAndDisposeAsync(Process process, CancellationToken token)
    {
        try { await WaitForExplorerExitAsync(process, token).ConfigureAwait(false); }
        finally { process.Dispose(); }
    }

    private static void PurgeExplorerIconCacheForManagedOverlay()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        TryDeleteExplorerCacheFile(Path.Combine(local, "IconCache.db"));

        string explorerCache = Path.Combine(local, "Microsoft", "Windows", "Explorer");
        if (!Directory.Exists(explorerCache)) return;
        foreach (string file in Directory.EnumerateFiles(explorerCache, "iconcache*", SearchOption.TopDirectoryOnly))
            TryDeleteExplorerCacheFile(file);

        LogService.Info("explorer", "Managed shortcut overlay: icon cache purged before Explorer start.");
    }

    private static void TryDeleteExplorerCacheFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { LogService.Error("explorer", "Managed shortcut overlay cache delete failed: " + path, ex); }
    }

    public static async Task RealtekScanAsync(CancellationToken token = default(CancellationToken))
    {
        await ProcessRunner.RunAsync("pnputil.exe", "/scan-devices", TimeSpan.FromSeconds(60L), token);
        string text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "UsoClient.exe");
        if (File.Exists(text))
        {
            try
            {
                await ProcessRunner.RunAsync(text, "StartScan", TimeSpan.FromSeconds(30L), token);
            }
            catch
            {
            }
        }
        ProcessRunner.Open("ms-settings:windowsupdate-optionalupdates");
    }

    public static async Task<string> GetRealtekSummaryAsync(CancellationToken token = default)
    {
        lock (RealtekSummaryLock)
            if (_realtekSummaryCache != null && DateTime.UtcNow - _realtekSummaryCacheAt < TimeSpan.FromMinutes(5))
                return _realtekSummaryCache;

        if (PersistentHardwareCacheService.TryReadMachineStable<string>(
                RealtekSummaryPersistentKey, RealtekSummaryPersistentTtl, out var persisted) &&
            !string.IsNullOrWhiteSpace(persisted))
        {
            lock (RealtekSummaryLock)
            {
                _realtekSummaryCache = persisted;
                _realtekSummaryCacheAt = DateTime.UtcNow;
            }
            LogService.Info("performance", "REALTEK_SUMMARY_PERSISTENT_HIT");
            return persisted;
        }

        Task<string> probe;
        lock (RealtekSummaryLock)
        {
            if (_realtekSummaryInFlight == null)
            {
                var created = Task.Run(LoadRealtekSummaryCore);
                _realtekSummaryInFlight = created;
                probe = created;
                _ = ObserveRealtekSummaryAsync(created);
            }
            else
            {
                probe = _realtekSummaryInFlight;
            }
        }
        return await probe.WaitAsync(token).ConfigureAwait(false);
    }

    private static async Task ObserveRealtekSummaryAsync(Task<string> created)
    {
        try
        {
            string result = await created.ConfigureAwait(false);
            lock (RealtekSummaryLock)
            {
                _realtekSummaryCache = result;
                _realtekSummaryCacheAt = DateTime.UtcNow;
                if (ReferenceEquals(_realtekSummaryInFlight, created))
                    _realtekSummaryInFlight = null;
            }
            PersistentHardwareCacheService.WriteMachineStable(RealtekSummaryPersistentKey, result);
        }
        catch
        {
            lock (RealtekSummaryLock)
                if (ReferenceEquals(_realtekSummaryInFlight, created))
                    _realtekSummaryInFlight = null;
        }
    }

    private static string LoadRealtekSummaryCore()
    {
        try
        {
            var drivers = RustNativeCore.TryGetDriverInventory()
                ?? throw new InvalidOperationException("NativeCore driver inventory is unavailable.");
            List<string> list = drivers
                .Where(x => x.Manufacturer.Contains("Realtek", StringComparison.OrdinalIgnoreCase) ||
                            x.Name.Contains("Realtek", StringComparison.OrdinalIgnoreCase))
                .Select(x =>
                {
                    string date = x.DateFileTime > 0
                        ? DateTime.FromFileTimeUtc(x.DateFileTime).ToLocalTime().ToString()
                        : string.Empty;
                    return $"{x.Name} — {x.Version}{(date.Length > 0 ? $" {date}" : string.Empty)} ({x.InfName})";
                })
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(6)
                .ToList();
            return list.Count == 0 ? "Realtek zařízení nebylo nalezeno." : string.Join(Environment.NewLine, list.Take(6));
        }
        catch (Exception ex)
        {
            return "Detekce Realtek driveru selhala: " + ex.Message;
        }
    }

    public static async Task MaxDisableDefenderAsync(CancellationToken token = default(CancellationToken))
    {
        List<TweakDefinition> defenderTweaks = CatalogService.GetDefenderTweaks().Where(x => x.Id != "def.firewall").ToList();
        await new TweakEngine().DetectAsync(defenderTweaks, token);
        foreach (var t in defenderTweaks) t.Pending = true;
        var errors = await new TweakEngine().ApplyAsync(defenderTweaks, token);
        if (errors.Count > 0) throw new InvalidOperationException("Defender změny nebyly plně ověřeny: " + string.Join(" | ", errors));
        await SetExistingDefenderTasksAsync(enabled: false, token).ConfigureAwait(false);
    }
}
