using System;
using System.Collections.Generic;
using System.Linq;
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
    // RefreshCompleted maps to the existing automatic navigation. When a
    // removal stays unverified the page must not navigate away by itself,
    // so the finished dialog offers an explicit "Obnovit seznam" action.
    private readonly record struct DebloatRunOutcome(bool RefreshCompleted, bool ReloadRequested);

    private async Task<DebloatRunOutcome> RunDebloatProgressAsync(InstalledAppInfo[] apps, CancellationToken externalToken, bool dryRun = false, bool allUsers = false)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        var state = new DebloatProgressState { Apps = apps, DryRun = dryRun, AllUsers = allUsers, Cts = cts };
        BuildDebloaterProgressShell(state);
        state.PopupClosed = false;
        state.OperationFinished = false;
        state.CancelRequested = false;
        state.ReloadRequested = false;
        state.Cancel = null;
        state.Refresh = null;
        var buttons = DialogActions();
        state.Cancel = StyledDialogButton("Zrušit", false, () => { DebloatClosePopup(state); return Task.CompletedTask; });
        buttons.Children.Add(state.Cancel);
        state.Refresh = StyledDialogButton("Obnovit seznam", false, () =>
        {
            state.ReloadRequested = true;
            DebloatClosePopup(state);
            return Task.CompletedTask;
        });
        state.Refresh.Visibility = Visibility.Collapsed;
        buttons.Children.Add(state.Refresh);
        Grid.SetRow(buttons, 2); state.Root.Children.Add(buttons);
        state.Card.Child = state.Root;
        state.TopClose = MountDialog(state.Overlay, state.Card, () => DebloatClosePopup(state));
        state.Lines = new Queue<string>(220);
        state.ScrollUiQueued = new int[1];
        state.RemovalInFlight = false;
        state.RemovalAttempted = false;
        state.AllowAutomaticRefresh = false;
        return await RunDebloatProgressBodyAsync(state);
    }

    public async Task RunDebloatProgressUiSmokeAsync(CancellationToken token = default)
    {
        var demo = new InstalledAppInfo("Smoke.App", "Smoke.App_1.0_x64__test", "Smoke.App_test", "Smoke App", "Spankyho", null, true, DebloatCategory.Tools, DebloatRisk.Safe, false, "Dry-run");
        await RunDebloatProgressAsync(new[] { demo }, token, true);
    }
}
