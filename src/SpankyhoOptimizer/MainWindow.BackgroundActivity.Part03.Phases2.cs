using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task LoadBackgroundActivityPanelAsyncPhase(StackPanel host, IReadOnlyList<StartupEntry> startup, int generation, CancellationToken token, int scanVersion, System.Diagnostics.Stopwatch scanTimer)
    {
        try
        {
            var states = await BackgroundActivityService.ReadAsync(startup, token).ConfigureAwait(false);
            scanTimer.Stop();
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "startup") return;

            await DispatchDeferredUiAsync(() =>
            {
                if (token.IsCancellationRequested ||
                    generation != _navigationGeneration ||
                    _section != "startup" ||
                    host.Parent == null || host.Tag is not int currentVersion || currentVersion != scanVersion) return;
                RenderBackgroundActivityPanel(host, startup, states, token,
                    scanTimer.ElapsedMilliseconds, generation,
                    _backgroundActivityRunningOnly);
                if (ReferenceEquals(_backgroundActivityExpander?.Content, host))
                {
                    _backgroundActivityLoadedHost = host;
                    _backgroundActivityLoadedAt = DateTime.UtcNow;
                }
            }, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("startup", "Background activity load failed", ex);
            if (token.IsCancellationRequested) return;
            try
            {
                await DispatchDeferredUiAsync(() =>
                {
                    if (token.IsCancellationRequested ||
                        generation != _navigationGeneration ||
                        _section != "startup" ||
                        host.Parent == null || host.Tag is not int currentVersion || currentVersion != scanVersion) return;
                    host.Children.Clear();
                    host.Children.Add(new TextBlock
                    {
                        Text = "Background Activity se nepodařilo načíst: " + ex.Message,
                        Foreground = WarningBrush(),
                        TextWrapping = TextWrapping.Wrap
                    });
                    host.Children.Add(QuickButton("Načíst znovu", () =>
                        RefreshBackgroundActivityFromUiAsync(host, startup, scanVersion)));
                }, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception uiError)
            {
                LogService.Error("startup", "Background activity error UI dispatch failed", uiError);
            }
        }
    }
}
