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

    private static async Task AnalyzePowerShellProfileAsync(
        List<ShellHealthFinding> list,
        CancellationToken token, string? testProfile = null)
    {
        string profile = testProfile ?? PowerShellCenterService.PowerShell7ProfilePath;
        if (!File.Exists(profile)) return;
        var info = new FileInfo(profile);
        // Content fingerprint also detects edits that preserve length and timestamp.
        // Large profiles bypass the cache rather than hashing unbounded data.
        string? hash = info.Length <= 1024 * 1024
            ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(profile)))
            : null;
        token.ThrowIfCancellationRequested();
        bool persistentEligible = testProfile == null && hash != null;
        string parserIdentity = persistentEligible ? GetProfileParserIdentity() : string.Empty;
        ProfileSyntaxDiskSnapshot? diskSnapshot = null;
        bool needDiskRead;
        lock (ProfileAnalysisLock)
        {
            bool current = string.Equals(_profileAnalysisFile, profile, StringComparison.OrdinalIgnoreCase) &&
                _profileAnalysisLength == info.Length && _profileAnalysisModified == info.LastWriteTimeUtc &&
                hash != null && hash == _profileAnalysisHash &&
                (!persistentEligible || _profileAnalysisParserIdentity == parserIdentity);
            needDiskRead = !current ||
                (!(_profileAnalysisCached && DateTime.UtcNow - _profileAnalysisCachedAt < TimeSpan.FromMinutes(2)) &&
                 _profileAnalysisInFlight is not { IsCompleted: false });
        }
        if (persistentEligible && needDiskRead)
            _ = UserScopedCacheService.TryRead(
                ProfileSyntaxPersistentKey, ProfileSyntaxPersistentTtl, out diskSnapshot);
        Task<string?> analysis;
        lock (ProfileAnalysisLock)
        {
            bool sameFile = string.Equals(_profileAnalysisFile, profile, StringComparison.OrdinalIgnoreCase) &&
                _profileAnalysisLength == info.Length && _profileAnalysisModified == info.LastWriteTimeUtc &&
                hash != null && hash == _profileAnalysisHash &&
                (!persistentEligible || _profileAnalysisParserIdentity == parserIdentity);
            if (sameFile && _profileAnalysisCached && DateTime.UtcNow - _profileAnalysisCachedAt < TimeSpan.FromMinutes(2))
            {
                analysis = Task.FromResult(_profileAnalysisError);
            }
            else if (sameFile && _profileAnalysisInFlight is { IsCompleted: false })
            {
                analysis = _profileAnalysisInFlight;
            }
            else if (hash != null &&
                ReusableProfileSnapshot(diskSnapshot, profile, hash, parserIdentity))
            {
                _profileAnalysisFile = profile;
                _profileAnalysisLength = info.Length;
                _profileAnalysisModified = info.LastWriteTimeUtc;
                _profileAnalysisHash = hash;
                _profileAnalysisParserIdentity = parserIdentity;
                _profileAnalysisError = diskSnapshot!.Error;
                _profileAnalysisCachedAt = DateTime.UtcNow;
                _profileAnalysisCached = true;
                _profileAnalysisInFlight = null;
                analysis = Task.FromResult(diskSnapshot.Error);
                LogService.Info("performance", "PS_PROFILE_DISK_CACHE_HIT parserStarts=0");
            }
            else
            {
                _profileAnalysisFile = profile;
                _profileAnalysisLength = info.Length;
                _profileAnalysisModified = info.LastWriteTimeUtc;
                _profileAnalysisHash = hash;
                _profileAnalysisParserIdentity = parserIdentity;
                _profileAnalysisCached = false;
                analysis = ParsePowerShellProfileAsync(profile);
                _profileAnalysisInFlight = analysis;
                _ = CachePowerShellProfileResultAsync(analysis, profile, info.Length,
                    info.LastWriteTimeUtc, hash, persistentEligible ? parserIdentity : null);
            }
        }
        string? error = await analysis.WaitAsync(token).ConfigureAwait(false);
        if (error != null)
            list.Add(new ShellHealthFinding("PowerShell profile", "Error", error, false));
    }

    private static async Task CachePowerShellProfileResultAsync(Task<string?> analysis,
        string profile, long length, DateTime modified, string? hash, string? parserIdentity)
    {
        try
        {
            string? error = await analysis.ConfigureAwait(false);
            bool persist = false;
            lock (ProfileAnalysisLock)
            {
                if (ReferenceEquals(_profileAnalysisInFlight, analysis) &&
                    _profileAnalysisFile == profile && _profileAnalysisLength == length &&
                    _profileAnalysisModified == modified && _profileAnalysisHash == hash &&
                    (parserIdentity == null || _profileAnalysisParserIdentity == parserIdentity))
                {
                    _profileAnalysisError = error;
                    _profileAnalysisCachedAt = DateTime.UtcNow;
                    _profileAnalysisCached = true;
                    _profileAnalysisInFlight = null;
                    persist = parserIdentity != null && hash != null;
                }
            }
            // Never persist the result of a file edited while parsing. A
            // SHA-256 match and parser stamp are required at every cold read.
            if (persist && File.Exists(profile))
            {
                var current = new FileInfo(profile);
                if (current.Length == length && current.LastWriteTimeUtc == modified &&
                    current.Length <= 1024 * 1024 &&
                    Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                        await File.ReadAllBytesAsync(profile).ConfigureAwait(false))) == hash &&
                    GetProfileParserIdentity() == parserIdentity)
                    UserScopedCacheService.Write(ProfileSyntaxPersistentKey,
                        new ProfileSyntaxDiskSnapshot(profile, hash!, parserIdentity!, error));
            }
        }
        catch (Exception ex)
        {
            LogService.Info("powershell", "Profile syntax cache persistence skipped: " + ex.GetType().Name);
            lock (ProfileAnalysisLock)
                if (ReferenceEquals(_profileAnalysisInFlight, analysis))
                    _profileAnalysisInFlight = null;
        }
    }

    // Invoke the actual PowerShell parser in-process when the locally installed
    // PS7 automation assembly is available. This runs no profile instructions.
    private static bool TryParseProfileInProcess(string profile, out string? error)
    {
        error = null;
        string? assemblyPath = PowerShellSyntaxService.ResolveParserAssembly();
        if (assemblyPath is null) return false;
        try
        {
            var sw = Stopwatch.StartNew();
            long beforeMemory = GC.GetTotalMemory(false);
            bool available = PowerShellSyntaxService.TryParseInProcess(
                assemblyPath, profile, out error, "Profil obsahuje syntaktickou chybu.");
            if (available)
            {
                if (error is { Length: > 240 }) error = error[..240];
                LogService.Info("performance", "PS_PROFILE_INPROC ms=" + sw.Elapsed.TotalMilliseconds.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                    " managedDeltaBytes=" + (GC.GetTotalMemory(false) - beforeMemory));
            }
            return available;
        }
        catch (Exception ex)
        {
            LogService.Info("powershell", "In-process profile parser unavailable: " + ex.GetType().Name);
            return false;
        }
    }

    private static async Task<string?> ParsePowerShellProfileAsync(string profile)
    {
        Interlocked.Increment(ref _profileParseStarts);
        // Reflection + first-load PowerShell parser JIT can block 100+ ms.
        // This health check must never consume a UI dispatcher turn.
        var native = await Task.Run(() =>
        {
            bool available = TryParseProfileInProcess(profile, out string? parseError);
            return (available, parseError);
        }).ConfigureAwait(false);
        if (native.available)
            return native.parseError;
        string escaped = profile.Replace("'", "''");
        string script =
            "$t=$null;$e=$null;" +
            "[System.Management.Automation.Language.Parser]::ParseFile('" + escaped + "',[ref]$t,[ref]$e)|Out-Null;" +
            "if($e.Count -gt 0){$e|ForEach-Object{$_.Message};exit 9}";
        string exe = File.Exists(@"C:\Program Files\PowerShell\7\pwsh.exe")
            ? @"C:\Program Files\PowerShell\7\pwsh.exe"
            : "pwsh.exe";
        // EncodedCommand preserves literal profile paths (including quotes and Unicode)
        // rather than passing script source through Windows command-line quoting.
        string encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));
        Interlocked.Increment(ref _profileExternalStarts);
        var result = await ProcessRunner.RunAsync(
            exe, "-NoLogo -NoProfile -NonInteractive -EncodedCommand " + encoded,
            TimeSpan.FromSeconds(12), CancellationToken.None).ConfigureAwait(false);
        if (result.Success) return null;
        string message = (result.StdOut + " " + result.StdErr).Trim();
        if (message.Length > 240) message = message[..240];
        return string.IsNullOrWhiteSpace(message) ? "Profil obsahuje syntaktickou chybu." : message;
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
    }    private static string NormalizePathEntry(string entry) =>

        Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"'))
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static string ReadAutorun(RegistryKey root, string path)
    {
        try
        {
            using var key = root.OpenSubKey(path);
            return key?.GetValue("AutoRun")?.ToString() ?? string.Empty;
        }
        catch { return string.Empty; }
    }

    private static void BackupStringOnce(string name, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(BackupKeyPath, true)
            ?? throw new InvalidOperationException("Nelze vytvořit Shell Health backup.");
        if (key.GetValue(name + ".Saved") is int) return;
        key.SetValue(name + ".Saved", 1, RegistryValueKind.DWord);
        key.SetValue(name + ".Value", value ?? string.Empty, RegistryValueKind.String);
    }

    private static IEnumerable<string> TerminalSettingsPaths()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        yield return Path.Combine(local, @"Packages\Microsoft.WindowsTerminal_8wekyb3d8bbwe\LocalState\settings.json");
        yield return Path.Combine(local, @"Packages\Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe\LocalState\settings.json");
        yield return Path.Combine(local, @"Microsoft\Windows Terminal\settings.json");
    }
}
