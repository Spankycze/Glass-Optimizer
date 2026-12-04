using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace SpankyhoOptimizer.Services;

public static class DataRootCleanupService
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

    internal static (int Files, long Bytes, int Directories, int Preserved) PruneUnreachableFiles(
        string legacy, string current)
    {
        int files = 0, directories = 0, preserved = 0;
        long bytes = 0;
        try
        {
            if (!Directory.Exists(legacy) || !Directory.Exists(current) || IsReparsePoint(legacy))
                return (0, 0, 0, 0);

            // Checking only the leaf file misses junctions in its parents:
            // recursive enumeration must never enter linked directories.
            var enumeration = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = false
            };
            foreach (string file in Directory.EnumerateFiles(legacy, "*", enumeration))
            {
                try
                {
                    if (IsReparsePoint(file)) continue;
                    string relative = Path.GetRelativePath(legacy, file);
                    string twin = Path.GetFullPath(Path.Combine(current, relative));
                    if (!twin.StartsWith(current + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!File.Exists(twin))
                    {
                        preserved++;
                        continue;
                    }
                    bytes += new FileInfo(file).Length;
                    File.Delete(file);
                    files++;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            // Deepest first, and never recursively: a directory that still holds a
            // reachable legacy file survives the emptiness check.
            var candidates = new List<string>(Directory.EnumerateDirectories(legacy, "*", enumeration));
            candidates.Sort((a, b) => b.Length.CompareTo(a.Length));
            foreach (string dir in candidates)
            {
                try
                {
                    if (IsReparsePoint(dir)) continue;
                    if (Directory.EnumerateFileSystemEntries(dir).Any()) continue;
                    Directory.Delete(dir, recursive: false);
                    directories++;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex)
        {
            LogService.Error("startup", "Legacy cache pruning failed", ex);
        }
        return (files, bytes, directories, preserved);
    }

    private static bool IsReparsePoint(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception) { return true; }
    }

    internal static string RunRecognitionSmoke()
    {
        // Only disposable temp fixtures. The test must NEVER invoke cleanup
        // against the caller's actual AppData or alter user-owned directories.
        string root = Path.Combine(Path.GetTempPath(),
            "SpankyhoOptimizer-cleanup-smoke-" + Guid.NewGuid().ToString("N"));
        string emptyLegacy = Path.Combine(root, "SpankyhoOptimizerLegacy");
        string nonEmptyLegacy = Path.Combine(root, "SpankyhoOptimizerOld");
        string prefixedUnrelated = Path.Combine(root, "SpankyhoOptimizerPhotos");
        string markedUnrelated = Path.Combine(root, "SpankyhoOtherApp");
        string canonical = Path.Combine(root, CanonicalRootName);
        Directory.CreateDirectory(emptyLegacy);
        Directory.CreateDirectory(nonEmptyLegacy);
        Directory.CreateDirectory(prefixedUnrelated);
        Directory.CreateDirectory(markedUnrelated);
        Directory.CreateDirectory(canonical);
        File.WriteAllText(Path.Combine(nonEmptyLegacy, "preferences.json"), "{\"keep\":true}");
        File.WriteAllText(Path.Combine(prefixedUnrelated, "private.txt"), "never delete");
        File.WriteAllText(Path.Combine(markedUnrelated, "terminal-bg.png"), "user artwork");
        File.WriteAllText(Path.Combine(canonical, "settings.json"), "keep");
        try
        {
            bool emptyAllowed = IsRecognizedLegacyRoot(emptyLegacy, Path.GetFileName(emptyLegacy));
            bool nonEmptyRejected = !IsRecognizedLegacyRoot(nonEmptyLegacy, Path.GetFileName(nonEmptyLegacy));
            bool prefixRejected = !IsRecognizedLegacyRoot(prefixedUnrelated, Path.GetFileName(prefixedUnrelated));
            bool markerRejected = !IsRecognizedLegacyRoot(markedUnrelated, Path.GetFileName(markedUnrelated));
            bool canonicalRejected = !IsRecognizedLegacyRoot(canonical, Path.GetFileName(canonical));

            if (!emptyAllowed || !nonEmptyRejected || !prefixRejected ||
                !markerRejected || !canonicalRejected)
                throw new InvalidOperationException(
                    $"Unsafe AppData root recognition empty={emptyAllowed} nonEmptySafe={nonEmptyRejected} " +
                    $"prefixSafe={prefixRejected} markerSafe={markerRejected} canonicalSafe={canonicalRejected}");

            bool emptyRemoved = TryRemoveSafeLegacyDirectory(emptyLegacy, Path.GetFileName(emptyLegacy));
            bool foreignRemoved = TryRemoveSafeLegacyDirectory(prefixedUnrelated, Path.GetFileName(prefixedUnrelated)) ||
                                  TryRemoveSafeLegacyDirectory(markedUnrelated, Path.GetFileName(markedUnrelated)) ||
                                  TryRemoveSafeLegacyDirectory(nonEmptyLegacy, Path.GetFileName(nonEmptyLegacy)) ||
                                  TryRemoveSafeLegacyDirectory(canonical, Path.GetFileName(canonical));
            if (!emptyRemoved || Directory.Exists(emptyLegacy) || foreignRemoved ||
                !File.Exists(Path.Combine(prefixedUnrelated, "private.txt")) ||
                !File.Exists(Path.Combine(markedUnrelated, "terminal-bg.png")) ||
                !File.Exists(Path.Combine(nonEmptyLegacy, "preferences.json")) ||
                !File.Exists(Path.Combine(canonical, "settings.json")))
                throw new InvalidOperationException(
                    "Safe cleanup deleted non-empty or unrelated application data.");

            // Pruning proof: only files the fallback can no longer reach are
            // removed, the unique revision copy and both roots survive, and a
            // second pass has nothing left to do.
            string currentFixture = Path.Combine(root, "prune-current");
            string legacyFixture = Path.Combine(root, "prune-legacy");
            string idDir = Path.Combine("winhance", "sub");
            Directory.CreateDirectory(Path.Combine(currentFixture, idDir));
            Directory.CreateDirectory(Path.Combine(legacyFixture, idDir, "previous"));
            foreach (string name in new[] { "dup.txt", "state.json", "auto-check.txt" })
            {
                File.WriteAllText(Path.Combine(currentFixture, idDir, name), "current copy");
                File.WriteAllText(Path.Combine(legacyFixture, idDir, name), "legacy copy");
            }
            File.WriteAllText(Path.Combine(legacyFixture, idDir, "previous", "only.txt"), "only copy");

            var pruned = PruneUnreachableFiles(legacyFixture, currentFixture);
            int preservedReachable = pruned.Preserved;
            bool idempotent = PruneUnreachableFiles(legacyFixture, currentFixture) == (0, 0L, 0, preservedReachable);
            bool reachableKept = File.Exists(Path.Combine(legacyFixture, idDir, "previous", "only.txt")) &&
                !File.Exists(Path.Combine(legacyFixture, idDir, "dup.txt")) &&
                Directory.Exists(legacyFixture) && Directory.Exists(currentFixture);
            bool currentKept = File.ReadAllText(Path.Combine(currentFixture, idDir, "state.json")) == "current copy";
            if (pruned.Files != 3 || pruned.Preserved != 1 || pruned.Directories != 0 || pruned.Bytes <= 0 ||
                !idempotent || !reachableKept || !currentKept)
            {
                throw new InvalidOperationException(
                    $"Unreachable legacy pruning was not bounded files={pruned.Files} " +
                    $"preserved={pruned.Preserved} dirs={pruned.Directories} bytes={pruned.Bytes} " +
                    $"idempotent={idempotent} reachableKept={reachableKept} currentKept={currentKept}");
            }

            // Staged host proof: the version the resolver can actually launch
            // stays with its content, everything else goes, the stage root
            // survives, a second pass has nothing to do and an absent root is a
            // no-op rather than an error.
            string stageRoot = Path.Combine(root, "RuntimeHost");
            string currentStage = Path.Combine(stageRoot, "17.195.0");
            string staleStage = Path.Combine(stageRoot, "15.4.611");
            Directory.CreateDirectory(Path.Combine(currentStage, "x"));
            Directory.CreateDirectory(Path.Combine(staleStage, "y"));
            File.WriteAllText(Path.Combine(currentStage, "host.exe"), "current");
            File.WriteAllText(Path.Combine(staleStage, "host.exe"), "stale");
            File.WriteAllText(Path.Combine(staleStage, "y", "dep.dll"), "stale dependency");

            // A stage must never be walked through a linked directory: the files
            // behind the link are not this stage's to lock-probe or to count, and
            // one busy foreign file would pin the whole stage as "in use" forever.
            string outsideStage = Path.Combine(root, "stage-outside");
            Directory.CreateDirectory(outsideStage);
            File.WriteAllText(Path.Combine(outsideStage, "user-file.dll"), new string('x', 4096));
            string linkedStage = Path.Combine(stageRoot, "14.0.1");
            Directory.CreateDirectory(linkedStage);
            File.WriteAllText(Path.Combine(linkedStage, "host.exe"), "linked");
            bool stageLinkTested = false;
            try
            {
                Directory.CreateSymbolicLink(Path.Combine(linkedStage, "link"), outsideStage);
                stageLinkTested = true;
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            catch (PlatformNotSupportedException) { }

            var staged = PruneRuntimeHostStages(stageRoot, "17.195.0");
            bool stageIdempotent = PruneRuntimeHostStages(stageRoot, "17.195.0") == (0, 0L, 1);
            bool stageAbsent = PruneRuntimeHostStages(Path.Combine(root, "no-such-stage"), "17.195.0") == (0, 0L, 0);
            bool stageKept = Directory.Exists(stageRoot) && Directory.Exists(currentStage) &&
                !Directory.Exists(staleStage) &&
                File.ReadAllText(Path.Combine(currentStage, "host.exe")) == "current";
            // 5 + 16 bytes of stale stage content, plus 6 bytes when the linked
            // stage was pruned. Never the 4096 bytes that live behind the link.
            bool stageBytesBounded = staged.Bytes == (stageLinkTested ? 27L : 21L);
            bool stageForeignIntact = !stageLinkTested ||
                Directory.Exists(outsideStage) &&
                File.ReadAllText(Path.Combine(outsideStage, "user-file.dll")).Length == 4096;
            if (staged.Directories != (stageLinkTested ? 2 : 1) || staged.Kept != 1 ||
                staged.Bytes <= 0 || !stageBytesBounded || !stageForeignIntact ||
                !stageIdempotent || !stageAbsent || !stageKept)
            {
                throw new InvalidOperationException(
                    $"Staged runtime host pruning was not bounded dirs={staged.Directories} " +
                    $"kept={staged.Kept} bytes={staged.Bytes} idempotent={stageIdempotent} " +
                    $"absentRootNoOp={stageAbsent} currentStageKept={stageKept} " +
                    $"linkTested={stageLinkTested} bytesBounded={stageBytesBounded} " +
                    $"foreignIntact={stageForeignIntact}");
            }

            return "DATA_ROOT_CLEANUP_SAFETY_SMOKE_OK emptyLegacyRemoved=true " +
                   "nonEmptyLegacyPreserved=true arbitraryPrefixPreserved=true " +
                   "markerOnlyPreserved=true canonicalPreserved=true " +
                   "rootRecursiveDeletes=0 realUserFilesTouched=0 unreachableDupesPruned=true " +
                   $"reachableLegacyFilesPreserved={preservedReachable} " +
                   "stagedRuntimeHostsPruned=true currentStagePreserved=true " +
                   $"stagedLinkSkipped={stageLinkTested}";
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static bool IsRecognizedLegacyRoot(string path, string name)
    {
        // This executes automatically on app startup. Never infer ownership of
        // a user directory from a broad prefix or a single common file name.
        if (!LegacyRootNameIsRecognized(name)) return false;

        try
        {
            var info = new DirectoryInfo(path);
            return info.Exists && (info.Attributes & FileAttributes.ReparsePoint) == 0 &&
                   !Directory.EnumerateFileSystemEntries(path).Any();
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    // The core owns the two names; what makes a recognised name safe to remove is
    // the directory itself, so the reparse point and the emptiness check above
    // stay where the file system is actually looked at.
    private static bool LegacyRootNameIsRecognized(string name)
    {
        if (RustNativeCore.TryReadLegacyRootNameIsRecognized(name, out bool recognized))
            return recognized;
        return string.Equals(name, "SpankyhoOptimizerLegacy", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "SpankyhoOptimizerOld", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryRemoveSafeLegacyDirectory(string path, string name)
    {
        if (!IsRecognizedLegacyRoot(path, name)) return false;
        // A nonrecursive delete cannot remove user data even if another
        // process creates a file after the emptiness check (TOCTOU).
        Directory.Delete(path, recursive: false);
        return true;
    }
}
