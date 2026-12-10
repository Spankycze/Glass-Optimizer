using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace SpankyhoOptimizer.Services;

public static partial class DataRootCleanupService
{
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
        string root = DataRootCleanupSmokeSetupPhase();
        try
        {
            DataRootCleanupRecognitionPhase(root);
            int preservedReachable = DataRootCleanupPruningPhase(root);
            return DataRootCleanupStagedPhase(root, preservedReachable);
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
