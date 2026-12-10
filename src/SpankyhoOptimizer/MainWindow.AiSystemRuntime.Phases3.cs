using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task LoadAiRuntimeBodyDeferredAsyncPhase(
        StackPanel host, int generation, CancellationToken token)
    {
        try
        {
            // Profile IO and first-use JSON/JIT work must never occupy the dispatcher.
            AiRuntimePageSnapshot snapshot =
                await ReadAiRuntimePageSnapshotAsync(token);
            token.ThrowIfCancellationRequested();
            if (generation != _navigationGeneration || _section != "ai-runtime")
                return;

            host.Children.Clear();
            await RenderAiRuntimeBodyAsync(host, snapshot, generation, token);
            token.ThrowIfCancellationRequested();
            if (generation != _navigationGeneration || _section != "ai-runtime") return;
            SchedulePageScrollPolicyRefresh();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            LogService.Error("ai-runtime", "Runtime status load failed", ex);
            if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "ai-runtime")
                return;
            host.Children.Clear();
            host.Children.Add(new TextBlock
            {
                Text = "Stav AI runtime se nepodařilo načíst.",
                Foreground = WarningBrush(),
                TextWrapping = TextWrapping.Wrap
            });
            host.Children.Add(QuickButton("Načíst znovu", () =>
                LoadAiRuntimeBodyDeferredAsync(host, generation, token)));
        }
    }
}

