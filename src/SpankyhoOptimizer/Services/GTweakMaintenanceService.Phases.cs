using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakMaintenanceService
{

    private static async Task<bool> ClearExplorerStopPhaseAsync(string local, string explorerCache, bool clearIconCache, bool clearThumbnailCache, CancellationToken token)
    {
        bool explorerStopped = false;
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
        return explorerStopped;
    }
}

