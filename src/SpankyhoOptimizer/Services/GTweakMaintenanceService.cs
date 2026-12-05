using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static class GTweakMaintenanceService
{
    public static bool IsNtfs(string path)
    {
        string? root = Path.GetPathRoot(Path.GetFullPath(path));
        if (string.IsNullOrWhiteSpace(root)) return false;
        var native = RustNativeCore.TryGetFixedVolumeMetadata()?.FirstOrDefault(x =>
            x.Name.Equals(root, StringComparison.OrdinalIgnoreCase));
        return native is { } volume && volume.FileSystem.Equals("NTFS", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task SetNtfsCompressionAsync(string path, bool compress, CancellationToken token)
    {
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException(path);
        if (!IsNtfs(path)) throw new NotSupportedException("Vybraná složka není na NTFS svazku.");
        // compact.exe does not compress a tree as one operation: it walks it and
        // issues one FSCTL_SET_COMPRESSION per entry. NativeCore makes the same
        // pass without a child process; the tool stays for an older core or a
        // root NativeCore will not answer for.
        RustNativeCore.NtfsCompressionSweep sweep = default;
        bool answered = await Task.Run(
            () => RustNativeCore.TrySetNtfsCompression(path, compress, token, out sweep),
            token).ConfigureAwait(false);
        if (answered)
        {
            LogService.Info("storage",
                $"NTFS_COMPRESSION provider=NativeCore entries={sweep.Entries} applied={sweep.Applied} " +
                $"already={sweep.Already} skipped={sweep.Skipped} failed={sweep.Failed} " +
                $"lastError={sweep.LastError} " +
                $"compress={(compress ? 1 : 0)}");
        }
        // A cancelled sweep deliberately has no verdict, and a tool that picked
        // the work up afterwards would finish what the user just stopped.
        token.ThrowIfCancellationRequested();
        if (answered) return;
        string mode = compress ? "/C" : "/U";
        var result = await ProcessRunner.RunAsync("compact.exe", $"{mode} /S:\"{path}\" /I /Q \"{path}\\*\"", TimeSpan.FromMinutes(30), token).ConfigureAwait(false);
        if (!result.Success) throw new InvalidOperationException(result.StdErr + result.StdOut);
    }

    public static string WindowsOldPath =>
        Path.Combine(Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\", "Windows.old");

    public static bool HasWindowsOld => Directory.Exists(WindowsOldPath);

    public sealed record EventLogCleanupReport(int Discovered, int Cleared, int Failed);

    public static async Task<EventLogCleanupReport> ClearEventLogsAsync(CancellationToken token)
    {
        // Listing channels is a read, so NativeCore answers it without a child
        // process and without parsing locale-formatted text. Clearing is the
        // same call wevtutil makes, so a sweep costs no processes; the tool
        // stays for an older core or a name NativeCore refuses to answer for.
        IReadOnlyList<string>? native = RustNativeCore.TryGetEventLogChannels();
        string[] channels = native is { Count: > 0 }
            ? native.Where(IsSafeEventChannelName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
            : await ReadEventLogChannelsFallbackAsync(token).ConfigureAwait(false);
        LogService.Info("cleanup",
            $"EVENT_LOG_CHANNELS provider={(native is { Count: > 0 } ? "NativeCore" : "wevtutil")} channels={channels.Length}");
        int cleared = 0;
        int failed = 0;
        foreach (string channel in channels)
        {
            token.ThrowIfCancellationRequested();
            // EvtClearLog blocks in the log service, so it runs off the calling
            // thread exactly as the child process did.
            (bool Answered, int Code) answer = await Task.Run(() =>
            {
                bool answered = RustNativeCore.TryClearEventLogChannel(channel, out int code);
                return (answered, code);
            }, token).ConfigureAwait(false);
            if (answer.Answered)
            {
                if (answer.Code == 0) cleared++;
                else failed++;
                continue;
            }

            var result = await ProcessRunner.RunAsync("wevtutil.exe", $"cl \"{channel}\"", TimeSpan.FromSeconds(20), token)
                .ConfigureAwait(false);
            if (result.Success) cleared++;
            else failed++;
        }
        return new EventLogCleanupReport(channels.Length, cleared, failed);
    }

    // Fallback for an older installed core or a refused enumerator: the tool
    // list, parsed exactly as before, with its own failure still reported.
    private static async Task<string[]> ReadEventLogChannelsFallbackAsync(CancellationToken token)
    {
        var listed = await ProcessRunner.RunAsync("wevtutil.exe", "el", TimeSpan.FromMinutes(2), token)
            .ConfigureAwait(false);
        if (!listed.Success)
            throw new InvalidOperationException("Seznam Event Viewer logů se nepodařilo načíst. " + listed.StdErr + listed.StdOut);

        return listed.StdOut
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(static name => name.Trim())
            .Where(IsSafeEventChannelName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static bool IsSafeEventChannelName(string name) =>
        name.Length is > 0 and <= 256 &&
        !name.Contains('"') &&
        !name.Contains('\0');

    public static async Task RemoveWindowsOldAsync(CancellationToken token)
    {
        string path = WindowsOldPath;
        if (!Directory.Exists(path)) return;
        var own = await ProcessRunner.RunAsync("takeown.exe", $"/F \"{path}\" /R /D Y", TimeSpan.FromMinutes(10), token).ConfigureAwait(false);
        if (!own.Success) LogService.Info("storage", "Windows.old takeown returned: " + own.ExitCode);
        var acl = await ProcessRunner.RunAsync("icacls.exe", $"\"{path}\" /grant *S-1-5-32-544:F /T /C /Q", TimeSpan.FromMinutes(10), token).ConfigureAwait(false);
        if (!acl.Success) LogService.Info("storage", "Windows.old icacls returned: " + acl.ExitCode);
        var remove = await ProcessRunner.RunAsync("cmd.exe", $"/d /c rd /s /q \"{path}\"", TimeSpan.FromMinutes(30), token).ConfigureAwait(false);
        if (!remove.Success || Directory.Exists(path))
            throw new InvalidOperationException("Windows.old se nepodařilo kompletně odstranit. " + remove.StdErr + remove.StdOut);
    }

    public static Task ClearIconCacheAsync(CancellationToken token) =>
        ClearExplorerCacheAsync(clearIconCache: true, clearThumbnailCache: false, token);

    public static Task ClearThumbnailCacheAsync(CancellationToken token) =>
        ClearExplorerCacheAsync(clearIconCache: false, clearThumbnailCache: true, token);

    private static async Task ClearExplorerCacheAsync(bool clearIconCache, bool clearThumbnailCache, CancellationToken token)
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string explorerCache = Path.Combine(local, "Microsoft", "Windows", "Explorer");

        // Explorer keeps icon/thumb DB files mapped. Stop the shell before deleting them.
        // A cancellation must release ALL process handles and must not leave the shell stopped.
        bool explorerStopped = false;
        bool explorerRestarted = false;
        try
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                token.ThrowIfCancellationRequested();
                IReadOnlySet<string> explorerName = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "explorer" };
                IReadOnlyList<(string Name, int Id)>? nativeExplorers =
                    RustNativeCore.TryGetNamedProcessIds(explorerName);
                if (nativeExplorers is not null)
                {
                    foreach (var candidate in nativeExplorers)
                    {
                        token.ThrowIfCancellationRequested();
                        try
                        {
                            using Process process = Process.GetProcessById(candidate.Id);
                            if (!string.Equals(process.ProcessName, candidate.Name, StringComparison.OrdinalIgnoreCase))
                                continue;
                            process.Kill();
                            explorerStopped = true;
                            using var exitCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                            exitCts.CancelAfter(TimeSpan.FromMilliseconds(1500));
                            try { await process.WaitForExitAsync(exitCts.Token).ConfigureAwait(false); }
                            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                        }
                        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                        catch { }
                    }
                }
                else
                {
                    await ProcessSnapshotCleanup.InspectAsync(
                        () => Process.GetProcessesByName("explorer"),
                        async processes =>
                        {
                            foreach (Process process in processes)
                            {
                                token.ThrowIfCancellationRequested();
                                try
                                {
                                    process.Kill();
                                    explorerStopped = true;
                                    using var exitCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                                    exitCts.CancelAfter(TimeSpan.FromMilliseconds(1500));
                                    try { await process.WaitForExitAsync(exitCts.Token).ConfigureAwait(false); }
                                    catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                                }
                                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                                catch { }
                            }
                        }).ConfigureAwait(false);
                }

            await Task.Delay(120, token);
            await Task.Run(() =>
            {
                if (clearIconCache) TryDelete(Path.Combine(local, "IconCache.db"));
                if (!Directory.Exists(explorerCache)) return;

                if (clearIconCache)
                    foreach (string file in Directory.EnumerateFiles(explorerCache, "iconcache*", SearchOption.TopDirectoryOnly))
                        TryDelete(file);

                if (clearThumbnailCache)
                    foreach (string file in Directory.EnumerateFiles(explorerCache, "thumbcache*", SearchOption.TopDirectoryOnly))
                        TryDelete(file);
            }, token);

            bool iconLeft = clearIconCache && Directory.Exists(explorerCache) &&
                            Directory.EnumerateFiles(explorerCache, "iconcache*", SearchOption.TopDirectoryOnly).Any();
            bool thumbLeft = clearThumbnailCache && Directory.Exists(explorerCache) &&
                             Directory.EnumerateFiles(explorerCache, "thumbcache*", SearchOption.TopDirectoryOnly).Any();
            if (!iconLeft && !thumbLeft) break;
        }

            await WindowsActions.RestartExplorerAsync(token).ConfigureAwait(false);
            explorerRestarted = true;
            LogService.Info("storage", $"Explorer cache rebuilt icons={clearIconCache} thumbnails={clearThumbnailCache}");
        }
        finally
        {
            if (explorerStopped && !explorerRestarted)
            {
                // Cancellation after Kill must not strand the user's desktop shell.
                // Do not kill Explorer again: start it only if it is still absent.
                try
                {
                    var explorerPresence = RustNativeCore.TryGetNamedProcessAggregate(
                        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "explorer" },
                        includeCounters: false);
                    bool running = explorerPresence is not null
                        ? explorerPresence.Any(process => process.Count > 0)
                        : ProcessSnapshotCleanup.Inspect(
                            () => Process.GetProcessesByName("explorer"), processes => processes.Length > 0);
                    if (!running)
                    {
                        string explorerExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                        using Process? restored = Process.Start(new ProcessStartInfo(explorerExe)
                        {
                            UseShellExecute = true
                        });
                        if (restored is null)
                            LogService.Info("storage", "Explorer recovery returned no process handle.");
                    }
                }
                catch (Exception ex)
                {
                    LogService.Error("storage", "Explorer recovery after cache cleanup interruption failed", ex);
                }
            }
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { LogService.Error("storage", "Explorer cache delete failed: " + path, ex); }
    }
}
