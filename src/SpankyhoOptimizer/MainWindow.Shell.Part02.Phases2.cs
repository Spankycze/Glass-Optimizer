using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void BuildDeferredSidebarBatchPhase(
        Grid root, StackPanel prepared, (string Title, string Section)[] items, int start,
        System.Diagnostics.Stopwatch phase, TaskCompletionSource<bool> done,
        TextBlock? firstPreparedLabel = null)
    {
        try
        {
            // Theme reconstruction may replace RootGrid before a queued batch runs.
            // Never attach old-theme buttons or mutate the new shell.
            if (_windowLifetimeCts.IsCancellationRequested ||
                !ReferenceEquals(RootGrid, root) || _mainTabsCompleted)
            {
                done.TrySetResult(false);
                return;
            }

            var batch = System.Diagnostics.Stopwatch.StartNew();
            // Native WinUI SVG control creation has a cold-start spike on
            // the first item. Never put more than three controls or more than
            // the 8ms soft budget into the same dispatcher callback.
            int end = start;
            while (end < items.Length && end - start < DeferredSidebarBatchSize)
            {
                var item = items[end];
                AddMainSection(prepared, item.Title, item.Section,
                    end == 0 ? firstPreparedLabel : null);
                end++;
                if (batch.ElapsedMilliseconds >= DeferredSidebarBatchBudgetMs)
                    break;
            }
            long batchMs = batch.ElapsedMilliseconds;
            _deferredSidebarBatchCount++;
            _deferredSidebarLongestBatchMs = Math.Max(_deferredSidebarLongestBatchMs, batchMs);

            if (end < items.Length)
            {
                if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal,
                    () => BuildDeferredSidebarBatch(root, prepared, items, end, phase, done)))
                    done.TrySetResult(false);
                return;
            }

            // Navigation can change while offscreen batches are being built.
            // Correct only stale selected visuals rather than repainting all
            // 21 buttons and triggering native animations unnecessarily.
            foreach (var entry in _categoryButtons)
            {
                bool shouldBeActive = string.Equals(entry.Key, _section, StringComparison.OrdinalIgnoreCase);
                if ((entry.Value.BorderThickness.Left > 0) != shouldBeActive)
                    SetCategoryButtonVisualState(entry.Value, shouldBeActive);
            }

            AttachCompletedMainTabs(prepared, phase, phase.ElapsedMilliseconds);
            done.TrySetResult(true);
        }
        catch (Exception ex)
        {
            done.TrySetException(ex);
        }
    }
}

