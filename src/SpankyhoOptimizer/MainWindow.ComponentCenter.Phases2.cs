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

    private async Task ApplyWinUtilRecommendedServicesAsyncPhase()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // Read the validated WinUtil data adapter, not a disconnected downloaded archive.
        // This retains our supported four-service scope and all native safety/read-back checks.
        var changes = await Task.Run(WinUtilServicePolicy.ReadRecommended);

        var progressResult = await RunCancellableWithProgressAsync(
            "Služby — Recommended",
            "Aplikuji doporučené nastavení služeb a ověřuji výsledek…",
            async token =>
            {
                var localErrors = new List<string>();

                try
                {
                    localErrors.AddRange(await WorkerClientService.RunAsync<string[]>(
                        "service-set-batch",
                        WorkerPayloads.Encode(new ServiceBatchRequest(changes, SkipMissing: true)),
                        TimeSpan.FromMinutes(2),
                        token));
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogService.Error("services", "Recommended service batch failed", ex);
                    localErrors.Add("Services batch: " + ex.Message);
                }

                return localErrors.ToArray();
            },
            result => result.Length == 0,
            result => result.Length == 0
                ? string.Empty
                : string.Join(" • ", result.Take(2)));
        if (!progressResult.Completed)
        {
            LogService.Info("services", "Services Recommended cancelled by user.");
            ServiceCatalogService.InvalidateCache();
            InvalidateComponentsPageCache("Služby");
            if (string.Equals(_section, "components", StringComparison.OrdinalIgnoreCase))
                await ShowSectionAsync("components");
            return;
        }
        string[] errors = progressResult.Result;

        ServiceCatalogService.InvalidateCache();
        InvalidateComponentsPageCache("Služby");
        // The worker has finished applying/verifying changes. Immediately
        // refresh the live read-back panel instead of leaving pre-apply labels.
        if (_section == "components" && _sub == "Služby")
            await ShowSectionAsync("components");
        LogService.Info("performance", $"SERVICES_RECOMMENDED_PHASE changes={changes.Length} errors={errors.Length} totalMs={sw.ElapsedMilliseconds}");

        if (errors.Length == 0)
        {
            ShowActionFeedback("Služby", ActionFeedbackKind.Verified, "Doporučené nastavení bylo aplikováno a ověřeno.");
            await ShowStyledInfoAsync("Služby — Doporučené",
                "Doporučené nastavení dostupných služeb bylo aplikováno a ověřeno. Neexistující služby byly přeskočeny; chráněné služby zůstaly beze změny.");
        }
        else
        {
            ShowActionFeedback("Služby", ActionFeedbackKind.Failed, string.Join(" • ", errors.Take(3)));
            await ShowStyledInfoAsync("Služby — část změn selhala", string.Join(Environment.NewLine, errors.Take(8)));
        }
    }
}

