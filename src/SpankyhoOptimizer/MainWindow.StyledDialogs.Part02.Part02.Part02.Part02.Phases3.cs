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

    private async Task CheckProgressVerifierPhaseAsync(int overlaysBefore)
    {
        lock (_progressOperationSync)

        {

            if (_activeProgressCts != null || _activeProgressClose != null)

                throw new InvalidOperationException("Progress lifecycle state nebyl po stale-result cancelu vyčištěn.");

        }



        foreach (bool failVerifier in new[] { false, true })

        {

            bool expectedFailure = false;

            try

            {

                await RunCancellableWithProgressAsync<int>(

                    "Progress exception recovery smoke", "Synthetic failure",

                    _ => failVerifier ? Task.FromResult(1) : Task.FromException<int>(new InvalidOperationException("synthetic-progress-work-error")),

                    _ => throw new InvalidOperationException("synthetic-progress-work-error"));

            }

            catch (InvalidOperationException ex) when (ex.Message == "synthetic-progress-work-error")

            {

                expectedFailure = true;

            }

            if (!expectedFailure || _progressOperationGate.CurrentCount != 1 || RootGrid.Children.Count != overlaysBefore)

                throw new InvalidOperationException("Progress backend/verifier failure did not release resources.");

        }
    }

    private async Task CheckProgressFinishingPhaseAsync(int overlaysBefore)
    {
        var finishing = RunCancellableWithProgressAsync("Progress completion cancel smoke", "Complete then cancel", _ => Task.FromResult(1));

        CancelActiveProgressOperationForNavigation();

        if ((await finishing).Completed)

            throw new InvalidOperationException("Cancellation during the completion delay was accepted as success.");

        if (_progressOperationGate.CurrentCount != 1 || RootGrid.Children.Count != overlaysBefore)

            throw new InvalidOperationException("Completion cancel retained popup resources.");



        LogService.Info("regression", "PROGRESS_PREDICATE_SMOKE_OK success=true failure=false singleFlight=true navigationCancel=true staleResultDiscarded=true setupFailureRecovery=true backendFailureRecovery=true verifierFailureRecovery=true completionCancel=true");
    }
}

