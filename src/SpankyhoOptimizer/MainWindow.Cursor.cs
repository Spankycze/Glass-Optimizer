using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private string _cursorStatusText = "Vyber cursor pack a aplikuj ho do Windows.";
    private bool _cursorApplyInProgress;

    private void BuildCursorPage()
    {
        var state = new CursorPageState();
        BuildCursorShell(state);
        state.Applying = false;
        BuildCursorPacksPhase(state);
        SafeTaskService.Forget(CursorRefreshDetectedPackAsync(state), "cursor", "Deferred cursor readback");
        LogService.Info("performance", $"CURSOR_BUILD_PHASE inlineCatalog=true state.Packs={state.Packs.Length} fullyAnimated={state.Packs.Count(p => p.AnimatedRoleCount >= 15)} partialAnimated={state.Packs.Count(p => p.AnimatedRoleCount is > 0 and < 15)} totalMs={state.Phase.ElapsedMilliseconds}");
    }

    private static int CursorPackRank(string id) => id.ToLowerInvariant() switch
    {
        "bibata-rainbow-modern" => 0,
        "bibata-rainbow-original" => 1,
        "bibata-pink" => 2,
        "bibata-turquoise" => 3,
        "bibata-dodgerblue" => 4,
        "glass-glow" => 5,
        "openzone-black" => 6,
        "openzone-white" => 7,
        "vision-black" => 8,
        "nailong" => 9,
        "clawd" => 11,
        _ => 10
    };

    private static StackPanel NewCursorSkinRow() =>
        new() { Orientation = Orientation.Horizontal, Spacing = 10 };

    private void BuildCursorPageRefresh()
    {
        if (_section != "cursor") return;
        ContentStack.Children.Clear();
        TopActions.Children.Clear();
        ActionBar.Visibility = Visibility.Collapsed;
        BuildCursorPage();
    }

    private async Task RunCursorStartupWatchdogAsync()
    {
        if (!CursorThemeService.StartupWatchdog) return;
        string skin = CursorThemeService.CurrentSkin;
        if (skin.Equals("WindowsDefault", StringComparison.OrdinalIgnoreCase)) return;

        System.Threading.CancellationToken token = _windowLifetimeCts.Token;
        try
        {
            await Task.Delay(4000, token).ConfigureAwait(false);
            await Task.Run(CursorThemeService.EnsureCurrentApplied, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            LogService.Info("cursor", "CURSOR_STARTUP_WATCHDOG_OK skin=" + skin);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Normal window shutdown.
        }
        catch (Exception ex)
        {
            LogService.Error("cursor", "Cursor startup watchdog failed", ex);
        }
    }
}
