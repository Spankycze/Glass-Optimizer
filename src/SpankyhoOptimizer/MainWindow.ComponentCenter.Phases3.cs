using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;
using SpankyhoOptimizer.ViewModels;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task CompleteServiceUiDeferredAsyncPhase(CancellationToken token, int generation, System.Diagnostics.Stopwatch firstPaint)
    {
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "components" || _sub != "Služby") return;

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            actions.Children.Add(PrimaryQuickButton("Použít doporučené", ApplyWinUtilRecommendedServicesAsync));
            actions.Children.Add(ComponentRecommendedCtaButton("Podle používání", ShowComponentsContextDialogAsync));
            actions.Children.Add(QuickButton("Obnovit stav", async () =>
            {
                // This panel reads four live registry keys directly;
                // no need to invalidate the expensive all-services catalog.
                InvalidateComponentsPageCache("Služby");
                await ShowSectionAsync("components");
            }));

            ContentStack.Children.Add(BuildModernSectionHero(
                "components",
                "Služby",
                "Bezpečné doporučené nastavení služeb s následným ověřením.",
                "SLUŽBY",
                "4 řízené změny • stav se ověřuje proti Windows",
                actions));

            // Compose both surfaces in the same low-priority dispatcher pass.
            // This preserves navigation cancellation and prevents a redundant
            // second layout invalidation 35 ms later.
            var statusHost = new StackPanel { Spacing = 8 };
            statusHost.Children.Add(new TextBlock
            {
                Text = "Načítám skutečný stav služeb…",
                Foreground = TextSecondaryBrush()
            });
            ContentStack.Children.Add(BuildSectionSurface(
                "components",
                "Skutečný stav služeb",
                "CscService • DiagTrack • MapsBroker • StorSvc",
                statusHost));
            SafeTaskService.Forget(
                LoadManagedServiceStatusAsync(statusHost, token, generation),
                "services",
                "Managed service read-back");
            LogService.Info("performance",
                $"SERVICES_FIRST_PAINT heroAndStatusShellMs={firstPaint.Elapsed.TotalMilliseconds:F2} passes=1 delayMs=32");
        });
    }
}
