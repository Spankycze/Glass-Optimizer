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

    private sealed class BackgroundRenderState
    {
        internal required StackPanel Host { get; init; }
        internal required IReadOnlyList<StartupEntry> Startup { get; init; }
        internal required IReadOnlyList<BackgroundActivityState> States { get; init; }
        internal CancellationToken Token { get; init; }
        internal long ScanMs { get; init; }
        internal int Generation { get; init; }
        internal bool RunningOnly { get; init; }
        internal bool ShowRunningOnly { get; set; }
        internal TextBlock? NoRunningNotice { get; set; }
        internal Button? FilterButton { get; set; }
        internal int LiveProcesses { get; set; }
        internal double TrackedRamMb { get; set; }
    }

    private void BuildBackgroundRenderHeader(BackgroundRenderState render)
    {
        render.Host.Children.Clear();

        int refreshSourceScan = render.Host.Tag is int currentScan ? currentScan : -1;
        render.Host.Children.Add(QuickButton("Obnovit procesy", () =>
            RefreshBackgroundActivityFromUiAsync(render.Host, render.Startup, refreshSourceScan)));

        // Filtering never changes process measurements or preferences.
        // Preserve all WinUI cards/buttons: only toggle visibility in place.
        render.ShowRunningOnly = render.RunningOnly;
        render.NoRunningNotice = null;
        render.FilterButton = null;
        render.FilterButton = QuickButton(render.ShowRunningOnly ? "Zobrazit všechny" : "Jen běžící", () =>
        {
            if (_section != "startup" ||
                !ReferenceEquals(_backgroundActivityExpander?.Content, render.Host))
                return Task.CompletedTask;
            render.ShowRunningOnly = !render.ShowRunningOnly;
            _backgroundActivityRunningOnly = render.ShowRunningOnly;
            // QuickButton restores its content after the click task completes.
            // Queue the new label after that shared action wrapper unwinds.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () =>
                {
                    if (render.FilterButton != null && render.FilterButton.Parent != null)
                        render.FilterButton.Content = render.ShowRunningOnly ? "Zobrazit všechny" : "Jen běžící";
                });
            foreach (UIElement child in render.Host.Children)
            {
                if (child is Border { Tag: BackgroundActivityState entry } card)
                    card.Visibility = render.ShowRunningOnly && entry.ProcessCount == 0
                        ? Visibility.Collapsed : Visibility.Visible;
            }
            if (render.NoRunningNotice != null)
                render.NoRunningNotice.Visibility = render.ShowRunningOnly ? Visibility.Visible : Visibility.Collapsed;
            return Task.CompletedTask;
        });
        render.Host.Children.Add(render.FilterButton);
    }

    private bool BuildBackgroundRenderStats(BackgroundRenderState render)
    {
        render.LiveProcesses = 0;
        render.TrackedRamMb = 0;
        foreach (var state in render.States)
        {
            render.LiveProcesses += state.ProcessCount;
            render.TrackedRamMb += state.WorkingSetMb;
        }
        render.Host.Children.Add(new TextBlock
        {
            Text = $"Sken {render.ScanMs} ms • sledováno {render.States.Count} aplikací • {render.LiveProcesses} procesů • RAM {render.TrackedRamMb:0} MB (součet sledovaných)",
            Foreground = TextSecondaryBrush(),
            TextWrapping = TextWrapping.Wrap
        });

        if (render.States.Count == 0)
        {
            render.Host.Children.Add(new TextBlock
            {
                Text = "Žádná sledovaná background aplikace neběží ani nemá aktivní render.Startup položku.",
                Foreground = TextSecondaryBrush(),
                TextWrapping = TextWrapping.Wrap
            });
            return true;
        }

        if (render.LiveProcesses == 0)
        {
            render.NoRunningNotice = new TextBlock
            {
                Text = "Momentálně neběží žádná sledovaná aplikace.",
                Foreground = TextSecondaryBrush(),
                Visibility = render.ShowRunningOnly ? Visibility.Visible : Visibility.Collapsed
            };
            render.Host.Children.Add(render.NoRunningNotice);
        }
        return false;
    }

}
