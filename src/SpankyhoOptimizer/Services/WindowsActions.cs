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


}
