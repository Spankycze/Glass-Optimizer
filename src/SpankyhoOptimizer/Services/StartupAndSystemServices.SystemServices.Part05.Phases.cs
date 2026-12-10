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

    public static CleanupResult ClearVerifiedPhase(IEnumerable<string> paths, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        var expanded = Expand(paths).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        long before = 0;

        foreach (string path in expanded)

        {

            token.ThrowIfCancellationRequested();

            before += DirectorySize(path, token);

        }


        int failed = 0;

        foreach (var path in expanded)

        {

            token.ThrowIfCancellationRequested();

            if (!Directory.Exists(path)) continue;

            // A redirected cache root is refused, not followed. Report it as a

            // failure so the UI never claims a junctioned tree was cleared.

            if (IsReparsePoint(path)) { failed++; continue; }

            var (files, dirs) = EnumerateTreeNoReparse(path, token);


            foreach (var file in files)

            {

                token.ThrowIfCancellationRequested();

                try { File.Delete(file); } catch { failed++; }

            }


            foreach (var dir in dirs.OrderByDescending(x => x.Length))

            {

                token.ThrowIfCancellationRequested();

                try { Directory.Delete(dir, false); } catch { if (Directory.Exists(dir)) failed++; }

            }

        }


        long after = 0;

        foreach (string path in expanded)

        {

            token.ThrowIfCancellationRequested();

            after += DirectorySize(path, token);

        }

        return new CleanupResult(before, after, failed);
    }
}

