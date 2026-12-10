using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> DispatchIntegrationsCoreAsync(string[] cli)
    {
        if (HasArg(cli, "--authenticode-smoke"))
        {
            try
            {
                LogService.Info("security", AuthenticodeVerifier.RunSmoke());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("security", "AUTHENTICODE_NATIVE_SMOKE_FAIL", ex);
                Environment.Exit(65);
            }
            return true;
        }

        if (HasArg(cli, "--powershell-status-cache-smoke"))
        {
            try
            {
                PowerShellCenterService.InvalidateStatusCache();
                int before = PowerShellCenterService.StatusProcessLoadsForDiagnostics;
                int inProcessBefore = PowerShellCenterService.StatusInProcessLoadsForDiagnostics;
                int nativeBefore = PowerShellCenterService.StatusNativeLoadsForDiagnostics;
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(45));
                var statusCalls = Enumerable.Range(0, 4)
                    .Select(_ => PowerShellCenterService.GetStatusAsync(cts.Token)).ToArray();
                var results = await Task.WhenAll(statusCalls);
                if ((PowerShellCenterService.StatusProcessLoadsForDiagnostics - before) +
                    (PowerShellCenterService.StatusInProcessLoadsForDiagnostics - inProcessBefore) +
                    (PowerShellCenterService.StatusNativeLoadsForDiagnostics - nativeBefore) != 1 ||
                    results.Any(x => x.PowerShellVersion is "" or "Missing"))
                    throw new InvalidOperationException("PowerShell status single-flight smoke failed.");
                _ = await PowerShellCenterService.GetStatusAsync(cts.Token);
                if (PowerShellCenterService.StatusProcessLoadsForDiagnostics - before +
                    PowerShellCenterService.StatusInProcessLoadsForDiagnostics - inProcessBefore +
                    PowerShellCenterService.StatusNativeLoadsForDiagnostics - nativeBefore != 1)
                    throw new InvalidOperationException("PowerShell status TTL cache missed.");

                int modulesBefore = PowerShellCenterService.ModulesProcessLoadsForDiagnostics;
                int modulesInProcessBefore = PowerShellCenterService.ModulesInProcessLoadsForDiagnostics;
                int modulesNativeBefore = PowerShellCenterService.ModulesNativeLoadsForDiagnostics;
                var moduleCalls = Enumerable.Range(0, 4)
                    .Select(_ => PowerShellCenterService.GetManagedModulesAsync(cts.Token)).ToArray();
                var moduleResults = await Task.WhenAll(moduleCalls);
                if ((PowerShellCenterService.ModulesProcessLoadsForDiagnostics - modulesBefore) +
                    (PowerShellCenterService.ModulesInProcessLoadsForDiagnostics - modulesInProcessBefore) +
                    (PowerShellCenterService.ModulesNativeLoadsForDiagnostics - modulesNativeBefore) != 1 ||
                    moduleResults.Any(x => x.Count < 5))
                    throw new InvalidOperationException("PowerShell module inventory single-flight smoke failed.");
                _ = await PowerShellCenterService.GetManagedModulesAsync(cts.Token);
                if (PowerShellCenterService.ModulesProcessLoadsForDiagnostics - modulesBefore +
                    PowerShellCenterService.ModulesInProcessLoadsForDiagnostics - modulesInProcessBefore +
                    PowerShellCenterService.ModulesNativeLoadsForDiagnostics - modulesNativeBefore != 1)
                    throw new InvalidOperationException("PowerShell modules TTL cache missed.");

                string temp = Path.Combine(Path.GetTempPath(), "SpankyHistory-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temp);
                try
                {
                    string path = Path.Combine(temp, "test-history.txt");
                    var original = Enumerable.Range(0, 14000)
                        .Select(i => i % 301 == 0 ? "" : "Get-Item -Path C:\\\\Test\\\\Folder" + (i % 13001))
                        .ToArray();
                    File.WriteAllLines(path, original, new System.Text.UTF8Encoding(false));
                    string[] expected = original.TakeLast(10000)
                        .Reverse().Where(x => !string.IsNullOrWhiteSpace(x))
                        .Distinct(StringComparer.Ordinal).Reverse().ToArray();
                    int result = PowerShellCenterService.CompactHistoryFile(path, minimumBytes: 0);
                    string[] actual = await File.ReadAllLinesAsync(path).ConfigureAwait(false);
                    if (result != expected.Length || !actual.SequenceEqual(expected) ||
                        Directory.GetFiles(temp).Length != 1)
                        throw new InvalidOperationException("Bounded PowerShell history compaction changed semantics.");
                    if (PowerShellCenterService.CompactHistoryFile(path, minimumBytes: long.MaxValue) != 0)
                        throw new InvalidOperationException("PowerShell history size gate failed.");
                }
                finally { Directory.Delete(temp, recursive: true); }
                LogService.Info("performance", "POWERSHELL_STATUS_CACHE_SMOKE_OK requests=5 processStarts=1 boundedHistory=true userHistoryUntouched=true");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("POWERSHELL_STATUS_CACHE_SMOKE_FAIL", ex); Environment.Exit(98); }
            return true;
        }

        if (HasArg(cli, "--powershell-profile-auto-policy-smoke"))
        {
            try
            {
                DateTime now = DateTime.UtcNow;
                bool due = ChrisTitusIntegrationService.IsProfileAutoUpdateDue(true, true, now.AddHours(-25), now);
                bool initially = ChrisTitusIntegrationService.IsProfileAutoUpdateDue(true, true, default, now);
                bool disabled = ChrisTitusIntegrationService.IsProfileAutoUpdateDue(false, true, default, now);
                bool noUpdate = ChrisTitusIntegrationService.IsProfileAutoUpdateDue(true, false, default, now);
                bool throttled = ChrisTitusIntegrationService.IsProfileAutoUpdateDue(true, true, now.AddHours(-12), now);
                if (!due || !initially || disabled || noUpdate || throttled)
                    throw new InvalidOperationException("Automatic integration update policy invariants failed.");
                LogService.Info("performance", "POWERSHELL_PROFILE_AUTO_POLICY_SMOKE_OK optIn=true backoff24h=true noWrites=true");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("POWERSHELL_PROFILE_AUTO_POLICY_SMOKE_FAIL", ex); Environment.Exit(97); }
            return true;
        }
        return false;
    }
}

