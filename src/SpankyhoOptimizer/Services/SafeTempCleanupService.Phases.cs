using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Optional, user-confirmed cleanup of old files in the current user's TEMP folder.
/// Never follows reparse-point directories, deletes directory trees, or touches files
/// written within the last 24 hours. Does not alter Windows settings.
/// </summary>
public static partial class SafeTempCleanupService
{

    private static (bool Handled, Report? Result, string Normalized) ScanTempGatePhase(string root, bool delete, TimeSpan minimumAge, CancellationToken token)
    {
        if (minimumAge < TimeSpan.FromHours(24))
            throw new ArgumentOutOfRangeException(nameof(minimumAge), "Do not clean recently modified files.");

        string normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (string.Equals(normalized, Path.TrimEndingDirectorySeparator(Path.GetPathRoot(normalized) ?? string.Empty), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Refusing a drive root.");
        var baseDirectory = new DirectoryInfo(normalized);
        if (!baseDirectory.Exists || HasUnsafeAttributes(baseDirectory.Attributes) ||
            IsProtectedCacheDirectoryName(normalized))
            throw new InvalidOperationException("TEMP root is missing, protected cache, or is a reparse point.");

        if (RustNativeCore.TrySweepTempFiles(normalized, delete, minimumAge,
                MaximumFiles, MaximumDirectories, token, out RustNativeCore.TempSweepCounters counters))
            return (true, new Report((int)counters.Visited, (int)counters.Eligible, (int)counters.Removed,
                (int)counters.Skipped, (int)counters.Failed,
                counters.EligibleBytes, counters.RemovedBytes, counters.Truncated), normalized);
        return (false, null, normalized);
    }

    private static Report ScanTempManagedPhase(string normalized, bool delete, TimeSpan minimumAge, CancellationToken token)
    {
        string scope = normalized + Path.DirectorySeparatorChar;
        DateTime cutoff = DateTime.UtcNow - minimumAge;
        var directories = new Stack<string>();
        directories.Push(normalized);
        int dirs = 0, visited = 0, eligible = 0, removed = 0, skipped = 0, failed = 0;
        long candidateBytes = 0, removedBytes = 0;
        bool truncated = false;

        while (directories.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            if (++dirs > MaximumDirectories) { truncated = true; break; }
            string directory = directories.Pop();
            if (!IsInsideScope(directory, normalized, scope)) { skipped++; continue; }

            try
            {
                var current = new DirectoryInfo(directory);
                if (!current.Exists || HasUnsafeAttributes(current.Attributes))
                {
                    skipped++;
                    continue;
                }

                foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
                {
                    token.ThrowIfCancellationRequested();
                    if (++visited > MaximumFiles) { truncated = true; break; }
                    if (!IsInsideScope(entry, normalized, scope)) { skipped++; continue; }

                    try
                    {
                        FileAttributes attributes = File.GetAttributes(entry);
                        if (HasUnsafeAttributes(attributes)) { skipped++; continue; }
                        if ((attributes & FileAttributes.Directory) != 0)
                        {
                            // Preserve browser, graphics-driver and DirectX shader
                            // caches even when files inside are older than 24h.
                            if (IsProtectedCacheDirectoryName(entry)) { skipped++; continue; }
                            directories.Push(entry);
                            continue;
                        }

                        var file = new FileInfo(entry);
                        if ((attributes & FileAttributes.ReadOnly) != 0 ||
                            file.LastWriteTimeUtc > cutoff)
                        {
                            skipped++;
                            continue;
                        }

                        long size = file.Length;
                        eligible++;
                        candidateBytes = AddSaturated(candidateBytes, size);
                        if (!delete) continue;

                        // Re-evaluate right before deletion to avoid stale scan results.
                        file.Refresh();
                        if (!file.Exists || HasUnsafeAttributes(file.Attributes) ||
                            (file.Attributes & FileAttributes.ReadOnly) != 0 ||
                            file.LastWriteTimeUtc > cutoff)
                        {
                            skipped++;
                            continue;
                        }
                        File.Delete(entry);
                        if (!File.Exists(entry))
                        {
                            removed++;
                            removedBytes = AddSaturated(removedBytes, size);
                        }
                        else failed++;
                    }
                    catch (IOException) { failed++; }
                    catch (UnauthorizedAccessException) { failed++; }
                    catch (System.Security.SecurityException) { failed++; }
                }
            }
            catch (IOException) { failed++; }
            catch (UnauthorizedAccessException) { failed++; }
            catch (System.Security.SecurityException) { failed++; }
            if (truncated) break;
        }

        return new Report(visited, eligible, removed, skipped, failed, candidateBytes, removedBytes, truncated);
    }
}

