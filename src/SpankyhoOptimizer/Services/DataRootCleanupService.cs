using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace SpankyhoOptimizer.Services;

public static partial class DataRootCleanupService
{
    private const string CanonicalRootName = "SpankyhoOptimizer";

    public static int CleanupUserDataRoots()
    {
        int removed = 0;
        foreach (Environment.SpecialFolder folder in new[]
        {
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.ApplicationData
        })
        {
            string root = Environment.GetFolderPath(folder);
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                continue;

            foreach (string dir in Directory.EnumerateDirectories(root, "Spankyho*", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(dir);
                try
                {
                    if (!TryRemoveSafeLegacyDirectory(dir, name))
                        continue;

                    removed++;
                    LogService.Info("startup", $"DATA_ROOT_CLEANUP emptyLegacyRemoved={dir}");
                }
                catch (Exception ex)
                {
                    LogService.Error("startup", $"Data root cleanup failed path={dir}", ex);
                }
            }
        }

        return removed;
    }

    // The upstream clone cache moved from ProgramData to LocalAppData. Every read
    // tries the current root first and falls back to the legacy one only when the
    // same relative path is missing there, so a duplicated legacy file can never
    // be read again. Files with no current counterpart stay untouched: they are
    // still the only copy the fallback can reach.
    internal static (int Files, long Bytes, int Directories, int Preserved) PruneUnreachableUpstreamCache()
    {
        long started = Stopwatch.GetTimestamp();
        var result = PruneUnreachableFiles(
            UpstreamSourceUpdateService.LegacyRoot, UpstreamSourceUpdateService.Root);
        if (result.Files > 0 || result.Directories > 0)
        {
            LogService.Info("startup",
                $"DATA_ROOT_CLEANUP upstreamLegacyPrunedFiles={result.Files} " +
                $"upstreamLegacyPrunedBytes={result.Bytes} upstreamLegacyPrunedDirs={result.Directories} " +
                $"upstreamLegacyPreserved={result.Preserved} " +
                $"elapsedMs={(long)(Stopwatch.GetTimestamp() - started) * 1000 / Stopwatch.Frequency}");
        }
        return result;
    }

    // Older builds staged a whole self-contained host per version here; the
    // resolver only ever looks for the running assembly version, so any other
    // staged version can no longer be launched. A host still running keeps its
    // own files locked: every staged file is probed for an exclusive open
    // BEFORE anything is removed, because a recursive delete walks and deletes
    // the unlocked siblings first and would leave the live host half-empty.
    internal static (int Directories, long Bytes, int Kept) PruneUnreachableRuntimeHostStages()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return PruneRuntimeHostStages(
            RuntimeHostStagePath.GetRoot(local), RuntimeHostStagePath.CurrentVersion);
    }

    internal static (int Directories, long Bytes, int Kept) PruneRuntimeHostStages(
        string root, string currentVersion)
    {
        long started = Stopwatch.GetTimestamp();
        int directories = 0, kept = 0, inUse = 0;
        long bytes = 0;
        try
        {
            if (!Directory.Exists(root) || IsReparsePoint(root))
                return (0, 0, 0);

            // Same rule the legacy prune documents below: recursive enumeration
            // must never enter a linked directory. Walking a junction here would
            // exclusive-open files the stage does not own (which pins the whole
            // stage as "in use" and stops it ever being pruned) and would add
            // their sizes to the bytes reported as reclaimed.
            var stageFiles = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                // Keep the previous error behaviour: an inaccessible subtree is a
                // reason to leave the stage alone, not a reason to delete it.
                IgnoreInaccessible = false
            };

            foreach (string dir in Directory.EnumerateDirectories(root, "*", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    if (string.Equals(Path.GetFileName(dir), currentVersion,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        kept++;
                        continue;
                    }
                    if (IsReparsePoint(dir))
                        continue;

                    long staged = 0;
                    bool locked = false;
                    foreach (string file in Directory.EnumerateFiles(dir, "*", stageFiles))
                    {
                        staged += new FileInfo(file).Length;
                        // A running host maps its own binaries; an exclusive
                        // open detects that without changing the file. Every
                        // file must be checked BEFORE deleting because the
                        // recursive delete would remove unlocked siblings of
                        // a locked binary first and tear the stage apart.
                        try
                        {
                            using var probe = new FileStream(file, FileMode.Open,
                                FileAccess.Read, FileShare.None);
                        }
                        catch (IOException) { locked = true; break; }
                        catch (UnauthorizedAccessException) { locked = true; break; }
                    }
                    if (locked)
                    {
                        inUse++;
                        LogService.Info("startup", $"STAGE_CLEANUP_KEEP runtimeHostStageInUse={dir}");
                        continue;
                    }

                    Directory.Delete(dir, recursive: true);
                    directories++;
                    bytes += staged;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            if (directories > 0 || inUse > 0)
            {
                LogService.Info("startup",
                    $"STAGE_CLEANUP runtimeHostStagesPruned={directories} " +
                    $"runtimeHostStagesBytes={bytes} runtimeHostStagesKept={kept} " +
                    $"runtimeHostStagesInUse={inUse} " +
                    $"current={currentVersion} " +
                    $"elapsedMs={(long)(Stopwatch.GetTimestamp() - started) * 1000 / Stopwatch.Frequency}");
            }
        }
        catch (Exception ex)
        {
            LogService.Error("startup", "Staged runtime host pruning failed", ex);
        }
        return (directories, bytes, kept);
    }


}
