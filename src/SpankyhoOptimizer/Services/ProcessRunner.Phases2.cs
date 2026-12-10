using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class ProcessRunner
{

    internal static async Task RunHardeningSmokeAsyncPhase(CancellationToken token, string cmd, string system32, string powershell, string expectedPowerShellDir)
    {
        if (!Path.IsPathRooted(powershell) ||
            !string.Equals(Path.GetDirectoryName(powershell), expectedPowerShellDir, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Trusted powershell.exe did not resolve to WindowsPowerShell\\v1.0.");

        // Trusted tool resolution never consults PATH and children always get a
        // hardened PATH. Verify both properties without mutating the
        // process-wide environment, which other release gates run concurrently.
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var probe = new ProcessStartInfo { FileName = cmd, Arguments = "/D /C echo probe" };
        HardenEnvironment(probe);
        string expectedPath = string.Join(Path.PathSeparator, new[]
        {
            system32,
            windows,
            Path.Combine(system32, "Wbem"),
            expectedPowerShellDir
        });
        if (!probe.Environment.TryGetValue("PATH", out string? hardenedPath) ||
            !string.Equals(hardenedPath, expectedPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Child process PATH was not hardened to trusted Windows directories.");

        var result = await RunAsync("cmd.exe", "/C echo SPANKY_PROCESS_HARDENING_OK", TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
        if (!result.Success || !result.StdOut.Contains("SPANKY_PROCESS_HARDENING_OK", StringComparison.Ordinal))
            throw new InvalidOperationException("Trusted cmd.exe execution failed.");
    }
}
