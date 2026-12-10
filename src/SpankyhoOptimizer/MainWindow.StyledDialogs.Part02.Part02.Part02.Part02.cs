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

    internal async Task RunProgressPredicateSmokeAsync()

    {
        int overlaysBefore = await CheckProgressSetupPhaseAsync();
        await CheckProgressSetupFailurePhaseAsync(overlaysBefore);
        await CheckProgressSuccessPhaseAsync();
        await CheckProgressCancelledPhaseAsync();
        await CheckProgressDuplicatePhaseAsync();
        await CheckProgressIgnoresCancelPhaseAsync();
        await CheckProgressVerifierPhaseAsync(overlaysBefore);
        await CheckProgressFinishingPhaseAsync(overlaysBefore);
    }
}
