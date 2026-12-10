using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task<int> CheckProgressSetupPhaseAsync()
    {
        // Cold standalone smoke must finish initial navigation before opening operations.

        await ShowSectionAsync("overview");

        // Progress lifecycle needs a fully loaded Overview, not identical pixels. Live telemetry

        // legitimately changes gauge geometry/text between samples and must not block this smoke.

        await WaitForVisualCaptureReadyAsync(_themePreference, "overview", requirePixelStability: false, requireSectionData: false);

        int overlaysBefore = RootGrid.Children.Count;
        return overlaysBefore;
    }

    private async Task CheckProgressSetupFailurePhaseAsync(int overlaysBefore)
    {
        bool setupFailed = false;

        try

        {

            await RunCancellableWithProgressAsync(

                "Progress setup failure smoke", "Synthetic setup error",

                _ => Task.FromResult(1),

                liveStatusBinder: _ => throw new InvalidOperationException("synthetic-progress-setup-error"));

        }

        catch (InvalidOperationException ex) when (ex.Message == "synthetic-progress-setup-error")

        {

            setupFailed = true;

        }

        if (!setupFailed || _progressOperationGate.CurrentCount != 1)

            throw new InvalidOperationException("Progress setup exception leaked the single-flight gate.");

        lock (_progressOperationSync)

        {

            if (_activeProgressCts != null || _activeProgressClose != null)

                throw new InvalidOperationException("Progress setup exception retained active operation state.");

        }

        if (RootGrid.Children.Count != overlaysBefore)

            throw new InvalidOperationException("Progress setup exception retained an overlay.");



        _lastProgressVerifiedForSmoke = null;
    }

    private async Task CheckProgressSuccessPhaseAsync()
    {
        _ = await RunCancellableWithProgressAsync(

            "Progress smoke",

            "Ověřuji úspěšný výsledek…",

            _ => Task.FromResult(Array.Empty<string>()),

            result => result.Length == 0);

        if (_lastProgressVerifiedForSmoke != true)

            throw new InvalidOperationException("Progress predicate smoke did not mark success as verified.");
    }
}

