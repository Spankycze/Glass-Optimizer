using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class LauncherCacheService
{
    private static IEnumerable<string> Expand(IEnumerable<string> paths)

    {

        foreach (var path in paths)

        {

            if (!path.Contains('*')) { yield return path; continue; }

            var parent = Path.GetDirectoryName(path); var pattern = Path.GetFileName(path);

            if (parent == null || !Directory.Exists(parent)) continue;

            foreach (var dir in Directory.EnumerateDirectories(parent, pattern))

            {

                // Never follow a junction/symlink into an unrelated tree.

                if (!IsReparsePoint(dir)) yield return dir;

            }

        }

    }

    private static bool IsReparsePoint(string path)

    {

        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }

        catch { return true; } // Unreadable path: fail closed, do not traverse.

    }

    private static (List<string> Files, List<string> Directories) EnumerateTreeNoReparse(

        string root, CancellationToken token)

    {

        var files = new List<string>();

        var directories = new List<string>();

        var pending = new Stack<string>();

        pending.Push(root);

        while (pending.Count > 0)

        {

            token.ThrowIfCancellationRequested();

            string directory = pending.Pop();

            if (IsReparsePoint(directory)) continue;

            try

            {

                foreach (string file in Directory.EnumerateFiles(directory))

                {

                    token.ThrowIfCancellationRequested();

                    if (!IsReparsePoint(file)) files.Add(file);

                }

            }

            catch (OperationCanceledException) { throw; }

            catch { }

            try

            {

                foreach (string subdirectory in Directory.EnumerateDirectories(directory))

                {

                    token.ThrowIfCancellationRequested();

                    if (IsReparsePoint(subdirectory)) continue;

                    directories.Add(subdirectory);

                    pending.Push(subdirectory);

                }

            }

            catch (OperationCanceledException) { throw; }

            catch { }

        }

        return (files, directories);

    }

    private static long DirectorySize(string path, CancellationToken token = default)

    {

        if (!Directory.Exists(path)) return 0;

        // The native walk reads size and reparse flags from the directory record

        // itself, so a cache tree costs one enumeration instead of three

        // metadata round trips per file. It answers totals only; the delete path

        // below still needs the path list and keeps its own traversal.

        if (RustNativeCore.TryGetDirectoryUsage(path, token, out RustNativeCore.DirectoryUsage usage))

            return usage.Bytes;

        long total = 0;

        var (files, _) = EnumerateTreeNoReparse(path, token);

        foreach (string file in files)

        {

            token.ThrowIfCancellationRequested();

            try { total += new FileInfo(file).Length; } catch { }

        }

        return total;

    }

    public static async Task ClearAsync(IEnumerable<string> paths, CancellationToken token = default)

    {

        _ = await ClearVerifiedAsync(paths, token);

    }
}
