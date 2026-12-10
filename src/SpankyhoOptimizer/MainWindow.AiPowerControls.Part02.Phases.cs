using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private bool TryUpdateAiPowerLiveView(AiPowerLiveView? previous, StackPanel host, bool toggleEnabled, bool aiControlsPower, string statusText, string pressureText, bool hasPressure, bool pressureWarning, bool detailsFresh, AdaptivePowerRuntimeStatus? runtime)
    {
        if (previous is not null &&
            AiPowerCompactLivePolicy.CanReuse(
                ReferenceEquals(previous.Host, host),
                host.Children.Count > 0,
                previous.ToggleEnabled == toggleEnabled,
                previous.Disclosure.IsExpanded,
                previous.IsDetailsLoading(), previous.IsDetailsLoaded(),
                detailsFresh))
        {
            previous.Status.Text = statusText;
            previous.Status.Foreground = aiControlsPower ? SuccessBrush() : TextSecondaryBrush();
            previous.Pressure.Text = pressureText;
            previous.Pressure.Visibility = hasPressure ? Visibility.Visible : Visibility.Collapsed;
            previous.Pressure.Foreground = pressureWarning ? WarningBrush() : TextSecondaryBrush();
            // Only a successfully rendered detail block is evidence.
            // Never overwrite "Loading..." or a retry/error state.
            if (previous.IsDetailsLoaded() && !previous.IsDetailsLoading() &&
                previous.Disclosure.Content is StackPanel currentDetails &&
                currentDetails.Children.Count > 0 &&
                currentDetails.Children[0] is TextBlock evidence)
            {
                evidence.Text = AiPowerEvidenceText(runtime?.EppEvidence);
            }
            _aiPowerControlsLastRefreshUtc = DateTime.UtcNow;
            return true;
        }
        return false;
    }

    private void BuildAiPowerControlsPanel(StackPanel host, int generation, CancellationToken token, bool toggleEnabled, bool aiControlsPower, string statusText, string pressureText, bool hasPressure, bool pressureWarning, AdaptivePowerRuntimeStatus? runtime)
    {
        var panel = new StackPanel { Spacing = 5 };
        panel.Children.Add(BuildRuntimeToggleRow(
            "Automatické řízení přes AI",
            "FanAgent řídí aktivní Spankyho plán i po zavření okna. AI používá výkonový profil jen při zapnutí a změny ověřuje s možností obnovení.",
            toggleEnabled,
            enabled => SaveAiScopeAsync(c => c with { PowerPlanEnabled = enabled }, enabled)));

        var statusBlock = new TextBlock
        {
            Text = statusText,
            Foreground = aiControlsPower ? SuccessBrush() : TextSecondaryBrush(),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        panel.Children.Add(statusBlock);
        var pressureBlock = new TextBlock
        {
            Text = pressureText,
            Visibility = hasPressure ? Visibility.Visible : Visibility.Collapsed,
            Foreground = pressureWarning ? WarningBrush() : TextSecondaryBrush(),
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 1,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        panel.Children.Add(pressureBlock);
        // Optional managed-power/system details are fetched only when
        // the user expands the existing compact panel, not on each
        // sidebar reattach or 3-second cached refresh.
        var details = new StackPanel { Spacing = 5 };
        var disclosure = new Expander
        {
            Header = "Podrobnosti AI Power Plan",
            IsExpanded = _aiPowerControlsRefreshState.DetailsExpanded,
            Content = details
        };
        _aiPowerControlsRefreshState.ActivateDisclosure(disclosure);
        bool detailsLoading = false;
        bool detailsLoaded = false;
        void LoadExpandedDetails()
        {
            bool current = generation == _navigationGeneration &&
                _section == "power" &&
                ReferenceEquals(host, _aiPowerControlsHost) &&
                !token.IsCancellationRequested;
            if (!AiPowerDetailsLoadPolicy.ShouldLoad(
                disclosure.IsExpanded,
                _aiPowerControlsRefreshState.IsActiveDisclosure(disclosure),
                detailsLoading, detailsLoaded, current)) return;

            // A just-loaded expanded panel need not resample managed
            // registry/power settings on every rapid 3s redraw.
            if (_aiPowerDetailsSnapshotCache.TryGet(
                _powerSummarySnapshot?.ActiveGuid, DateTime.UtcNow, out var cached))
            {
                RenderAiPowerDetails(details, cached!, runtime?.EppEvidence);
                detailsLoaded = true;
                SchedulePageScrollPolicyRefresh();
                return;
            }

            detailsLoading = true;
            details.Children.Clear();
            details.Children.Add(new TextBlock
            {
                Text = "Načítám podrobnosti…",
                FontSize = 11,
                Foreground = TextSecondaryBrush()
            });
            SafeTaskService.Forget(
                LoadAiPowerDetailsAsync(host, disclosure, details, generation, runtime?.EppEvidence, token,
                    success =>
                    {
                        detailsLoading = false;
                        detailsLoaded = success;
                    }),
                "ai-runtime", "Read expanded AI power details");
        }
        disclosure.RegisterPropertyChangedCallback(
            Expander.IsExpandedProperty,
            (sender, _) =>
            {
                if (_aiPowerControlsRefreshState.TryUpdateDisclosure(
                    sender, ((Expander)sender).IsExpanded))
                    LoadExpandedDetails();
            });
        panel.Children.Add(disclosure);
        _aiPowerLiveView = new AiPowerLiveView(host, toggleEnabled,
            statusBlock, pressureBlock, disclosure,
            () => detailsLoading, () => detailsLoaded);
        host.Children.Clear();
        host.Children.Add(BuildSectionSurface("power", "AI Power Plan", "Automatický režim i ruční volby na jednom místě.", panel));
        LoadExpandedDetails();
        if (ReferenceEquals(host, _aiPowerControlsHost))
            _aiPowerControlsLastRefreshUtc = DateTime.UtcNow;
        SchedulePageScrollPolicyRefresh();
    }
}

