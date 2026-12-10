using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class FanProfileService
{
    private static async Task<bool> EnsureFanAgentTaskRegisteredBestEffortAsync(string exe)
    {
        try
        {
            string sid = WindowsIdentity.GetCurrent().User?.Value ?? string.Empty;
            if (sid.Length == 0) return false;
            string taskPath = @"\" + AgentTaskName;
            if (FanAgentTaskPresent(taskPath, exe))
                return true;

            string taskXml = BuildFanAgentTaskXml(exe, sid);
            // RegisterTask takes the definition directly, so the task needs no
            // temp file and no process. A refused or unsupported call still runs
            // `schtasks /Create /F /XML`, which reads that file today.
            if (RustNativeCore.TryRegisterTaskFromXml(AgentTaskName, taskXml, out int registerCode) &&
                registerCode == 0 &&
                FanAgentTaskPresent(taskPath, exe))
                return true;

            Directory.CreateDirectory(StateDirectory);
            string xmlPath = Path.Combine(StateDirectory, "fan-agent-task.xml");
            File.WriteAllText(xmlPath, taskXml, System.Text.Encoding.Unicode);
            ProcessResult result = await ProcessRunner.RunAsync(
                    "schtasks.exe",
                    $"/Create /F /TN \"{AgentTaskName}\" /XML \"{xmlPath}\"",
                    TimeSpan.FromSeconds(8),
                    CancellationToken.None,
                    logNonZeroExitAsError: false).ConfigureAwait(false);
            if (!result.Success)
            {
                LogService.Error("lianli", "Fan agent scheduled task registration failed: " +
                    (result.StdErr.Length > 0 ? result.StdErr : result.StdOut));
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            LogService.Error("lianli", "Fan agent scheduled task registration failed", ex);
            return false;
        }
    }

    public static void EnsureStartupAgentRegistered()
    {
        if (!LianLiSlInfinityService.Detect().Present)
        {
            EnsureAiStartupAgentRegistered();
            return;
        }

        // Save() can run on the UI thread: only the cheap due/flight checks
        // belong here. Task Scheduler COM, schtasks and HKCU maintenance must
        // execute off-thread and never block slider changes or navigation.
        long uptime = Environment.TickCount64;
        if (!StartupRegistrationDue(uptime,
                Volatile.Read(ref _nextStartupRegistrationCheckUptimeMs)))
            return;
        if (Interlocked.CompareExchange(ref _startupRegistrationCheckRunning, 1, 0) != 0)
            return;

        try
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await EnsureStartupAgentRegisteredCoreAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    LogService.Error("lianli", "Fan startup registration worker failed", ex);
                }
                finally
                {
                    Volatile.Write(ref _startupRegistrationCheckRunning, 0);
                }
            });
        }
        catch (Exception ex)
        {
            Volatile.Write(ref _startupRegistrationCheckRunning, 0);
            LogService.Error("lianli", "Fan startup registration dispatch failed", ex);
        }
    }

    public static void EnsureAiStartupAgentRegistered()
    {
        try
        {
            string exe = ResolveRuntimeHostPath();
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return;
            using RegistryKey? run = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            run?.SetValue(AiRunValueName, $"\"{exe}\" --ai-agent", RegistryValueKind.String);
        }
        catch (Exception ex)
        {
            LogService.Error("ai-system", "AI startup registration failed", ex);
        }
    }

    private static async Task EnsureStartupAgentRegisteredCoreAsync()
    {
        long uptime = Environment.TickCount64;
        if (!StartupRegistrationDue(uptime,
                Volatile.Read(ref _nextStartupRegistrationCheckUptimeMs)))
            return;

        string exe = ResolveRuntimeHostPath();
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return;

        await CleanupLegacyWatchdogTasksBestEffortAsync().ConfigureAwait(false);
        string protectedRuntimeHost = Path.Combine(
            AppContext.BaseDirectory,
            "SpankyhoOptimizer.RuntimeHost.exe");
        HardwareTelemetryBridgeService.EnsureRegisteredBestEffort(protectedRuntimeHost);

        bool taskReady = await EnsureFanAgentTaskRegisteredBestEffortAsync(exe).ConfigureAwait(false);
        using RegistryKey? run = Registry.CurrentUser.CreateSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
        if (taskReady)
            run?.DeleteValue(RunValueName, throwOnMissingValue: false);
        else
            run?.SetValue(RunValueName, $"\"{exe}\" --fan-agent", RegistryValueKind.String);
        run?.DeleteValue(WatchdogRunValueName, throwOnMissingValue: false);

        // Successful registration is stable; the fallback Run entry retries
        // sooner so a transient COM failure does not silently disable startup.
        long delayMs = taskReady ? 10 * 60_000L : 60_000L;
        Volatile.Write(ref _nextStartupRegistrationCheckUptimeMs,
            Environment.TickCount64 + delayMs);
    }

    private static bool TryReadAgentVersion(string path, out string version)
    {
        version = string.Empty;
        try
        {
            using var stream = new FileStream(path, FileMode.Open,
                FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length <= 0 || stream.Length > MaxAgentVersionBytes)
                return false;
            Span<byte> data = stackalloc byte[MaxAgentVersionBytes + 1];
            int count = 0;
            while (count < data.Length)
            {
                int read = stream.Read(data[count..]);
                if (read == 0) break;
                count += read;
            }
            if (count == 0 || count > MaxAgentVersionBytes)
                return false;
            for (int i = 0; i < count; i++)
                if (data[i] != '.' && (data[i] < '0' || data[i] > '9'))
                    return false;
            string text = System.Text.Encoding.ASCII.GetString(data[..count]);
            if (!Version.TryParse(text, out Version? parsed) ||
                parsed.ToString() != text)
                return false;
            version = text;
            return true;
        }
        catch (FileNotFoundException) { return true; }
        catch (DirectoryNotFoundException) { return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or System.Security.SecurityException)
        {
            return false;
        }
    }

    public static void EnsureAgentUpdated()
    {
        try
        {
            string currentVersion = typeof(FanProfileService).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
            if (!TryReadAgentVersion(AgentVersionPath, out string runningVersion))
                return;

            if (!FanAgentVersionPolicy.ShouldRequestUpdate(
                    currentVersion,
                    runningVersion))
            {
                return;
            }

            string? directory = Path.GetDirectoryName(AgentRestartRequestPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            File.WriteAllText(
                AgentRestartRequestPath,
                $"{currentVersion}|{DateTime.UtcNow:O}");

            LogService.Info(
                "lianli",
                $"FAN_AGENT_UPDATE_RESTART_REQUESTED old={runningVersion} new={currentVersion}");
        }
        catch (Exception ex)
        {
            LogService.Error("lianli", "Fan agent update restart request failed", ex);
        }
    }
}
