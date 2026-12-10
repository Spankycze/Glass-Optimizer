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
    // A cached scan belongs to one specific expander content host. A new
    // Startup view may be constructed before the global 20-second TTL ends,
    // and must not inherit the old host's recent-load marker.
    private static bool HasFreshBackgroundActivityScan(
        StackPanel host, StackPanel? loadedHost,
        DateTime loadedAtUtc, DateTime nowUtc) =>
        ReferenceEquals(host, loadedHost) &&
        loadedAtUtc != default && nowUtc >= loadedAtUtc &&
        nowUtc - loadedAtUtc < TimeSpan.FromSeconds(20);

    // Likewise, an in-flight read from a detached panel must not suppress
    // the new panel's first scan when navigation reused its generation.
    private static bool IsBackgroundActivityScanLoading(
        StackPanel host, StackPanel? loadingHost,
        int loadingGeneration, int navigationGeneration) =>
        ReferenceEquals(host, loadingHost) &&
        loadingGeneration == navigationGeneration;

    // Manual refresh and automatic expansion share this same per-host gate.
    // An old completion can only release its own host/generation slot.
    private void FinishBackgroundActivityScan(
        StackPanel host, int generation)
    {
        if (!IsBackgroundActivityScanLoading(
                host, _backgroundActivityLoadingHost,
                _backgroundActivityLoadingGeneration, generation))
            return;
        _backgroundActivityLoadingGeneration = -1;
        _backgroundActivityLoadingHost = null;
    }

    // A queued UI render must complete before its scan gate is released.
    // On navigation/close, however, canceled work must NOT await a dispatcher
    // that might not run again. Token registration unblocks its waiter while
    // the queued callback refuses to apply canceled/stale data.
    private async Task DispatchDeferredUiAsync(
        Action apply, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var completion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration cancellation = token.Register(
            () => completion.TrySetCanceled(token));
        if (!DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested)
                {
                    completion.TrySetCanceled(token);
                    return;
                }
                try
                {
                    apply();
                    completion.TrySetResult(true);
                }
                catch (Exception ex)
                {
                    completion.TrySetException(ex);
                }
            }))
            completion.TrySetException(new InvalidOperationException(
                "Background Activity UI dispatcher is no longer available."));
        await completion.Task.ConfigureAwait(false);
    }

    private void ScheduleBackgroundActivityPanel(
        IReadOnlyList<StartupEntry> startup,
        CancellationToken token,
        StackPanel? attachHost = null)
    {
        int generation = _navigationGeneration;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested ||
                generation != _navigationGeneration ||
                _section != "startup" ||
                (attachHost != null && attachHost.Parent == null))
                return;
            BuildBackgroundActivityPanel(startup, generation, token, attachHost);
        });
    }

    private void BuildBackgroundActivityPanel(
        IReadOnlyList<StartupEntry> startup,
        int generation,
        CancellationToken token,
        StackPanel? attachHost = null)
    {
        var host = new StackPanel { Spacing = 8 };
        host.Children.Add(new TextBlock
        {
            Text = "Rozbalením načteš aktuální procesy a jejich spotřebu.",
            Foreground = TextSecondaryBrush()
        });

        var expander = BuildDashboardExpander(
            "Background Activity",
            "Reálné procesy • RAM • CPU time • autostart • tvoje Používám/Nepoužívám",
            host);
        if (attachHost != null)
            attachHost.Children.Add(expander);
        else
            ContentStack.Children.Add(expander);

        // Reading live processes is comparatively expensive. This expander starts
        // collapsed, so defer the scan until the user actually opens it.
        if (expander.Child is Expander activityExpander)
        {
            _backgroundActivityExpander = activityExpander;
            void ResumeOrRefresh()
            {
                if (_section != "startup" || !activityExpander.IsExpanded) return;
                // Startup pages are cached. Old navigation tokens are canceled
                // on leave, so resolve the CURRENT token on every expansion.
                CancellationToken currentToken = _loadCts?.Token ?? _windowLifetimeCts.Token;
                int currentGeneration = _navigationGeneration;
                if (currentToken.IsCancellationRequested ||
                    IsBackgroundActivityScanLoading(host, _backgroundActivityLoadingHost,
                        _backgroundActivityLoadingGeneration, currentGeneration) ||
                    HasFreshBackgroundActivityScan(host, _backgroundActivityLoadedHost,
                        _backgroundActivityLoadedAt, DateTime.UtcNow))
                    return;
                _backgroundActivityLoadingGeneration = currentGeneration;
                _backgroundActivityLoadingHost = host;
                if (host.Children.Count > 0 && host.Children[0] is TextBlock status)
                    status.Text = "Měřím běžící background aplikace…";
                SafeTaskService.Forget(LoadAndFinishAsync(), "startup", "On-demand background activity");
                async Task LoadAndFinishAsync()
                {
                    try
                    {
                        await LoadBackgroundActivityPanelAsync(
                            host, startup, currentGeneration, currentToken,
                            _backgroundActivityRunningOnly);
                    }
                    finally
                    {
                        FinishBackgroundActivityScan(host, currentGeneration);
                    }
                }
            }
            _backgroundActivityResume = ResumeOrRefresh;
            // Expanding runs before IsExpanded is set; defer the check until
            // the routed event has completed.
            activityExpander.Expanding += (_, _) =>
                DispatcherQueue.TryEnqueue(
                    Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ResumeOrRefresh);
        }
    }

    private async Task LoadBackgroundActivityPanelAsync(
        StackPanel host,
        IReadOnlyList<StartupEntry> startup,
        int generation,
        CancellationToken token,
        bool runningOnly = false)
    {
        // Per-host generation prevents an older scan overwriting a newer refresh.
        int scanVersion = host.Tag is int priorVersion ? priorVersion + 1 : 1;
        host.Tag = scanVersion;
        var scanTimer = Stopwatch.StartNew();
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
