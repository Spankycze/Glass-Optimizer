using System;
using System.Collections.Generic;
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

    private async Task LoadStorageAdvancedAsyncPhase(StackPanel body, CancellationToken token, int generation)
    {
        try
        {
            var s = await AdvancedCenterService.GetStorageAdvancedAsync(token);
            if (token.IsCancellationRequested || generation != _navigationGeneration ||
                _section != "storage" || !ReferenceEquals(_storageAdvancedBody, body)) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested || generation != _navigationGeneration ||
                    _section != "storage" || !ReferenceEquals(_storageAdvancedBody, body)) return;
                body.Children.Clear();
                body.Children.Add(InsightRow("Oddíly a volné místo", s.Volumes));
                body.Children.Add(InsightRow("Fyzické disky", s.Physical));
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("Lazy storage advanced failed", ex);
            if (!token.IsCancellationRequested)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (token.IsCancellationRequested || generation != _navigationGeneration ||
                        _section != "storage" || !ReferenceEquals(_storageAdvancedBody, body)) return;
                    body.Children.Clear();
                    body.Children.Add(new TextBlock
                    {
                        Text = "Detail úložiště se nepodařilo načíst: " + ex.Message,
                        Foreground = WarningBrush(),
                        TextWrapping = TextWrapping.Wrap
                    });
                    body.Children.Add(QuickButton("Načíst znovu", () =>
                        LoadStorageAdvancedAsync(body, token)));
                    ShowActionFeedback("Úložiště — detail", ActionFeedbackKind.Failed, ex.Message);
                });
            }
        }
    }
}
