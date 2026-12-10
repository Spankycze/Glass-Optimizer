using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task<bool> DispatchIntegrationsTailAsync(string[] cli)
    {
        if (HasArg(cli, "--powershell-profile-transaction-smoke"))
        {
            try
            {
                ChrisTitusIntegrationService.RunStagingTransactionSmoke();
                LogService.Info("performance", "POWERSHELL_PROFILE_TRANSACTION_SMOKE_OK rollback=true commit=true configRollback=true noNetwork=true");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("POWERSHELL_PROFILE_TRANSACTION_SMOKE_FAIL", ex); Environment.Exit(96); }
            return true;
        }

        if (HasArg(cli, "--powershell-profile-update-smoke"))
        {
            try
            {
                string a = new string('a', 40);
                string b = new string('b', 40);
                if (!ChrisTitusIntegrationService.IsGitHubCommit(a) ||
                    ChrisTitusIntegrationService.IsGitHubCommit("main") ||
                    ChrisTitusIntegrationService.IsGitHubCommit(new string('z', 40)) ||
                    ChrisTitusIntegrationService.HasNewCommit(a, a.ToUpperInvariant()) ||
                    !ChrisTitusIntegrationService.HasNewCommit(a, b) ||
                    ChrisTitusIntegrationService.HasNewCommit("../bad", b) ||
                    !ChrisTitusIntegrationService.IsCurrentManagedInstallation(a, a.ToUpperInvariant(), true) ||
                    ChrisTitusIntegrationService.IsCurrentManagedInstallation(a, a, false) ||
                    ChrisTitusIntegrationService.IsCurrentManagedInstallation(a, b, true))
                     throw new InvalidOperationException("PowerShell Profile update SHA comparison invariant failed.");
                LogService.Info("performance", "POWERSHELL_PROFILE_UPDATE_SMOKE_OK pinnedSha=true compare=true independentChecks=true network=false");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("POWERSHELL_PROFILE_UPDATE_SMOKE_FAIL", ex); Environment.Exit(95); }
            return true;
        }

        if (HasArg(cli, "--spicetify-pinned-stage-smoke"))
        {
            try
            {
                bool shaValid = SpicetifyService.IsValidGitHubCommit(new string('a', 40)) &&
                    !SpicetifyService.IsValidGitHubCommit("main") &&
                    !SpicetifyService.IsValidGitHubCommit(new string('z', 40)) &&
                    !SpicetifyService.IsValidGitHubCommit("../malicious");
                bool scriptValid = SpicetifyService.IsValidMarketplaceInstaller(
                    System.Text.Encoding.UTF8.GetBytes("# valid sample install.ps1\n" + new string('x', 80))) &&
                    !SpicetifyService.IsValidMarketplaceInstaller(new byte[65]) &&
                    !SpicetifyService.IsValidMarketplaceInstaller(new byte[524289]) &&
                    !SpicetifyService.IsValidMarketplaceInstaller([1, 2, 3]);
                if (!shaValid || !scriptValid)
                    throw new InvalidOperationException("Pinned Marketplace script safety validation failed.");
                LogService.Info("performance", "SPICETIFY_PINNED_STAGE_SMOKE_OK sha=true sizeBounds=true nulReject=true network=false writes=false");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("SPICETIFY_PINNED_STAGE_SMOKE_FAIL", ex); Environment.Exit(94); }
            return true;
        }

        if (HasArg(cli, "--spicetify-status-smoke"))
        {
            try
            {
                await RunSpicetifyStatusSmokeCoreAsync();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("spicetify", "SPICETIFY_STATUS_SMOKE_FAIL", ex);
                Environment.Exit(64);
            }
            return true;
        }

        if (HasArg(cli, "--spicetify-marketplace-smoke"))
        {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(5));
                var status = await SpicetifyService.GetStatusAsync(cts.Token);
                if (!status.SpicetifyInstalled) throw new InvalidOperationException("Spicetify resolver did not find the installed CLI.");
                var result = await SpicetifyService.InstallMarketplaceAsync(cts.Token);
                if (!result.Success) throw new InvalidOperationException($"Marketplace install failed: {result.StdOut} {result.StdErr}");
                var after = await SpicetifyService.GetStatusAsync(cts.Token);
                if (!after.MarketplaceInstalled) throw new InvalidOperationException("Marketplace folder was not detected after install.");
                LogService.Info($"SPICETIFY_MARKETPLACE_SMOKE_OK version={after.Version}");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("SPICETIFY_MARKETPLACE_SMOKE_FAIL", ex); Environment.Exit(59); }
            return true;
        }
        return false;
    }
}

