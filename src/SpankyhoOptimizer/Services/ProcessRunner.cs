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
    private const int MaxStdOutChars = 1_048_576;
    private const int MaxStdErrChars = 262_144;
    private static readonly int ProcessConcurrency =
        RustNativeCore.TryGetProcessConcurrencyLimit(Environment.ProcessorCount, out int nativeLimit)
            ? nativeLimit
            : Math.Clamp(Environment.ProcessorCount / 2, 4, 6);
    private static readonly SemaphoreSlim ProcessGate = new(ProcessConcurrency, ProcessConcurrency);
    private static readonly SemaphoreSlim TelemetryWriteGate = new(1, 1);
    private static readonly string TelemetrySentinelPath =
        Path.Combine(Path.GetTempPath(), "SpankyOptimizer.PerfTelemetry.enabled");
    private static readonly bool TelemetrySentinelExists = File.Exists(TelemetrySentinelPath);
    private static readonly DateTime TelemetrySentinelWriteUtc =
        TelemetrySentinelExists ? File.GetLastWriteTimeUtc(TelemetrySentinelPath) : default;
    private static readonly DateTime TelemetrySentinelCheckedUtc = DateTime.UtcNow;
    private static readonly bool TelemetrySentinelEnabled =
        TelemetrySentinelExists &&
        TelemetrySentinelCheckedUtc - TelemetrySentinelWriteUtc <= TimeSpan.FromMinutes(15);
    private static bool TelemetryEnabled()
    {
        string? envValue = Environment.GetEnvironmentVariable("SPANKY_PROCESS_TELEMETRY");
        if (RustNativeCore.TryIsProcessTelemetryEnabled(
                TelemetrySentinelExists, TelemetrySentinelWriteUtc, TelemetrySentinelCheckedUtc, envValue, out bool nativeEnabled))
            return nativeEnabled;
        return TelemetrySentinelEnabled ||
            string.Equals(envValue, "1", StringComparison.Ordinal);
    }
    private static readonly HashSet<string> TrustedWindowsTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "powercfg.exe", "netsh.exe", "pnputil.exe", "dism.exe", "sfc.exe", "schtasks.exe",
        "sc.exe", "reg.exe", "wevtutil.exe", "ipconfig.exe", "whoami.exe", "taskkill.exe",
        "cmd.exe", "powershell.exe", "bcdedit.exe", "fsutil.exe", "cleanmgr.exe", "defrag.exe"
    };

    private static string ResolveExecutable(string file)
    {
        string system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        if (RustNativeCore.TryResolveTrustedExecutablePath(
                file, system32, out string nativeCandidate, out bool requiresExistsCheck))
        {
            if (requiresExistsCheck && !File.Exists(nativeCandidate))
                throw new FileNotFoundException($"Důvěryhodný Windows nástroj nebyl nalezen v systémové cestě: {file}", nativeCandidate);
            return nativeCandidate;
        }

        if (Path.IsPathRooted(file)) return file;
        if (!TrustedWindowsTools.Contains(file)) return file;

        string candidate = string.Equals(file, "powershell.exe", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(system32, "WindowsPowerShell", "v1.0", "powershell.exe")
            : Path.Combine(system32, file);
        if (!File.Exists(candidate))
            throw new FileNotFoundException($"Důvěryhodný Windows nástroj nebyl nalezen v systémové cestě: {file}", candidate);
        return candidate;
    }

    private static void HardenEnvironment(ProcessStartInfo startInfo)
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        string powershell = Path.Combine(system32, "WindowsPowerShell", "v1.0");

        if (RustNativeCore.TryBuildHardenedProcessPath(
                windows, system32, startInfo.FileName, out string nativePath, out bool isPowerShell))
        {
            startInfo.Environment["PATH"] = nativePath;
            startInfo.Environment["PATHEXT"] = ".COM;.EXE;.BAT;.CMD";
            startInfo.Environment["SystemRoot"] = windows;
            startInfo.Environment["WINDIR"] = windows;
            if (isPowerShell)
                startInfo.Environment["PSModulePath"] = Path.Combine(powershell, "Modules");
            return;
        }

        startInfo.Environment["PATH"] = string.Join(Path.PathSeparator, new[]
        {
            system32,
            windows,
            Path.Combine(system32, "Wbem"),
            powershell
        });
        startInfo.Environment["PATHEXT"] = ".COM;.EXE;.BAT;.CMD";
        startInfo.Environment["SystemRoot"] = windows;
        startInfo.Environment["WINDIR"] = windows;

        if (string.Equals(Path.GetFileName(startInfo.FileName), "powershell.exe", StringComparison.OrdinalIgnoreCase))
            startInfo.Environment["PSModulePath"] = Path.Combine(powershell, "Modules");
    }

    private static string HardenArguments(string resolvedFile, string arguments)
    {
        if (RustNativeCore.TryHardenProcessArguments(resolvedFile, arguments, out string hardened))
            return hardened;

        if (string.Equals(Path.GetFileName(resolvedFile), "cmd.exe", StringComparison.OrdinalIgnoreCase) &&
            !arguments.TrimStart().StartsWith("/D", StringComparison.OrdinalIgnoreCase))
            return "/D " + arguments;
        return arguments;
    }

    internal static async Task RunHardeningSmokeAsync(CancellationToken token = default)
    {
        string cmd = ResolveExecutable("cmd.exe");
        string system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
        if (!Path.IsPathRooted(cmd) || !string.Equals(Path.GetDirectoryName(cmd), system32, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Trusted cmd.exe did not resolve to System32.");

        if (!HardenArguments(cmd, "/C echo test").StartsWith("/D ", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("cmd.exe /D hardening was not applied.");
        if (!string.Equals(HardenArguments(cmd, "/d /c echo test"), "/d /c echo test", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("cmd.exe /D hardening was duplicated.");

        string powershell = ResolveExecutable("powershell.exe");
        string expectedPowerShellDir = Path.Combine(system32, "WindowsPowerShell", "v1.0");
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

    internal static async Task<string> RunProcessQueueDeadlineSmokeAsync()
    {
        // Reserve every process slot without launching any child process.
        // A queued 120ms request must expire while waiting, not after a slot
        // eventually becomes available. Test also verifies caller cancellation.
        int acquired = 0;
        return await RunProcessQueueDeadlineSmokeAsyncPhase(acquired);
    }

    private static void AppendBounded(StringBuilder buffer, string line, int maxChars)
    {
        lock (buffer)
        {
            if (RustNativeCore.TryPlanBoundedAppend(
                    buffer.Length, line.Length, Environment.NewLine.Length, maxChars, out int action, out int copyLen))
            {
                if (action == RustNativeCore.ProcAppendActionLine) buffer.AppendLine(line);
                else if (action == RustNativeCore.ProcAppendActionTruncated && copyLen > 0)
                    buffer.Append(line.AsSpan(0, Math.Min(line.Length, copyLen)));
                return;
            }

            if (buffer.Length >= maxChars) return;
            int remaining = maxChars - buffer.Length;
            if (line.Length + Environment.NewLine.Length <= remaining) buffer.AppendLine(line);
            else if (remaining > 0) buffer.Append(line.AsSpan(0, Math.Min(line.Length, remaining)));
        }
    }


}