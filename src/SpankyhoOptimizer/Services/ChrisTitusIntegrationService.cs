using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using Microsoft.Win32;
using System.Linq;
using System.Net.Http;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed record ChrisTitusIntegrationStatus(
    bool Installed,
    string Commit,
    string Detail,
    bool BackupAvailable);

internal static partial class ChrisTitusIntegrationService
{
    private const string ProfileOwner = "ChrisTitusTech";
    private const string ProfileRepo = "powershell-profile";
    private static readonly HttpClient Client = CreateClient();
    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SpankyhoOptimizer", "Integrations");
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly SemaphoreSlim UpdateCheckGate = new(1, 1);
    private static readonly SemaphoreSlim AutoUpdateGate = new(1, 1);
    private const string AutoUpdateKey = @"Software\SpankyhoOptimizer\Integrations";
    private const string ProfileAutoFlag = "ProfileAutoUpdate";
    private static DateTime _updateCheckUtc;
    private static TimeSpan _updateCheckTtl = TimeSpan.FromMinutes(30);
    private static bool _profileUpdateAvailable;

    // Explicit opt-in only, persisted per Windows user. No background writes
    // occur until the user enables the corresponding integration in the UI.
    internal static bool GetProfileAutoUpdateEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(AutoUpdateKey);
        return (key?.GetValue(ProfileAutoFlag) as int?) == 1;
    }

    internal static void SetProfileAutoUpdateEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(AutoUpdateKey) ??
            throw new InvalidOperationException("Nelze uložit nastavení aktualizací.");
        key.SetValue(ProfileAutoFlag, enabled ? 1 : 0, RegistryValueKind.DWord);
        if (enabled) key.DeleteValue("ProfileLastAutoAttemptUtc", false);
    }

    private static string ProfileRepoRoot => Path.Combine(Root, ProfileRepo);
    private static string PowerShellProfilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "PowerShell", "Microsoft.PowerShell_profile.ps1");
    private static string PwshPath => File.Exists(@"C:\Program Files\PowerShell\7\pwsh.exe")
        ? @"C:\Program Files\PowerShell\7\pwsh.exe"
        : "powershell.exe";

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SpankyhoOptimizer/ChrisTitusIntegration");
        return client;
    }

    internal static ChrisTitusIntegrationStatus GetPowerShellProfileStatus()
    {
        string sha = ReadInstalledCommit(ProfileRepoRoot);
        bool installed = File.Exists(PowerShellProfilePath) && sha.Length > 0;
        bool backup = Directory.Exists(Path.GetDirectoryName(PowerShellProfilePath)!) &&
            Directory.GetFiles(Path.GetDirectoryName(PowerShellProfilePath)!, "oldprofile-*.ps1")
                .Length > 0;
        string detail = installed
            ? $"Profil aktivní • source {ShortSha(sha)}"
            : File.Exists(PowerShellProfilePath)
                ? "PowerShell profil existuje, ale není spravovaný touto integrací."
                : "Chris Titus PowerShell profil není nainstalovaný.";
        return new(installed, sha, detail, backup);
    }

    private sealed class AutoUpdateDeferredException(string reason) : Exception(reason);

    internal static async Task<string> InstallOrUpdatePowerShellProfileAsync(CancellationToken token, bool automatic = false)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            string sha = await GetMainCommitAsync(ProfileOwner, ProfileRepo, token).ConfigureAwait(false);
            if (IsCurrentManagedInstallation(ReadInstalledCommit(ProfileRepoRoot), sha,
                File.Exists(PowerShellProfilePath)))
                return "PowerShell Profile již používá aktuální verzi • " + ShortSha(sha);
            EnsureAdministrator("Chris Titus PowerShell Profile");
            using var stage = await StageImmutableRepoAsync(
                ProfileOwner, ProfileRepo, sha, "setup.ps1", ProfileRepoRoot, token).ConfigureAwait(false);
            string script = Path.Combine(stage.RootPath, "setup.ps1");
            using var profileSnapshot = new UserFileSnapshot(PowerShellProfilePath);
            if (automatic && !GetProfileAutoUpdateEnabled())
                throw new AutoUpdateDeferredException("PowerShell Profile auto-update was disabled during download.");
            ProcessResult result = await RunPowerShellFileAsync(script, string.Empty, TimeSpan.FromMinutes(15), token)
                .ConfigureAwait(false);
            EnsureSuccess(result, "Chris Titus PowerShell Profile installer");
            if (!File.Exists(PowerShellProfilePath))
                throw new InvalidOperationException("Installer skončil bez chyby, ale PowerShell 7 profil nebyl nalezen.");
            WriteInstalledCommit(stage.RootPath, sha);
            profileSnapshot.Commit();
            stage.Commit(); // Only discard the previous repo after successful install and read-back.
            _updateCheckUtc = default; // Force fresh upstream check after successful install/update.
            return $"PowerShell Profile nainstalován/aktualizován • {ShortSha(sha)}";
        }
        finally
        {
            Gate.Release();
        }
    }
    internal static async Task<string> RestoreLatestPowerShellProfileBackupAsync(CancellationToken token)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            string? dir = Path.GetDirectoryName(PowerShellProfilePath);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                throw new InvalidOperationException("Složka PowerShell profilu neexistuje.");

            string? latest = Directory.GetFiles(dir, "oldprofile-*.ps1")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (latest == null)
                throw new InvalidOperationException("Nebyla nalezena žádná záloha oldprofile-*.ps1.");

            Directory.CreateDirectory(dir);
            File.Copy(latest, PowerShellProfilePath, true);
            return "Obnovena záloha: " + Path.GetFileName(latest);
        }
        finally
        {
            Gate.Release();
        }
    }

    internal static void OpenPowerShellProfileSource() =>
        ProcessRunner.Open("https://github.com/ChrisTitusTech/powershell-profile");

    // Update checks use the GitHub API directly, with no powershell.exe/pwsh.exe process.
    // Installation is deliberately kept on the verified upstream-script path.
    internal static async Task<bool> CheckForProfileUpdateAsync(CancellationToken token)
    {
        await UpdateCheckGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            DateTime now = DateTime.UtcNow;
            if (now >= _updateCheckUtc && now - _updateCheckUtc < _updateCheckTtl)
                return _profileUpdateAvailable;
            string profileLocal = ReadInstalledCommit(ProfileRepoRoot);
            var profile = await CheckOneUpdateAsync(ProfileOwner, ProfileRepo, profileLocal, token).ConfigureAwait(false);
            _profileUpdateAvailable = profile.UpdateAvailable;
            _updateCheckTtl = profile.Success
                ? TimeSpan.FromMinutes(30) : TimeSpan.FromMinutes(2);
            _updateCheckUtc = DateTime.UtcNow;
            return _profileUpdateAvailable;
        }
        finally { UpdateCheckGate.Release(); }
    }

    internal static bool IsGitHubCommit(string? sha) =>
        RustNativeCore.TryUpstreamIsValidCommitSha(sha, out bool nativeValid)
            ? nativeValid
            : sha is { Length: 40 } && sha.All(Uri.IsHexDigit);

    internal static bool IsCurrentManagedInstallation(string? installedCommit, string? remoteCommit, bool healthy) =>
        RustNativeCore.TryUpstreamIsCurrentManagedInstall(installedCommit, remoteCommit, healthy, out bool nativeCurrent)
            ? nativeCurrent
            : healthy && IsGitHubCommit(installedCommit) && IsGitHubCommit(remoteCommit) &&
              string.Equals(installedCommit, remoteCommit, StringComparison.OrdinalIgnoreCase);

    internal static bool HasNewCommit(string? local, string? remote) =>
        RustNativeCore.TryUpstreamHasNewCommit(local, remote, out bool nativeNew)
            ? nativeNew
            : IsGitHubCommit(local) && IsGitHubCommit(remote) &&
              !string.Equals(local, remote, StringComparison.OrdinalIgnoreCase);

    internal static bool IsProfileAutoUpdateDue(bool enabled, bool updateAvailable, DateTime lastAttemptUtc, DateTime nowUtc) =>
        RustNativeCore.TryUpstreamIsAutoUpdateDue(enabled, updateAvailable, lastAttemptUtc, nowUtc, out bool nativeDue)
            ? nativeDue
            : enabled && updateAvailable &&
              (lastAttemptUtc == default || nowUtc < lastAttemptUtc ||
               nowUtc - lastAttemptUtc >= TimeSpan.FromHours(24));

    internal static string GetProfileAutoUpdateStatusLabel()
    {
        if (!GetProfileAutoUpdateEnabled()) return "Auto-update: vypnuto";
        DateTime last = LastAutoUpdateAttempt();
        string outcome;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AutoUpdateKey);
            outcome = key?.GetValue("ProfileAutoResult") as string ?? "neznámý výsledek";
        }
        catch { outcome = "stav není dostupný"; }
        if (last == default)
            return "Auto-update: zapnuto • " +
                (outcome.StartsWith("odloženo", StringComparison.OrdinalIgnoreCase)
                    ? outcome : "zatím neproběhl pokus");
        return "Auto-update: zapnuto • " + last.ToLocalTime().ToString("dd.MM. HH:mm") +
            " • " + outcome;
    }

    private static void SaveAutoUpdateResult(string status)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(AutoUpdateKey);
            key?.SetValue("ProfileAutoResult", status, RegistryValueKind.String);
        }
        catch (Exception ex)
        {
            LogService.Info("integrations", "Auto-update result write unavailable: " + ex.Message);
        }
    }

    private static DateTime LastAutoUpdateAttempt()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AutoUpdateKey);
            object? value = key?.GetValue("ProfileLastAutoAttemptUtc");
            long ticks = Convert.ToInt64(value ?? 0L);
            return ticks > DateTime.MinValue.Ticks && ticks <= DateTime.MaxValue.Ticks
                ? new DateTime(ticks, DateTimeKind.Utc) : default;
        }
        catch { return default; }
    }

    private static void ClearAutoUpdateAttempt()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AutoUpdateKey, writable: true);
            key?.DeleteValue("ProfileLastAutoAttemptUtc", false);
        }
        catch (Exception ex) { LogService.Info("integrations", "Auto-update deferral write: " + ex.Message); }
    }

    private static void SaveAutoUpdateAttempt()
    {
        using var key = Registry.CurrentUser.CreateSubKey(AutoUpdateKey) ??
            throw new InvalidOperationException("Nelze uložit čas poslední aktualizace.");
        key.SetValue("ProfileLastAutoAttemptUtc", DateTime.UtcNow.Ticks, RegistryValueKind.QWord);
    }

    internal static async Task RunOptInProfileAutoUpdateAsync(bool profileUpdate, CancellationToken token)
    {
        bool profileEnabled = GetProfileAutoUpdateEnabled();
        if (!profileEnabled) return;
        await AutoUpdateGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (GetProfileAutoUpdateEnabled() && IsProfileAutoUpdateDue(profileEnabled, profileUpdate, LastAutoUpdateAttempt(), DateTime.UtcNow))
            {
                using var identity = WindowsIdentity.GetCurrent();
                if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                    LogService.Info("integrations", "Profile auto-update deferred: requires administrator.");
                else
                {
                    SaveAutoUpdateAttempt();
                    try
                    {
                        string result = await InstallOrUpdatePowerShellProfileAsync(token, automatic: true).ConfigureAwait(false);
                        SaveAutoUpdateResult("úspěšná aktualizace");
                        LogService.Info("integrations", "PROFILE_AUTO_UPDATE_OK " + result);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (AutoUpdateDeferredException ex)
                    {
                        ClearAutoUpdateAttempt();
                        SaveAutoUpdateResult("odloženo");
                        LogService.Info("integrations", "Profile auto-update deferred: " + ex.Message);
                    }
                    catch (Exception ex)
                    {
                        SaveAutoUpdateResult("chyba aktualizace");
                        LogService.Error("integrations", "Profile automatic update failed; rollback requested", ex);
                    }
                }
            }

        }
        finally { AutoUpdateGate.Release(); }
    }

    private static async Task<(bool UpdateAvailable, bool Success)> CheckOneUpdateAsync(
        string owner, string repo, string installedCommit, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(installedCommit)) return (false, true);
        try
        {
            string latest = await GetMainCommitAsync(owner, repo, token).ConfigureAwait(false);
            return (HasNewCommit(installedCommit, latest), true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            LogService.Info("integrations", "GitHub commit check unavailable " + repo + ": " + ex.Message);
            return (false, false);
        }
    }

    private static async Task<string> GetMainCommitAsync(
        string owner,
        string repo,
        CancellationToken token)
    {
        string url = $"https://api.github.com/repos/{owner}/{repo}/commits/main";
        using HttpResponseMessage response = await Client.GetAsync(url, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using Stream body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using JsonDocument json = await JsonDocument.ParseAsync(body, cancellationToken: token).ConfigureAwait(false);
        string? sha = json.RootElement.GetProperty("sha").GetString();
        if (!IsGitHubCommit(sha))
            throw new InvalidDataException($"GitHub nevrátil platný 40znakový commit pro {owner}/{repo}.");
        return sha.Trim();
    }
}
