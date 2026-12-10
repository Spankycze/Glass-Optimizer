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

    private void BuildBackgroundActivityPanelPhase(IReadOnlyList<StartupEntry> startup, StackPanel host, Border expander)
    {
        if (expander.Child is Expander activityExpander)
        {
            _backgroundActivityExpander = activityExpander;
            void ResumeOrRefresh()
            {
                if (_section != "startup" || !activityExpander.IsExpanded) return;
                // Startup pages are cached. Old navigation tokens are canceled
                // on leave, so resolve the CURRENT token on every expansion.
                CancellationToken currentToken = _loadCts?.Token ?? _windowLifetimeCts.Token;
                int currentGeneration = _navigationGeneration;
                if (currentToken.IsCancellationRequested ||
                    IsBackgroundActivityScanLoading(host, _backgroundActivityLoadingHost,
                        _backgroundActivityLoadingGeneration, currentGeneration) ||
                    HasFreshBackgroundActivityScan(host, _backgroundActivityLoadedHost,
                        _backgroundActivityLoadedAt, DateTime.UtcNow))
                    return;
                _backgroundActivityLoadingGeneration = currentGeneration;
                _backgroundActivityLoadingHost = host;
                if (host.Children.Count > 0 && host.Children[0] is TextBlock status)
                    status.Text = "Měřím běžící background aplikace…";
                SafeTaskService.Forget(LoadAndFinishAsync(), "startup", "On-demand background activity");
                async Task LoadAndFinishAsync()
                {
                    try
                    {
                        await LoadBackgroundActivityPanelAsync(
                            host, startup, currentGeneration, currentToken,
                            _backgroundActivityRunningOnly);
                    }
                    finally
                    {
                        FinishBackgroundActivityScan(host, currentGeneration);
                    }
                }
            }
            _backgroundActivityResume = ResumeOrRefresh;
            // Expanding runs before IsExpanded is set; defer the check until
            // the routed event has completed.
            activityExpander.Expanding += (_, _) =>
                DispatcherQueue.TryEnqueue(
                    Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, ResumeOrRefresh);
        }
    }
}
