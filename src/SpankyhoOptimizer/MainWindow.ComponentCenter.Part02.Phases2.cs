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

    private async Task LoadManagedServiceStatusAsyncPhase(StackPanel host, CancellationToken token, int generation)
    {
        try
        {
            var services = await Task.Run(ServiceCatalogService.ReadRecommendedStartTypes, token).ConfigureAwait(false);
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                !string.Equals(_section, "components", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(_sub, "Služby", StringComparison.Ordinal) || host.Parent == null)
                return;

            var expected = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["CscService"] = 4,
                ["DiagTrack"] = 4,
                ["MapsBroker"] = 3,
                ["StorSvc"] = 3
            };
            int matched = expected.Count(x => services.TryGetValue(x.Key, out int mode) && mode == x.Value);
            int missing = expected.Count(x => !services.ContainsKey(x.Key));

            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration ||
                    _section != "components" || _sub != "Služby" || host.Parent == null) return;
                host.Children.Clear();
                host.Children.Add(BuildDashboardMetricGrid(
                    BuildDashboardMetric("Shoda", $"{matched}/{expected.Count}", "Doporučený Start", matched == expected.Count ? "SpankySuccessBrush" : "SpankyWarningBrush"),
                    BuildDashboardMetric("Chybí", missing.ToString(), "Nedetekované služby", missing == 0 ? "SpankySuccessBrush" : "SpankyWarningBrush"),
                    BuildDashboardMetric("Read-back", "ON", "Skutečný stav Windows", "SpankySuccessBrush"),
                    BuildDashboardMetric("Režim", "Safe", "Jen 4 řízené služby")));

                foreach (var item in expected)
                {
                    bool found = services.TryGetValue(item.Key, out int mode);
                    string actual = found ? ServiceStartTypeLabel(mode) : "Nenalezeno";
                    string wanted = ServiceStartTypeLabel(item.Value);
                    bool ok = found && mode == item.Value;
                    host.Children.Add(InsightRow(
                        item.Key,
                        $"{actual} • očekáváno {wanted}{(ok ? " • OK" : " • ODCHYLKA")}"));
                }

            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("services", "Managed service read-back failed", ex);
            if (token.IsCancellationRequested) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration ||
                    _section != "components" || _sub != "Služby" || host.Parent == null) return;
                host.Children.Clear();
                host.Children.Add(new TextBlock
                {
                    Text = "Skutečný stav služeb se nepodařilo načíst: " + ex.Message,
                    Foreground = WarningBrush(),
                    TextWrapping = TextWrapping.Wrap
                });
                host.Children.Add(QuickButton("Načíst znovu", () =>
                    LoadManagedServiceStatusAsync(host, token, generation)));
                ShowActionFeedback("Služby", ActionFeedbackKind.Failed, ex.Message);
            });
        }
    }
}

