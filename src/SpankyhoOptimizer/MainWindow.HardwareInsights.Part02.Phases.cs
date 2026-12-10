using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void RenderStorageHealthPhase(StackPanel body, IReadOnlyList<StorageDeviceInsight> disks, string? fallback, int generation)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (generation != _navigationGeneration ||
                _section != "storage" ||
                !ReferenceEquals(_storageHealthBody, body)) return;
            body.Children.Clear();
            if (disks.Count == 0)
            {
                body.Children.Add(new TextBlock { Text = fallback ?? "Detailní stav disků se načítá na pozadí.", Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap });
                return;
            }

            int healthyCount = disks.Count(x => x.Health.Equals("Healthy", StringComparison.OrdinalIgnoreCase));
            int trimCount = disks.Count(x => x.TrimEnabled == true);
            int trimKnownCount = disks.Count(x => x.TrimEnabled.HasValue);
            double hottest = disks.Where(x => x.TemperatureC.HasValue && x.TemperatureC.Value > 0)
                .Select(x => x.TemperatureC!.Value)
                .DefaultIfEmpty(0)
                .Max();
            body.Children.Add(BuildDashboardMetricGrid(
                BuildDashboardMetric("Disky", disks.Count.ToString(), "Detekované jednotky"),
                BuildDashboardMetric("Healthy", $"{healthyCount}/{disks.Count}", "Storage health", healthyCount == disks.Count ? "SpankySuccessBrush" : "SpankyWarningBrush"),
                BuildDashboardMetric("TRIM", $"{trimCount}/{trimKnownCount}", trimKnownCount == 0 ? "Stav neznámý" : "Zapnuto", trimKnownCount == 0 ? "SpankyWarningBrush" : trimCount == trimKnownCount ? "SpankySuccessBrush" : "SpankyWarningBrush"),
                BuildDashboardMetric("Teplota", hottest > 0 ? $"{hottest:0} °C" : "N/A", "Nejvyšší dostupná")));

            foreach (var d in disks)
            {
                var item = new StackPanel { Spacing = 4 };
                var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
                title.Children.Add(new TextBlock { Text = d.Name, FontWeight = FontWeights.SemiBold, Foreground = TextPrimaryBrush(), TextWrapping = TextWrapping.Wrap });
                title.Children.Add(Badge(d.Health.Equals("Healthy", StringComparison.OrdinalIgnoreCase) ? "HEALTHY" : d.Health.ToUpperInvariant(), d.Health.Equals("Healthy", StringComparison.OrdinalIgnoreCase) ? "SpankySuccessBrush" : "SpankyWarningBrush"));
                item.Children.Add(title);
                item.Children.Add(new TextBlock { Text = $"{d.MediaType} • {d.BusType} • {d.SizeGb:0.0} GB • {d.Operational}", FontSize = 11, Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap });
                string temp = d.TemperatureC.HasValue && d.TemperatureC.Value > 0 ? $" • {d.TemperatureC.Value:0} °C" : string.Empty;
                string firmware = string.IsNullOrWhiteSpace(d.Firmware) ? "FW N/A" : "FW " + d.Firmware;
                string trimText = d.TrimEnabled switch { true => "zapnutý", false => "vypnutý", _ => "nezjištěn" };
                item.Children.Add(new TextBlock { Text = $"TRIM {trimText} • {firmware}{temp} • Driver {d.DriverProvider} {d.DriverVersion}", FontSize = 10.5, Foreground = TextSecondaryBrush(), TextWrapping = TextWrapping.Wrap });
                body.Children.Add(new Border { Background = SectionCardBackgroundBrush(), BorderBrush = SectionBorderBrush(), BorderThickness = new Thickness(_darkTheme ? 1.15 : 1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Child = item });
            }
        });
    }
}
