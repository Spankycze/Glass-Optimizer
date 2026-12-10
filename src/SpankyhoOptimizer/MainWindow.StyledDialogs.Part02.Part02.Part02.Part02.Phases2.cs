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

    private async Task CheckProgressCancelledPhaseAsync()
    {
        _lastProgressVerifiedForSmoke = null;

        _ = await RunCancellableWithProgressAsync(

            "Progress smoke",

            "Ověřuji chybový výsledek…",

            _ => Task.FromResult(new[] { "synthetic-error" }),

            result => result.Length == 0,

            result => string.Join(" • ", result));

        if (_lastProgressVerifiedForSmoke != false)

            throw new InvalidOperationException("Progress predicate smoke incorrectly marked an error result as verified.");
    }

    private async Task CheckProgressDuplicatePhaseAsync()
    {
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
    }

    private async Task CheckProgressIgnoresCancelPhaseAsync()
    {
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
    }
}

