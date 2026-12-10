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

internal static partial class ChrisTitusIntegrationService
{

    internal static async Task<string> InstallOrUpdatePowerShellProfileAsyncPhase(CancellationToken token, bool automatic)
    {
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
}
