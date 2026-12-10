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


    internal static bool IsGitHubCommit(string? sha) =>
        RustNativeCore.TryUpstreamIsValidCommitSha(sha, out bool nativeValid)
            ? nativeValid
            : sha is { Length: 40 } && sha.All(Uri.IsHexDigit);


}
