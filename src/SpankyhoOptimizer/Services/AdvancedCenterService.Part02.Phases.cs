using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class AdvancedCenterService
{

    private static async Task<AppHealthCheck> ProbeWingetHealthAsyncPhase()
    {
        try
        {
            string alias = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "WindowsApps", "winget.exe");

            if (File.Exists(alias))
            {
                string? version = null;
                try
                {
                    // One native read of the version resource; a file it cannot
                    // answer for still goes through the managed reader.
                    if (RustNativeCore.TryGetVersionInfo(alias, out var native))
                        version = native.ProductVersion ?? native.FileVersion;
                    else
                    {
                        var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(alias);
                        version = info.ProductVersion ?? info.FileVersion;
                    }
                }
                catch { }

                string detail = string.IsNullOrWhiteSpace(version)
                    ? "Windows App Execution Alias je dostupný."
                    : $"Windows App Execution Alias • {version}";
                return new AppHealthCheck("Winget", true, detail);
            }

            var w = await ProcessRunner.RunAsync(
                "winget.exe", "--version", TimeSpan.FromSeconds(4), CancellationToken.None).ConfigureAwait(false);
            string detailText = string.IsNullOrWhiteSpace(w.StdOut) ? w.StdErr : w.StdOut;
            return new AppHealthCheck("Winget", w.ExitCode == 0, detailText.Trim());
        }
        catch (Exception ex) { return new AppHealthCheck("Winget", false, ex.Message); }
    }
}

