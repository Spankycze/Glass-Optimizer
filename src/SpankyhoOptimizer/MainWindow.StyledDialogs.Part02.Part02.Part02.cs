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
    internal void ShutdownActiveOperations()

    {

        CancelActiveProgressOperationForNavigation();

    }

    private void CancelActiveProgressOperationForNavigation()

    {

        Action? close = null;

        lock (_progressOperationSync)

        {

            try { _activeProgressCts?.Cancel(); }

            catch (ObjectDisposedException) { }

            close = _activeProgressClose;

        }



        try { close?.Invoke(); }

        catch (ObjectDisposedException) { }

    }

    private async Task<bool> RunCancellableWithProgressAsync(

        string title,

        string status,

        Func<CancellationToken, Task> work)

    {

        var result = await RunCancellableWithProgressAsync<object?>(

            title, status, async token => { await work(token); return null; });

        return result.Completed;

    }

    internal async Task RunProgressPredicateSmokeAsync()

    {

        // Cold standalone smoke must finish initial navigation before opening operations.

        await ShowSectionAsync("overview");

        // Progress lifecycle needs a fully loaded Overview, not identical pixels. Live telemetry

        // legitimately changes gauge geometry/text between samples and must not block this smoke.

        await WaitForVisualCaptureReadyAsync(_themePreference, "overview", requirePixelStability: false, requireSectionData: false);

        int overlaysBefore = RootGrid.Children.Count;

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

        _ = await RunCancellableWithProgressAsync(

            "Progress smoke",

            "Ověřuji úspěšný výsledek…",

            _ => Task.FromResult(Array.Empty<string>()),

            result => result.Length == 0);

        if (_lastProgressVerifiedForSmoke != true)

            throw new InvalidOperationException("Progress predicate smoke did not mark success as verified.");



        _lastProgressVerifiedForSmoke = null;

        _ = await RunCancellableWithProgressAsync(

            "Progress smoke",

            "Ověřuji chybový výsledek…",

            _ => Task.FromResult(new[] { "synthetic-error" }),

            result => result.Length == 0,

            result => string.Join(" • ", result));

        if (_lastProgressVerifiedForSmoke != false)

            throw new InvalidOperationException("Progress predicate smoke incorrectly marked an error result as verified.");



        var first = RunCancellableWithProgressAsync(

            "Progress single-flight smoke",

            "Držím první operaci…",

            async token =>

            {

                await Task.Delay(TimeSpan.FromSeconds(5), token);

                return 1;

            });

        await Task.Delay(80);

        var duplicate = await RunCancellableWithProgressAsync(

            "Progress duplicate smoke",

            "Tato operace musí být zablokována…",

            _ => Task.FromResult(2));

        if (duplicate.Completed)

            throw new InvalidOperationException("Progress single-flight dovolil druhou souběžnou operaci.");



        CancelActiveProgressOperationForNavigation();

        var firstResult = await first;

        if (firstResult.Completed)

            throw new InvalidOperationException("Navigační cancel nezrušil aktivní progress operaci.");



        bool lateVerifierCalled = false;

        var ignoresCancellation = RunCancellableWithProgressAsync(

            "Progress stale-result smoke",

            "Backend ignoruje cancel a vrátí pozdní výsledek…",

            async _ =>

            {

                await Task.Delay(220, CancellationToken.None);

                return 42;

            },

            result =>

            {

                lateVerifierCalled = true;

                return result == 42;

            });

        await Task.Delay(60);

        CancelActiveProgressOperationForNavigation();

        var ignoredResult = await ignoresCancellation;

        if (ignoredResult.Completed)

            throw new InvalidOperationException("Pozdní výsledek backendu ignorujícího cancel byl chybně přijat.");

        if (lateVerifierCalled)

            throw new InvalidOperationException("Verifier se spustil nad stale výsledkem po zavření progress popupu.");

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



        var finishing = RunCancellableWithProgressAsync("Progress completion cancel smoke", "Complete then cancel", _ => Task.FromResult(1));

        CancelActiveProgressOperationForNavigation();

        if ((await finishing).Completed)

            throw new InvalidOperationException("Cancellation during the completion delay was accepted as success.");

        if (_progressOperationGate.CurrentCount != 1 || RootGrid.Children.Count != overlaysBefore)

            throw new InvalidOperationException("Completion cancel retained popup resources.");



        LogService.Info("regression", "PROGRESS_PREDICATE_SMOKE_OK success=true failure=false singleFlight=true navigationCancel=true staleResultDiscarded=true setupFailureRecovery=true backendFailureRecovery=true verifierFailureRecovery=true completionCancel=true");

    }
}
