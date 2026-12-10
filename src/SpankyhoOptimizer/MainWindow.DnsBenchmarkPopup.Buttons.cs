using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildDnsPopupButtons(DnsBenchmarkPopupState state)
    {
        state.Actions = DialogActions();
        state.CancelButton = StyledDialogButton("Zrušit", false, () =>
        {
            DnsClosePopup(state);
            return Task.CompletedTask;
        });
        state.RollbackButton = null;
        state.ApplyBestButton = null;
        state.ApplyFastestButton = null;
        state.ApplySelectedButton = null;

        state.ApplyBestButton = StyledDialogButton("Použít Best overall", true, async () =>
        {
            if (state.PopupClosed || state.PopupCts.IsCancellationRequested) return;
            var best = state.ApplicableResults.OrderByDescending(x => x.OverallScore).FirstOrDefault();
            if (best != null)
                await ApplyBenchmarkDnsAsync(best, state.ApplicableResults, state.Status, state.SummaryText, state.RollbackButton,
                    state.ApplyBestButton, state.AppliedState, state.AppliedStateTitle, state.AppliedStateDetails, state.ApplyPreviewText, state.PopupCts.Token);
        });
        state.ApplyBestButton.Visibility = Visibility.Visible;
        state.ApplyBestButton.IsEnabled = false;

        state.ApplyFastestButton = StyledDialogButton("Použít nejrychlejší", false, async () =>
        {
            if (state.PopupClosed || state.PopupCts.IsCancellationRequested) return;
            var fastest = state.ApplicableResults.OrderBy(x => x.AverageMs).FirstOrDefault();
            if (fastest != null)
                await ApplyBenchmarkDnsAsync(fastest, state.ApplicableResults, state.Status, state.SummaryText, state.RollbackButton,
                    state.ApplyFastestButton, state.AppliedState, state.AppliedStateTitle, state.AppliedStateDetails, state.ApplyPreviewText, state.PopupCts.Token);
        });
        state.ApplyFastestButton.Visibility = Visibility.Visible;
        state.ApplyFastestButton.IsEnabled = false;

        state.ApplySelectedButton = StyledDialogButton("Použít vybraný pár", false, async () =>
        {
            if (state.PopupClosed || state.PopupCts.IsCancellationRequested) return;
            if (state.ResolverPicker.SelectedItem is ComboBoxItem item && item.Tag is DnsBenchmarkResult selected)
                await ApplyBenchmarkDnsAsync(selected, state.ApplicableResults, state.Status, state.SummaryText, state.RollbackButton,
                    state.ApplySelectedButton, state.AppliedState, state.AppliedStateTitle, state.AppliedStateDetails, state.ApplyPreviewText, state.PopupCts.Token);
        });
        state.ApplySelectedButton.Visibility = Visibility.Visible;
        state.ApplySelectedButton.IsEnabled = false;

        state.RollbackButton = StyledDialogButton("Vrátit předchozí DNS", false, () => DnsRollbackAsync(state));
        state.RollbackButton.Visibility = DnsProfileService.HasRollbackSnapshot ? Visibility.Visible : Visibility.Collapsed;

        state.ApplyActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Left,
            Visibility = Visibility.Visible
        };
        state.ApplyActions.Children.Add(state.ApplyBestButton);
        state.ApplyActions.Children.Add(state.ApplyFastestButton);
        state.ApplyActions.Children.Add(state.ApplySelectedButton);
        state.ApplyActions.Children.Add(state.RollbackButton);

        state.Actions.Children.Add(state.CancelButton);

        state.Footer = new Border
        {
            Background = DialogInnerSurfaceBrush(),
            BorderBrush = DialogNeutralBorderBrush(),
            BorderThickness = new Thickness(1, 1, 1, 0),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 10, 12, 10)
        };
        state.FooterStack = new StackPanel { Spacing = 8 };
        state.FooterStack.Children.Add(state.ApplyActions);
        state.FooterStack.Children.Add(state.Actions);
        state.Footer.Child = state.FooterStack;
    }

    private async Task DnsRollbackAsync(DnsBenchmarkPopupState state)
    {
            if (state.PopupClosed || state.PopupCts.IsCancellationRequested ||
                Interlocked.Exchange(ref _dnsApplyBusy, 1) != 0) return;
            try
            {
                var progressResult = await RunCancellableWithProgressAsync(
                    "Obnovuji DNS",
                    "Vracím předchozí DNS konfiguraci…",
                    async progressToken =>
                    {
                        using var linked = CancellationTokenSource.CreateLinkedTokenSource(state.PopupCts.Token, progressToken);
                        return await DnsProfileService.RollbackAsync(linked.Token);
                    });
                if (!progressResult.Completed)
                {
                    LogService.Info("network", "DNS rollback cancelled by user.");
                    return;
                }
                string result = progressResult.Result;
                if (state.PopupClosed || state.PopupToken.IsCancellationRequested) return;
                RefreshNetworkDnsDashboardStatus();
                state.Status.Text = "Předchozí DNS obnoveno.";
                state.SummaryText.Text = result;
                state.AppliedState.Visibility = Visibility.Visible;
                state.AppliedState.BorderBrush = AccentBrush();
                state.AppliedStateTitle.Foreground = AccentBrush();
                state.AppliedStateTitle.Text = "Předchozí DNS konfigurace obnovena";
                state.AppliedStateDetails.Text = result;
                state.RollbackButton.Visibility = Visibility.Collapsed;
            }
            catch (OperationCanceledException) when (state.PopupToken.IsCancellationRequested)
            {
                LogService.Info("network", "DNS rollback cancelled by popup/navigation.");
            }
            catch (Exception ex)
            {
                LogService.Error("network", "DNS rollback failed", ex);
                if (!state.PopupClosed)
                {
                    state.Status.Text = "Rollback DNS selhal.";
                    state.SummaryText.Text = ex.Message;
                }
            }
            finally
            {
                Interlocked.Exchange(ref _dnsApplyBusy, 0);
            }
    }
}

