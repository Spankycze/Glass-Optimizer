using System;
using System.Globalization;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App
{
    private static void BringPrimaryWindowToFront(Window window)
    {
        IntPtr hwnd = IntPtr.Zero;
        try
        {
            hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            if (hwnd == IntPtr.Zero) return;
            ShowWindow(hwnd, SwRestore);
            IntPtr foreground = GetForegroundWindow();
            uint foregroundThread = foreground == IntPtr.Zero
                ? 0
                : GetWindowThreadProcessId(foreground, out _);
            uint targetThread = GetWindowThreadProcessId(hwnd, out _);
            bool attached = foregroundThread != 0 && targetThread != 0 &&
                foregroundThread != targetThread && AttachThreadInput(foregroundThread, targetThread, true);
            try
            {
                BringWindowToTop(hwnd);
                SetForegroundWindow(hwnd);
            }
            finally
            {
                if (attached)
                    AttachThreadInput(foregroundThread, targetThread, false);
            }
            LogService.Info("startup", $"SINGLE_INSTANCE_WINDOW_FOREGROUNDED hwnd=0x{hwnd.ToInt64():X}");
        }
        catch (Exception ex)
        {
            LogService.Error("startup", "Single-instance foreground activation failed", ex);
        }
    }

    private static void TryDeleteSingleInstanceHandoffRequest()
    {
        try
        {
            if (File.Exists(SingleInstanceHandoffPath))
                File.Delete(SingleInstanceHandoffPath);
        }
        catch { }
    }

    private bool TryAcquireSingleInstance()
    {
        try
        {
            _singleInstanceMutex = new System.Threading.Mutex(false, SingleInstanceMutexName);
            try
            {
                _ownsSingleInstanceMutex = _singleInstanceMutex.WaitOne(0);
            }
            catch (System.Threading.AbandonedMutexException)
            {
                _ownsSingleInstanceMutex = true;
            }
            return _ownsSingleInstanceMutex;
        }
        catch (Exception ex)
        {
            LogService.Error("startup", "Single-instance guard initialization failed", ex);
            return true;
        }
    }

    private static async Task WriteSingleInstanceHandoffAsync(string request)
    {
        string temporaryPath = SingleInstanceHandoffPath + "." + Environment.ProcessId + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporaryPath, request).ConfigureAwait(false);
            File.Move(temporaryPath, SingleInstanceHandoffPath, true);
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
            catch { }
        }
    }

    private void ReleaseSingleInstance()
    {
        if (_singleInstanceMutex == null) return;
        try
        {
            if (_ownsSingleInstanceMutex)
                _singleInstanceMutex.ReleaseMutex();
        }
        catch { }
        finally
        {
            _ownsSingleInstanceMutex = false;
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }
    }

    private static async Task<string> RunSingleInstanceHandoffWatcherSmokeAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(), "SpankyhoOptimizer-HandoffSmoke-" + Guid.NewGuid().ToString("N"));
        string requestPath = Path.Combine(directory, "instance-handoff.request");
        Directory.CreateDirectory(directory);
        try
        {
            var signal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var watcher = new FileSystemWatcher(directory, Path.GetFileName(requestPath))
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.CreationTime,
                EnableRaisingEvents = true
            };
            FileSystemEventHandler onSignal = (_, _) => signal.TrySetResult(true);
            RenamedEventHandler onRename = (_, _) => signal.TrySetResult(true);
            watcher.Created += onSignal;
            watcher.Changed += onSignal;
            watcher.Renamed += onRename;

            await File.WriteAllTextAsync(requestPath, "handoff-smoke").ConfigureAwait(false);
            // The losing timer is cancelled instead of running out its window, so
            // the race does not keep a timer allocated for the rest of the smoke.
            using var deadline = new System.Threading.CancellationTokenSource();
            Task completed = await Task.WhenAny(signal.Task, Task.Delay(1500, deadline.Token)).ConfigureAwait(false);
            deadline.Cancel();
            if (!ReferenceEquals(completed, signal.Task) || !signal.Task.IsCompletedSuccessfully)
                throw new InvalidOperationException("Handoff watcher did not observe the request file.");
            string request = await File.ReadAllTextAsync(requestPath).ConfigureAwait(false);
            if (!string.Equals(request, "handoff-smoke", StringComparison.Ordinal))
                throw new InvalidOperationException("Handoff request payload changed unexpectedly.");
            File.Delete(requestPath);
            if (File.Exists(requestPath))
                throw new InvalidOperationException("Handoff request file was not cleaned up.");
            return "SINGLE_INSTANCE_HANDOFF_WATCHER_SMOKE_OK eventDriven=yes cleanup=yes";
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); } catch { }
        }
    }

    private static async Task WaitForSafeModeHandoffAsync(string[] cli)
    {
        string? handoffArg = cli.FirstOrDefault(x =>
            x.StartsWith("--handoff-pid=", StringComparison.OrdinalIgnoreCase));
        if (handoffArg == null) return;

        if (!int.TryParse(
                handoffArg["--handoff-pid=".Length..],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int previousPid) ||
            previousPid <= 0 || previousPid == Environment.ProcessId)
        {
            LogService.Info("startup", "SAFE_MODE_HANDOFF_INVALID");
            return;
        }

        try
        {
            using var previous = System.Diagnostics.Process.GetProcessById(previousPid);
            using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(6));
            await previous.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            LogService.Info("startup", $"SAFE_MODE_HANDOFF_OK previousPid={previousPid}");
        }
        catch (ArgumentException)
        {
            LogService.Info("startup", $"SAFE_MODE_HANDOFF_ALREADY_EXITED previousPid={previousPid}");
        }
        catch (OperationCanceledException)
        {
            LogService.Info("startup", $"SAFE_MODE_HANDOFF_TIMEOUT previousPid={previousPid}");
        }
        catch (Exception ex)
        {
            LogService.Error("startup", $"Safe Mode handoff wait failed previousPid={previousPid}", ex);
        }
    }

    private static async Task RunLegacyShortcutOverlayMigrationAsync(System.Threading.CancellationToken token)
    {
        await Task.Delay(650, token).ConfigureAwait(false);
        await ShortcutAppearanceService.MigrateLegacyShortcutOverlayAsync(token).ConfigureAwait(false);
    }

    private static async Task RunWindowsBuildRevalidationAsync(System.Threading.CancellationToken token)
    {
        await Task.Delay(6000, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var state = WindowsBuildRevalidationService.CheckAndUpdate();
        if (state.Pending)
        {
            try
            {
                await TweakDriftWatchdogService.CheckAppliedTweaksAsync(token).ConfigureAwait(false);
            }
            catch (Exception ex) { LogService.Error("drift", "Windows Update drift watchdog failed", ex); }
        }
    }

    private static async Task RunHardwareChangeMonitorStartAsync(System.Threading.CancellationToken token)
    {
        await Task.Delay(5000, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        HardwareChangeMonitorService.Start();
    }

    private static async Task RunPendingTransactionRecoveryAsync(System.Threading.CancellationToken token)
    {
        await Task.Delay(3500, token).ConfigureAwait(false);
        try
        {
            int recovered = await WriteAheadTransactionService.RecoverPendingAsync(token)
                .ConfigureAwait(false);
            if (recovered > 0)
                LogService.Info("transaction",
                    $"WRITE_AHEAD_STARTUP_RECOVERY_OK recovered={recovered}");
        }
        finally
        {
            // RecoveryFailed and incomplete transactions are never silently
            // dismissed at the next startup. Reuse the existing transaction
            // error log; no new UI controls, notifications or Windows writes.
            if (!token.IsCancellationRequested)
            {
                try
                {
                    var attention = WriteAheadTransactionService.ReadRecoveryAttention();
                    if (attention.Total > 0)
                        LogService.Error("transaction",
                            $"WRITE_AHEAD_MANUAL_REVIEW_REQUIRED total={attention.Total} " +
                            $"pending={attention.Pending} recoveryFailed={attention.RecoveryFailed} " +
                            $"rollbackFailed={attention.RollbackFailed} failed={attention.Failed} " +
                            $"pendingRestart={attention.PendingRestart} unreadable={attention.Unreadable}");
                }
                catch (Exception ex)
                {
                    LogService.Error("transaction",
                        "Cannot inspect unresolved write-ahead transactions", ex);
                }
            }
        }
    }
}
