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
    // Both "Refresh processes" and "Retry" must use the same guarded
    // asynchronous path. An error-row button from an obsolete scan cannot
    // start a new scan or replace the currently displayed panel.
    private Task RefreshBackgroundActivityFromUiAsync(
        StackPanel host, IReadOnlyList<StartupEntry> startup, int expectedScan)
    {
        CancellationToken token = _loadCts?.Token ?? _windowLifetimeCts.Token;
        int generation = _navigationGeneration;
        if (!CanStartBackgroundActivityRefresh(expectedScan, host.Tag,
                !token.IsCancellationRequested &&
                generation == _navigationGeneration &&
                _section == "startup" && host.Parent != null &&
                ReferenceEquals(_backgroundActivityExpander?.Content, host),
                IsBackgroundActivityScanLoading(host, _backgroundActivityLoadingHost,
                    _backgroundActivityLoadingGeneration, generation)))
            return Task.CompletedTask;

        _backgroundActivityLoadingGeneration = generation;
        _backgroundActivityLoadingHost = host;
        _backgroundActivityLoadedAt = default;
        _backgroundActivityLoadedHost = null;
        host.Children.Clear();
        host.Children.Add(new TextBlock
        {
            Text = "Aktualizuji procesy…",
            Foreground = TextSecondaryBrush()
        });
        return RefreshAndFinishAsync();

        async Task RefreshAndFinishAsync()
        {
            try
            {
                await LoadBackgroundActivityPanelAsync(host, startup, generation,
                    token, _backgroundActivityRunningOnly);
            }
            finally
            {
                FinishBackgroundActivityScan(host, generation);
            }
        }
    }

    // A scan token is captured when the control is created, not on click.
    // The same check is shared by normal refresh and the failure retry.
    private static bool CanStartBackgroundActivityRefresh(
        int expectedScan, object? currentScan,
        bool viewActive, bool alreadyLoading) =>
        !alreadyLoading &&
        CanActOnBackgroundScan(expectedScan, currentScan, viewActive);

    // Only mutate WinUI cards if this is STILL the same scan and a new
    // preference actually changed a row. This prevents slow async saves
    // replacing a fresher process measurement or rebuilding all cards on
    // a click of the already selected preference.
    private static bool ShouldRedrawBackgroundPreference(
        int expectedScan, object? currentScan,
        IReadOnlyList<BackgroundActivityState> before,
        IReadOnlyList<BackgroundActivityState> after)
    {
        if (currentScan is not int actual || expectedScan < 0 ||
            actual != expectedScan)
            return false;
        if (before.Count != after.Count) return true;
        for (int i = 0; i < before.Count; i++)
            if (!ReferenceEquals(before[i], after[i]))
                return true;
        return false;
    }

    // An old click must not commit a preference after a newer background
    // process scan has superseded its card. Re-check AFTER the semaphore,
    // because a scan can finish while the click is waiting for an earlier
    // preference commit. The check itself never reads/writes Windows state.
    private static bool CanActOnBackgroundScan(
        int originalScan, object? currentScan, bool viewActive) =>
        viewActive && originalScan >= 0 &&
        currentScan is int activeScan && activeScan == originalScan;

    // A scan may remain unchanged after a preference redraw. A button from
    // a removed Border must never mutate a different, newly rendered card.
    // Check the current host collection, not a stale XAML Parent link.
    private static bool IsCurrentBackgroundActivityCard(
        StackPanel host, StackPanel card)
    {
        foreach (UIElement child in host.Children)
            if (child is Border border && ReferenceEquals(border.Child, card))
                return true;
        return false;
    }

    // Serialize preference button commits in click order without blocking the
    // WinUI dispatcher on JSON disk writes and read-back verification.
    private readonly SemaphoreSlim _backgroundPreferenceUiGate = new(1, 1);

    // Navigating away while a preference button waits in the queue is
    // expected user activity, not an actionable UI error. Never release
    // a semaphore slot that was NOT acquired due to cancellation.
    private static async Task<bool> TryEnterBackgroundPreferenceGateAsync(
        SemaphoreSlim gate, CancellationToken token)
    {
        try
        {
            await gate.WaitAsync(token);
            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task SaveBackgroundPreferenceFromUiAsync(
        StackPanel host, StackPanel renderedCard,
        IReadOnlyList<StartupEntry> startup,
        IReadOnlyList<BackgroundActivityState> states,
        string key, string label, BackgroundAppPreference preference,
        CancellationToken token, long scanMs, int generation, bool runningOnly,
        int renderedScan)
    {
        // User choices must remain actionable after reattaching the cached
        // Startup page. The original scan token was canceled on navigation.
        token = _loadCts?.Token ?? _windowLifetimeCts.Token;
        generation = _navigationGeneration;
        if (!ReferenceEquals(_backgroundActivityExpander?.Content, host) ||
            token.IsCancellationRequested || _section != "startup") return;
        int originalScan = renderedScan;
        if (!CanActOnBackgroundScan(originalScan, host.Tag,
                viewActive: true) ||
            !IsCurrentBackgroundActivityCard(host, renderedCard))
            return;
        if (!await TryEnterBackgroundPreferenceGateAsync(
                _backgroundPreferenceUiGate, token))
            return;
        try
        {
            if (token.IsCancellationRequested ||
                !CanActOnBackgroundScan(originalScan, host.Tag,
                    generation == _navigationGeneration &&
                    _section == "startup" &&
                    host.Parent != null &&
                    ReferenceEquals(_backgroundActivityExpander?.Content, host)) ||
                !IsCurrentBackgroundActivityCard(host, renderedCard))
                return;
            await BackgroundActivityService.SetPreferenceAsync(key, preference, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Navigation cancelled an in-flight save. The underlying profile
            // service still owns atomic persistence and read-back checks.
            return;
        }
        catch (Exception ex)
        {
            LogService.Error("background-app", "Preference save failed", ex);
            // Never claim success after a failed or contended profile write.
            // The old preference is still active; another click can retry.
            if (!token.IsCancellationRequested && _section == "startup" &&
                generation == _navigationGeneration &&
                ReferenceEquals(_backgroundActivityExpander?.Content, host) &&
                IsCurrentBackgroundActivityCard(host, renderedCard))
                ShowActionFeedback(label, ActionFeedbackKind.Failed,
                    "Předvolba se neuložila. Zkus to znovu. " + ex.Message);
            return;
        }
        finally
        {
            _backgroundPreferenceUiGate.Release();
        }
        if (token.IsCancellationRequested || generation != _navigationGeneration ||
            _section != "startup" || host.Parent == null ||
            !ReferenceEquals(_backgroundActivityExpander?.Content, host) ||
            !CanActOnBackgroundScan(originalScan, host.Tag, viewActive: true) ||
            !IsCurrentBackgroundActivityCard(host, renderedCard))
            return;
        ShowActionFeedback(label, preference switch
        {
            BackgroundAppPreference.Keep => ActionFeedbackKind.Verified,
            BackgroundAppPreference.Unused => ActionFeedbackKind.Verified,
            _ => ActionFeedbackKind.Info
        }, preference switch
        {
            BackgroundAppPreference.Keep => "Preference uložena: Používám.",
            BackgroundAppPreference.Unused => "Preference uložena: Nepoužívám.",
            _ => "Preference byla resetována."
        });
        // The card, host and scan were revalidated BEFORE feedback. A newer
        // refresh must not show stale confirmation or overwrite its snapshot.
        // A second click may have changed another card while this queued.
        // Refresh effective values from the verified persisted profile, but
        // a no-op click should not destroy/recreate the same WinUI controls.
        var effectiveStates = BackgroundActivityService.ApplyCurrentPreferences(states);
        if (ShouldRedrawBackgroundPreference(
                originalScan, host.Tag, states, effectiveStates))
            RenderBackgroundActivityPanel(host, startup,
                effectiveStates, token, scanMs, generation,
                _backgroundActivityRunningOnly);
    }

}
