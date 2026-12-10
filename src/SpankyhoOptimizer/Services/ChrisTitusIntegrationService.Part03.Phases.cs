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

    internal static async Task RunOptInProfileAutoUpdateAsyncPhase(bool profileUpdate, CancellationToken token, bool profileEnabled)
    {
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
}
