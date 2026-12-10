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

    private static (StackPanel ProbeHost, StackPanel OtherHost, BackgroundActivityState Sample, BackgroundActivityState ChangedSample) CheckBackgroundSampleFreshness()
    {
        var sample = new BackgroundActivityState("spotify", "Spotify",
            Array.Empty<string>(), 1, 1, 0,
            BackgroundAppPreference.Unknown, 0, 0);
        var changedSample = sample with
        {
            Preference = BackgroundAppPreference.Keep
        };
        // Same scan number is insufficient once a preference click rerenders
        // cards. Prove removed buttons cannot mutate the replacement card.
        var probeHost = new StackPanel();
        var oldProbeCard = new StackPanel();
        var replacementProbeCard = new StackPanel();
        probeHost.Children.Add(new Border { Child = oldProbeCard });
        bool oldCardWasAttached =
            IsCurrentBackgroundActivityCard(probeHost, oldProbeCard);
        probeHost.Children.Clear();
        probeHost.Children.Add(new Border { Child = replacementProbeCard });
        if (!oldCardWasAttached ||
            IsCurrentBackgroundActivityCard(probeHost, oldProbeCard) ||
            !IsCurrentBackgroundActivityCard(probeHost, replacementProbeCard))
            throw new InvalidOperationException(
                "Background Activity stale detached card guard failed.");

        var nowUtc = new DateTime(2026, 10, 23, 8, 0, 0, DateTimeKind.Utc);
        var otherHost = new StackPanel();
        if (!HasFreshBackgroundActivityScan(probeHost, probeHost, nowUtc, nowUtc) ||
            HasFreshBackgroundActivityScan(otherHost, probeHost, nowUtc, nowUtc) ||
            HasFreshBackgroundActivityScan(probeHost, probeHost, default, nowUtc) ||
            HasFreshBackgroundActivityScan(probeHost, probeHost, nowUtc, nowUtc.AddSeconds(-1)) ||
            HasFreshBackgroundActivityScan(probeHost, probeHost, nowUtc, nowUtc.AddSeconds(20)) ||
            !IsBackgroundActivityScanLoading(probeHost, probeHost, 7, 7) ||
            IsBackgroundActivityScanLoading(otherHost, probeHost, 7, 7) ||
            IsBackgroundActivityScanLoading(probeHost, probeHost, 7, 8))
            throw new InvalidOperationException(
                "Background Activity cross-host scan TTL/in-flight parity failed.");

        // Simulate an old scan completion while a different host holds the
        // loading slot. It must not release the new host or a new generation.
        return (probeHost, otherHost, sample, changedSample);
    }

    private void CheckBackgroundLoadingGate(StackPanel probeHost, StackPanel otherHost)
    {
        var savedLoadingHost = _backgroundActivityLoadingHost;
        int savedLoadingGeneration = _backgroundActivityLoadingGeneration;
        try
        {
            _backgroundActivityLoadingHost = probeHost;
            _backgroundActivityLoadingGeneration = 7;
            FinishBackgroundActivityScan(otherHost, 7);
            if (!IsBackgroundActivityScanLoading(
                    probeHost, _backgroundActivityLoadingHost,
                    _backgroundActivityLoadingGeneration, 7))
                throw new InvalidOperationException(
                    "Background Activity foreign-host completion cleared scan.");
            FinishBackgroundActivityScan(probeHost, 8);
            if (!IsBackgroundActivityScanLoading(
                    probeHost, _backgroundActivityLoadingHost,
                    _backgroundActivityLoadingGeneration, 7))
                throw new InvalidOperationException(
                    "Background Activity foreign-generation completion cleared scan.");
            FinishBackgroundActivityScan(probeHost, 7);
            if (_backgroundActivityLoadingHost != null ||
                _backgroundActivityLoadingGeneration != -1)
                throw new InvalidOperationException(
                    "Background Activity matched scan completion did not release gate.");
        }
        finally
        {
            _backgroundActivityLoadingHost = savedLoadingHost;
            _backgroundActivityLoadingGeneration = savedLoadingGeneration;
        }
    }

    private static void CheckBackgroundRefreshGates(Expander expander, BackgroundActivityState sample, BackgroundActivityState changedSample)
    {
        if (!CanStartBackgroundActivityRefresh(5, 5, viewActive: true,
                alreadyLoading: false) ||
            CanStartBackgroundActivityRefresh(5, 5, viewActive: true,
                alreadyLoading: true) ||
            CanStartBackgroundActivityRefresh(5, 6, viewActive: true,
                alreadyLoading: false) ||
            CanStartBackgroundActivityRefresh(5, null, viewActive: true,
                alreadyLoading: false) ||
            CanStartBackgroundActivityRefresh(5, 5, viewActive: false,
                alreadyLoading: false) ||
            !CanActOnBackgroundScan(5, 5, viewActive: true) ||
            CanActOnBackgroundScan(5, 6, viewActive: true) ||
            CanActOnBackgroundScan(5, null, viewActive: true) ||
            CanActOnBackgroundScan(-1, -1, viewActive: true) ||
            CanActOnBackgroundScan(5, 5, viewActive: false) ||
            ShouldRedrawBackgroundPreference(5, 5,
                new[] { sample }, new[] { sample }) ||
            !ShouldRedrawBackgroundPreference(5, 5,
                new[] { sample }, new[] { changedSample }) ||
            ShouldRedrawBackgroundPreference(5, 6,
                new[] { sample }, new[] { changedSample }) ||
            ShouldRedrawBackgroundPreference(5, null,
                new[] { sample }, new[] { changedSample }))
            throw new InvalidOperationException(
                "Background preference UI generation/no-op parity failed.");
    }

    private async Task CheckBackgroundCardsAsync(Expander expander)
    {
        await CheckBackgroundCardsAsyncPhase(expander);
    }

    private async Task CheckBackgroundCacheReuseAsync(Expander expander)
    {
        await ShowSectionAsync("overview");
        bool cacheShouldReuse = _startupPageCache != null &&
            DateTime.UtcNow - _startupPageCacheAt < StartupPageCacheTtl;
        await ShowSectionAsync("startup");
        for (int i = 0; i < 100 && _backgroundActivityExpander == null; i++)
            await Task.Delay(25);
        if (_backgroundActivityExpander == null ||
            (cacheShouldReuse && !ReferenceEquals(_backgroundActivityExpander, expander)))
            throw new InvalidOperationException("Cached Background Activity expander was replaced or lost.");
        if (_backgroundActivityExpander.IsExpanded)
            _backgroundActivityResume?.Invoke();
        LogService.Info("startup",
            $"BACKGROUND_ACTIVITY_CACHE_SMOKE_OK initialCollapsed=true scanOnExpand=true warmCache={cacheShouldReuse}");
    }
}

