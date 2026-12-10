using System;
using System.Collections.Generic;
using System.Linq;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    internal async Task RunToggleStateConsistencySmokeAsyncPhase()
    {
        bool simulatedActual = true;
        var applyReadback = new TweakDefinition
        {
            Id = "smoke.ui.apply-final-readback",
            Section = "smoke",
            Group = "Apply readback",
            Name = "Apply readback",
            Description = "In-memory post-Apply state check",
            RequiresAdmin = false,
            DetectAsync = _ => Task.FromResult(simulatedActual)
        };
        applyReadback.IsLoaded = true;
        applyReadback.Current = true;
        applyReadback.Pending = false; // newer choice after confirmed Apply(true)
        await _engine.DetectAsync(new[] { applyReadback });
        if (!applyReadback.Current || applyReadback.Pending || !applyReadback.IsDirty)
            throw new InvalidOperationException(
                "Post-Apply readback lost the user's newer Pending selection.");

        // No newer edit: real external drift must update BOTH fields so the
        // confirmed target comparison can report failure instead of success.
        applyReadback.Pending = true;
        simulatedActual = false;
        await _engine.DetectAsync(new[] { applyReadback });
        if (applyReadback.Current || applyReadback.Pending || !applyReadback.IsLoaded)
            throw new InvalidOperationException(
                "Post-Apply drift readback did not reconcile the Windows state.");

        LogService.Info("ui", "TOGGLE_STATE_CONSISTENCY_SMOKE_OK virtual=true classic=true visual=true applyPendingPreserved=true driftReconciled=true");
    }
}
