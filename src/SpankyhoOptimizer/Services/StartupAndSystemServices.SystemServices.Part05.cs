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


    public static IReadOnlyDictionary<string, string[]> Catalog { get; } = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)

    {

        ["Steam"] = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Steam", "htmlcache") },

        ["Battle.net"] = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Battle.net", "Cache"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Battle.net", "Cache") },

        ["Epic Games"] = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EpicGamesLauncher", "Saved", "webcache*") },

        ["EA app"] = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Electronic Arts", "EA Desktop", "CEF", "Cache") },

        ["Ubisoft Connect"] = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ubisoft Game Launcher", "cache") },

        ["Riot Client"] = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Riot Games", "Riot Client", "Cache") },

        ["GOG Galaxy"] = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "GOG Galaxy", "webcache") },

        ["Discord"] = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "discord", "Cache"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "discord", "Code Cache"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "discord", "GPUCache") }

    };


    public static Task<long> GetSizeAsync(IEnumerable<string> paths, CancellationToken token = default) => Task.Run(() =>

    {

        long total = 0;

        foreach (string path in Expand(paths))

        {

            token.ThrowIfCancellationRequested();

            total += DirectorySize(path, token);

        }

        return total;

    }, token);


    // Cache cleanup must never traverse a junction or symbolic link. A planted

    // or redirected link inside TEMP/a launcher cache would otherwise make the

    // recursive delete remove files outside the selected cache root.


    public sealed record CleanupResult(long BeforeBytes, long AfterBytes, int FailedFiles)

    {

        public long FreedBytes => Math.Max(0, BeforeBytes - AfterBytes);

        public bool FullyCleared => AfterBytes == 0 && FailedFiles == 0;

    }

    public static Task<CleanupResult> ClearVerifiedAsync(IEnumerable<string> paths, CancellationToken token = default) => Task.Run(() =>

    {

        return ClearVerifiedPhase(paths, token);

    }, token);
}
