using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private bool TryAttachNetworkPageCachePhase(CancellationToken token, out bool refreshStarted)
    {
        var perf = System.Diagnostics.Stopwatch.StartNew();
        refreshStarted = false;
        if (_networkPageCache == null) return false;
        if (_networkAdvancedBody == null)
        {
            InvalidateNetworkPageCache();
            return false;
        }

        foreach (var element in _networkPageCache) AttachCachedElement(element);
        _networkDriverActionToken = token;
        _networkDnsActionToken = token;
        // The driver card may have been added after the page's first cache snapshot.
        if (_networkDriverCard is { } driverCard && !ContentStack.Children.Contains(driverCard))
            AttachCachedElement(driverCard);
        RefreshNetworkDriverSummaryIfExpanded();
        long attachMs = perf.ElapsedMilliseconds;

        RefreshCardsIfTweakRevisionChanged(ref _networkPageRevisionStamp);
        long refreshCardsMs = perf.ElapsedMilliseconds - attachMs;

        // Compact chrome deliberately has no hero artwork. Do not allocate
        // its 300px visual tree on cached navigation when the host is detached.
        if (!UseCompactSectionChrome && _networkHeroArtHost is { Children.Count: 0 })
            ScheduleNetworkHeroIllustration(token);
        // The tools card is created after CaptureNetworkPageCache. It may not
        // be in the original snapshot, so reattach it or reschedule the build.
        if (_networkToolsCard is { } toolsCard)
        {
            if (!ContentStack.Children.Contains(toolsCard))
                AttachCachedElement(toolsCard);
        }
        else
            ScheduleNetworkTools(token);
        if (_networkDnsPanelHost is { Children.Count: 0 })
            ScheduleNetworkDnsControlPanel(token);
        if (_networkTelemetryShellHost is { Children.Count: 0 })
            ScheduleNetworkTelemetryShell(token);
        if (_networkTweakHost is { Children.Count: 0 })
            ScheduleNetworkTweakCards(token);
        if (_networkAdvancedBody != null && _networkAdvancedBody.Children.Count < 3)
            ScheduleNetworkAdvancedControls(_networkAdvancedBody);
        long scheduleMs = perf.ElapsedMilliseconds - attachMs - refreshCardsMs;

        var now = DateTime.UtcNow;
        _networkPageCacheUsedAt = now;
        if (now - _networkCachedPanelsAt >= TimeSpan.FromSeconds(20))
        {
            _networkCachedPanelsAt = now;
            RefreshNetworkCachedPanels(token);
            refreshStarted = true;
        }
        long refreshPanelsMs = perf.ElapsedMilliseconds - attachMs - refreshCardsMs - scheduleMs;

        if (perf.ElapsedMilliseconds >= 3)
            LogService.Info("performance",
                $"NETWORK_CACHE_ATTACH attachMs={attachMs} refreshCardsMs={refreshCardsMs} scheduleMs={scheduleMs} refreshPanelsMs={refreshPanelsMs} totalMs={perf.ElapsedMilliseconds}");
        return true;
    }
}

