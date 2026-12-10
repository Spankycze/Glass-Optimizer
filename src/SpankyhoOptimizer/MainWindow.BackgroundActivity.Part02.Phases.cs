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

    private void SaveBackgroundPreferenceTailPhase(CancellationToken token, int generation, StackPanel host, StackPanel renderedCard, int originalScan, string label, BackgroundAppPreference preference, IReadOnlyList<BackgroundActivityState> states, IReadOnlyList<StartupEntry> startup, long scanMs)
    {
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

