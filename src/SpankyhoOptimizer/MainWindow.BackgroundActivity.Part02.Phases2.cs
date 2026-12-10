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

    private async Task SaveBackgroundPreferenceFromUiAsyncPhase(StackPanel host, StackPanel renderedCard, IReadOnlyList<StartupEntry> startup, IReadOnlyList<BackgroundActivityState> states, string key, string label, BackgroundAppPreference preference, CancellationToken token, long scanMs, int generation, int originalScan)
    {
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
        SaveBackgroundPreferenceTailPhase(token, generation, host, renderedCard, originalScan, label, preference, states, startup, scanMs);
    }
}
