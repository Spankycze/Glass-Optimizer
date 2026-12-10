using System.Threading.Tasks;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task<bool> PrewarmDriverGatePhaseAsync()
    {
        if (_driverUiFactoryPrewarmed) return true;

        // Give navigation its first second without unrelated WinUI factory
        // work. If the user already moved off Overview, do not warm drivers
        // behind the active page or block its first render.
        try { await Task.Delay(1000, _windowLifetimeCts.Token).ConfigureAwait(false); }
        catch (System.OperationCanceledException) { return true; }
        if (_driverUiFactoryPrewarmed || _section != "overview") return true;

        if (!await RunLowPriorityCommonControlPrewarmStageAsync("drivers-rows", () =>
        {
            PrewarmDriverRowsCache();
        }).ConfigureAwait(false)) return true;
        if (_section != "overview" || _windowLifetimeCts.IsCancellationRequested) return true;
        return false;
    }

    private void PrewarmDriverShellPhase()
    {
            var actions = new Microsoft.UI.Xaml.Controls.StackPanel
            {
                Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal,
                Spacing = 8
            };
            actions.Children.Add(PrimaryQuickButton("Prewarm", () => Task.CompletedTask));
            _ = BuildSectionHero(
                "components",
                "DRIVER TWEAKS",
                "Ovladače",
                "Legacy a volitelné systémové ovladače",
                actions);

            var advisorBody = new Microsoft.UI.Xaml.Controls.StackPanel { Spacing = 7 };
            advisorBody.Children.Add(new Microsoft.UI.Xaml.Controls.TextBlock
            {
                Text = "Prewarm Advisor",
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = TextPrimaryBrush()
            });
            advisorBody.Children.Add(new Microsoft.UI.Xaml.Controls.TextBlock
            {
                Text = "HW-aware driver advisor factory prewarm",
                Foreground = TextSecondaryBrush(),
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap
            });
            var advisorActions = new Microsoft.UI.Xaml.Controls.StackPanel
            {
                Orientation = Microsoft.UI.Xaml.Controls.Orientation.Horizontal,
                Spacing = 8
            };
            advisorActions.Children.Add(PrimaryQuickButton("Prewarm", () => Task.CompletedTask));
            advisorBody.Children.Add(advisorActions);
            _ = BuildSectionSurface(
                "components",
                "HW-aware Advisor",
                "Služby • ovladače • tasky podle toho, co reálně používáš",
                advisorBody);

            _ = BuildPageSummaryStrip(
                ("Recommended", "0", "SpankyInfoBrush"),
                ("Načteno", "0/25", "SpankyInfoBrush"),
                ("Optimalizováno", "0", "SpankySuccessBrush"),
                ("Protected", "0", "SpankyWarningBrush"));

            var legacy = new Microsoft.UI.Xaml.Controls.StackPanel { Spacing = 7 };
            legacy.Children.Add(new Microsoft.UI.Xaml.Controls.TextBlock
            {
                Text = "RECOMMENDED 0 • UNSAFE 0 • ALREADY OPTIMIZED 0 • PROTECTED 0 • STAV 0/25",
                FontSize = 12.5,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = TextPrimaryBrush(),
                TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap
            });
            _ = BuildSectionSurface(
                "components",
                "Volitelné legacy drivery",
                "Všechny možnosti jsou dostupné hned; vizuální řádky se vytváří jen podle potřeby.",
                legacy);
    }
}

