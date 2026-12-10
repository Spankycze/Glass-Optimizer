using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task ShowUpstreamSourcesBuildPhaseAsync(string[] statuses)
    {
        var current = UpstreamSourceUpdateService.ReadCachedStatuses();
        var root = new StackPanel { Spacing = 9 };

        bool HasError(UpstreamSourceStatus item) =>
            statuses.Any(x => x.StartsWith(item.Name + ":", StringComparison.OrdinalIgnoreCase));
        int failed = current.Count(HasError);
        int missing = current.Count(x => !HasError(x) && (!x.UpdateDownloaded || x.Commit == "-"));
        int ready = current.Count - missing - failed;
        root.Children.Add(new TextBlock
        {
            Text = $"Ověřené archivy: {ready}/{current.Count}  •  neověřeno/chybí: {missing}  •  chyby: {failed}",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = failed > 0 ? WarningBrush() : SuccessBrush(),
            TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap
        });

        var autoCheck = new ToggleSwitch { Header = "Automaticky kontrolovat aktualizace zdrojů", IsOn = UpstreamSourceUpdateService.AutoCheckEnabled, OnContent = "Zapnuto", OffContent = "Vypnuto" };
        NormalizeToggleAppearance(autoCheck);
        autoCheck.Toggled += (_, _) => SafeTaskService.Forget(
            ApplyVerifiedImmediateToggleAsync(autoCheck, UpstreamSourceUpdateService.SetAutoCheckEnabled,
                () => UpstreamSourceUpdateService.AutoCheckEnabled, "upstream", "Automatická kontrola zdrojů"),
            "upstream", "Verified upstream auto-check toggle");
        root.Children.Add(autoCheck);
        foreach (var item in current)
        {
            string sha = item.Commit == "-" ? "-" : item.Commit[..Math.Min(10, item.Commit.Length)];
            string checkedAt = item.LastCheckedUtc?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "nikdy";
            string updatedAt = item.LastUpdatedUtc?.ToLocalTime().ToString("dd.MM.yyyy HH:mm") ?? "nikdy";
            string? error = statuses.FirstOrDefault(x => x.StartsWith(item.Name + ":", StringComparison.OrdinalIgnoreCase));
            string state = error != null ? "CHYBA" : item.NewerSourceAvailable ? "NOVĚJŠÍ ZDROJE" : !item.UpdateDownloaded ? "KOPIE NEOVĚŘENA / CHYBÍ" : "ARCHIV OVĚŘEN";
            string detail = error != null
                ? error
                                : $"Stažený commit {sha}  •  kontrola {checkedAt}  •  archiv {updatedAt}\n" +
                  $"Poslední zjištěný commit: {item.LatestCommit}\n" +
                  $"Způsob integrace: {item.IntegrationMode}\n{UpstreamUpdatePolicy.IntegrationDetail(item.Id)}\n" +
                  $"Aktivní verze: {UpstreamUpdatePolicy.ActiveRevision(item.Id)}";
            root.Children.Add(new TextBlock
            {
                Text = $"{item.Name}  •  {state}\n{detail}",
                FontWeight = FontWeights.SemiBold,
                Foreground = error != null ? WarningBrush() : item.UpdateDownloaded ? SuccessBrush() : TextSecondaryBrush(),
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap
            });
        }
        await ShowStyledContentAsync("Source Auto-Updater", $"Sleduji {current.Count} GitHub zdrojů. Stažený archiv není nainstalovaný program. WinUtil poskytuje ověřená data pro podporované služby; ostatní komponenty mají vlastní integrační cestu popsanou níže. Automatická kontrola při startu má hodinový odstup; ruční kontrola je okamžitá. Upstream kód se při kontrole nespouští.", root, "Zavřít");
    }
}

