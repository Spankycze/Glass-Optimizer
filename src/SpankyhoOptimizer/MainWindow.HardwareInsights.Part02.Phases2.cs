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

    private async Task LoadStorageHealthAsyncPhase(StackPanel body, CancellationToken token)
    {
        int generation = _navigationGeneration;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Task<IReadOnlyList<StorageDeviceInsight>> diskTask = SystemInsightService.GetStorageAsync(token);
        try
        {
            if (!diskTask.IsCompleted)
            {
                LogService.Info("performance", $"STORAGE_HEALTH_UI_FALLBACK waitMs={sw.ElapsedMilliseconds} immediate=true");
                RenderStorageHealth(body, Array.Empty<StorageDeviceInsight>(), BuildFastStorageFallback(), generation);
                SafeTaskService.Forget(CompleteStorageHealthAsync(diskTask, body, generation, token), "storage", "Deferred storage health details");
                return;
            }

            LogService.Info("performance", $"STORAGE_HEALTH_UI_READY waitMs={sw.ElapsedMilliseconds} cached=true");
            RenderStorageHealth(body, await diskTask.ConfigureAwait(false), null, generation);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            LogService.Error("Storage insight failed", ex);
            if (!token.IsCancellationRequested && generation == _navigationGeneration && _section == "storage" && ReferenceEquals(_storageHealthBody, body))
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (token.IsCancellationRequested || generation != _navigationGeneration || _section != "storage" || !ReferenceEquals(_storageHealthBody, body) || body.Parent == null) return;
                    body.Children.Clear();
                    body.Children.Add(new TextBlock
                    {
                        Text = "Stav NVMe / SSD se nepodařilo načíst: " + ex.Message,
                        Foreground = WarningBrush(),
                        TextWrapping = TextWrapping.Wrap
                    });
                    body.Children.Add(QuickButton("Načíst znovu", () =>
                        LoadStorageHealthAsync(body, token)));
                    ShowActionFeedback("NVMe / SSD health", ActionFeedbackKind.Failed, ex.Message);
                });
            }
        }
    }
}

