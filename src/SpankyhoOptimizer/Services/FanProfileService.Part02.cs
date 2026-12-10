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
    private static string TryResolveInstalledMainAppPath()
    {
        const string uninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\SpankyhoOptimizer";

        foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using RegistryKey? uninstall = root.OpenSubKey(uninstallPath);
                string location = Environment.ExpandEnvironmentVariables(
                    uninstall?.GetValue("InstallLocation")?.ToString() ?? string.Empty).Trim().Trim('"');
                string candidate = Path.Combine(location, "SpankyhoOptimizer.exe");
                if (!string.IsNullOrWhiteSpace(location) && File.Exists(candidate))
                    return candidate;
            }
            catch
            {
                // Registry access is only a fallback for opening the existing app.
            }
        }

        return string.Empty;
    }

    private static bool IsCurrentProcessElevated()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static async Task CleanupLegacyWatchdogTasksBestEffortAsync()
    {
        if (!LegacyWatchdogCleanupPolicy.ShouldAttempt(IsCurrentProcessElevated()))
            return;

        string[] taskNames =
        {
            "SpankyhoOptimizer-FanAgent-Watchdog",
            "SpankyhoOptimizer-RuntimeHost-Watchdog",
            "SpankyhoOptimizer-RuntimeHost-Watchdog-User"
        };

        foreach (string taskName in taskNames)
        {
            try
            {
                // The native delete folds the wide read-absence set into zero.
                // Only the narrow XML absence verdict confirms cleanup.
                if (RustNativeCore.TryDeleteTask(taskName, out int deleteCode) && deleteCode == 0 &&
                    TaskSchedulerComService.TryGetTaskXml(taskName) is null)
                    continue;

                _ = await ProcessRunner.RunAsync(
                        "schtasks.exe",
                        $"/Delete /TN \"{taskName}\" /F",
                        TimeSpan.FromSeconds(3),
                        CancellationToken.None,
                        logNonZeroExitAsError: false).ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    internal static string BuildFanAgentTaskXml(string exe, string userSid)
    {
        string command = SecurityElement.Escape(Path.GetFullPath(exe)) ?? exe;
        string sid = SecurityElement.Escape(userSid) ?? userSid;
        return $"""
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <RegistrationInfo><Description>Spankyho Optimizer fan/AI tray agent</Description></RegistrationInfo>
  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{sid}</UserId><Delay>PT3S</Delay></LogonTrigger></Triggers>
  <Principals><Principal id="Author"><UserId>{sid}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>true</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <RestartOnFailure><Count>3</Count><Interval>PT1M</Interval></RestartOnFailure>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context="Author"><Exec><Command>{command}</Command><Arguments>--fan-agent</Arguments></Exec></Actions>
</Task>
""";
    }

    // Stejný čtenář slouží před registrací i po ní: nulový HRESULT neznamená,
    // že úloha v plánu je — po zápisu se musí vrátit tentýž znak.
    private static bool FanAgentTaskPresent(string taskPath, string exe)
    {
        string? xml = TaskSchedulerComService.TryGetTaskXml(taskPath);
        return !string.IsNullOrWhiteSpace(xml) &&
            xml.Contains(Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase) &&
            xml.Contains("--fan-agent", StringComparison.OrdinalIgnoreCase) &&
            xml.Contains("RestartOnFailure", StringComparison.OrdinalIgnoreCase) &&
            xml.Contains("LogonTrigger", StringComparison.OrdinalIgnoreCase);
    }


}
