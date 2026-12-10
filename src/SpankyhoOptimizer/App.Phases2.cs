using System;
using System.Globalization;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private async Task LaunchCoreAsyncPhase2(string startupCorrelationId, string[] cli)
    {
        if (HasArg(cli, "--automatic-update-popup"))
        {
            string? manifestArgument = Array.Find(cli, x => x.StartsWith("--automatic-update-popup-manifest=", StringComparison.Ordinal));
            AppUpdateManifest? manifest;
            if (manifestArgument != null)
                manifest = AppUpdateService.DeserializePopupManifest(manifestArgument["--automatic-update-popup-manifest=".Length..]);
            else
            {
                AppUpdateCheck check = await AppUpdateService.CheckOfficialGithubAsync(_lifetimeCts.Token);
                manifest = check.Available ? check.Manifest : null;
            }
            if (manifest == null)
            {
                Environment.Exit(2);
                return;
            }
            // PID procesu, který popup pustil: instalátor má nechat doběhnout
            // aplikaci držící soubory, ne popup, který sám čeká na instalátor.
            int popupSourcePid = 0;
            string? sourceArgument = Array.Find(cli, x => x.StartsWith("--automatic-update-popup-source=", StringComparison.Ordinal));
            if (sourceArgument != null &&
                !int.TryParse(sourceArgument["--automatic-update-popup-source=".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out popupSourcePid))
                popupSourcePid = 0;
            bool completed = await MainWindow.RunAutomaticAppUpdatePopupAsync(manifest, 0, popupSourcePid);
            Environment.Exit(completed ? 0 : 1);
            return;
        }

        if (HasArg(cli, "--fan-agent"))
        {
            await FanProfileService.RunAgentAsync();
            Environment.Exit(0);
            return;
        }

        await LaunchCoreAsyncPhase(startupCorrelationId, cli);
    }
}
