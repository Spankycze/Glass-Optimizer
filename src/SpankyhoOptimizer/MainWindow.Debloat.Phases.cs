using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;
using SpankyhoOptimizer.ViewModels;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task RefreshDebloatDetailsAndUiAsyncPhase(
        DebloatRowViewModel[] rows,
        IReadOnlyList<InstalledAppInfo> displayedSnapshot,
        CancellationToken token,
        int generation)
    {
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var freshSummary = await InstalledAppService.GetInstalledAsync(
                token, forceRefresh: true, includeLogos: false);
            token.ThrowIfCancellationRequested();

            // Package-ID equality alone misses renamed apps, publisher/risk
            // changes and recommended/protected status changes. The scanner
            // emits stable display-name order, so compare complete records.
            // A truly unchanged inventory should not tear down the entire
            // ItemsRepeater and recreate every Debloat row.
            bool inventoryChanged = !AreDebloatSummariesEquivalent(displayedSnapshot, freshSummary);

            if (inventoryChanged)
            {
                LogService.Info("debloat",
                    $"Deferred summary refresh changed inventory old={displayedSnapshot.Count} new={freshSummary.Count} ms={sw.ElapsedMilliseconds}");
                if (generation == _navigationGeneration && _section == "debloat")
                    QueueDebloatRerender(token, generation, "Deferred Debloat inventory rerender");
                return;
            }

            long summaryMs = sw.ElapsedMilliseconds;
            await EnrichDebloatLogosAsync(rows, token);
            LogService.Info("debloat",
                $"Deferred summary refresh unchanged count={freshSummary.Count} summaryMs={summaryMs} totalMs={sw.ElapsedMilliseconds}");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { LogService.Error("debloat", "Deferred one-pass detail refresh failed", ex); }
    }
}

