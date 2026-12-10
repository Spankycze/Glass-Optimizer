using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class ShellHealthService
{
    private static void AnalyzeCmdAutorun(List<ShellHealthFinding> list)
    {
        if (RustNativeCore.TryProbeShellCmdAutorun(out bool bothSet, out bool userCustomNonClink))
        {
            if (bothSet)
                list.Add(new ShellHealthFinding(
                    "CMD AutoRun", "Warning",
                    "Je nastavený HKCU i HKLM AutoRun; příkazy se mohou řetězit a zpomalovat start CMD.",
                    false));
            if (userCustomNonClink)
                list.Add(new ShellHealthFinding(
                    "CMD AutoRun", "Info",
                    "HKCU AutoRun obsahuje vlastní příkaz mimo Clink; ponecháno beze změny.",
                    false));
            return;
        }
        string user = ReadAutorun(Registry.CurrentUser, CommandProcessorKeyPath);
        string machine = ReadAutorun(Registry.LocalMachine, @"SOFTWARE\Microsoft\Command Processor");
        if (!string.IsNullOrWhiteSpace(user) && !string.IsNullOrWhiteSpace(machine))
            list.Add(new ShellHealthFinding(
                "CMD AutoRun", "Warning",
                "Je nastavený HKCU i HKLM AutoRun; příkazy se mohou řetězit a zpomalovat start CMD.",
                false));
        if (!string.IsNullOrWhiteSpace(user) &&
            !user.Contains("clink", StringComparison.OrdinalIgnoreCase))
            list.Add(new ShellHealthFinding(
                "CMD AutoRun", "Info",
                "HKCU AutoRun obsahuje vlastní příkaz mimo Clink; ponecháno beze změny.",
                false));
    }

    internal static async Task RunProfileCacheSmokeAsync(CancellationToken token)
    {
        string path = Path.Combine(Path.GetTempPath(), "spanky-profile-cache-" + Guid.NewGuid().ToString("N") + ".ps1");
        var diskFixture = new ProfileSyntaxDiskSnapshot(path, "ABC", "parser-v1", "syntax");
        if (!ReusableProfileSnapshot(diskFixture, path, "ABC", "parser-v1") ||
            ReusableProfileSnapshot(diskFixture, path, "CHANGED", "parser-v1") ||
            ReusableProfileSnapshot(diskFixture, path, "ABC", "parser-v2") ||
            ReusableProfileSnapshot(diskFixture, path + ".other", "ABC", "parser-v1") ||
            ReusableProfileSnapshot(null, path, "ABC", "parser-v1"))
            throw new InvalidOperationException("Persistent PowerShell parser fingerprint validation failed.");
        try
        {
            await File.WriteAllTextAsync(path, "Write-Output 'first'", token).ConfigureAwait(false);
            var timestamp = File.GetLastWriteTimeUtc(path);
            int beforeExternal = Volatile.Read(ref _profileExternalStarts);
            int before = ProfileParseStartsForDiagnostics;
            var sw = Stopwatch.StartNew();
            var group = Enumerable.Range(0, 6).Select(_ =>
            {
                var findings = new List<ShellHealthFinding>();
                return AnalyzePowerShellProfileAsync(findings, token, path);
            }).ToArray();
            await Task.WhenAll(group).ConfigureAwait(false);
            int cold = ProfileParseStartsForDiagnostics - before;
            if (cold != 1) throw new InvalidOperationException("Concurrent profile scan spawned " + cold + " parsers, expected 1.");
            before = ProfileParseStartsForDiagnostics;
            await AnalyzePowerShellProfileAsync(new List<ShellHealthFinding>(), token, path).ConfigureAwait(false);
            int warm = ProfileParseStartsForDiagnostics - before;
            if (warm != 0) throw new InvalidOperationException("Warm profile scan started another parser.");
            await File.WriteAllTextAsync(path, "Write-Output 'other'", token).ConfigureAwait(false);
            File.SetLastWriteTimeUtc(path, timestamp);
            before = ProfileParseStartsForDiagnostics;
            await AnalyzePowerShellProfileAsync(new List<ShellHealthFinding>(), token, path).ConfigureAwait(false);
            int changed = ProfileParseStartsForDiagnostics - before;
            if (changed != 1) throw new InvalidOperationException("Same length/timestamp content edit did not invalidate cache.");
            int external = Volatile.Read(ref _profileExternalStarts) - beforeExternal;
            string automation = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell", "7", "System.Management.Automation.dll");
            if (File.Exists(automation) && external != 0)
                throw new InvalidOperationException("In-process parser was not used. externalStarts=" + external);
            LogService.Info("performance", "SHELL_PROFILE_CACHE_SMOKE_OK external=" + external + " cold=" + cold +
                " warm=" + warm + " changed=" + changed + " wallMs=" + sw.ElapsedMilliseconds);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }


    private static bool RepairTerminalJson()
    {
        bool changed = false;
        foreach (string path in TerminalSettingsPaths())
        {
            if (!File.Exists(path)) continue;
            try
            {
                using JsonDocument _ = JsonDocument.Parse(File.ReadAllText(path),
                    new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            }
            catch
            {
                string backup = path + ".shell-health.backup";
                if (!File.Exists(backup)) File.Copy(path, backup, false);
                File.WriteAllText(path, "{}");
                changed = true;
            }
        }
        return changed;
    }


}
