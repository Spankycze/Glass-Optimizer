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
    private List<UIElement>? _networkPageCache;
    private StackPanel? _networkTelemetryShellHost;
    private bool _networkTelemetryShellQueued;
    private int _networkTelemetryShellQueuedGeneration = -1;
    private StackPanel? _networkTelemetryBody;
    private StackPanel? _networkLiveBody;
    private StackPanel? _networkTweakHost;
    private bool _networkTweakQueued;
    private int _networkTweakQueuedGeneration = -1;
    private TextBlock? _networkRealtekSummary;
    private Border? _networkDriverCard;
    private CancellationToken _networkDriverActionToken;
    private CancellationToken _networkDnsActionToken;
    private DateTime _networkDriverSummaryAt;
    private int _networkDriverSummaryLoadingGeneration = -1;
    private DateTime _networkCachedPanelsAt;
    private DateTime _networkPageCacheUsedAt;
    private long _networkPageRevisionStamp;

    private bool TryAttachNetworkPageCache(CancellationToken token, out bool refreshStarted)
    {
        return TryAttachNetworkPageCachePhase(token, out refreshStarted);
    }
    private void CaptureNetworkPageCache()
    {
        _networkPageCache = SnapshotChildren(ContentStack);
        _networkCachedPanelsAt = DateTime.UtcNow;
        _networkPageCacheUsedAt = DateTime.UtcNow;
        _networkPageRevisionStamp = CurrentTweakRevisionStamp();
    }

    private void RefreshNetworkCachedPanels(CancellationToken token)
    {
        if (_networkTelemetryBody != null)
            SafeTaskService.Forget(LoadNetworkTelemetryAsync(_networkTelemetryBody, token), "network", "Cached network telemetry");
        if (_networkLiveBody != null)
            SafeTaskService.Forget(LoadNetworkLiveStatusAsync(_networkLiveBody, token), "network", "Cached network live status");
        RefreshNetworkDriverSummaryIfExpanded();
    }

    private void RefreshNetworkLiveAfterMutation(CancellationToken token)
    {
        if (token.IsCancellationRequested || _section != "network") return;

        int generation = _navigationGeneration;
        StackPanel? telemetryHost = _networkTelemetryBody;
        StackPanel? liveHost = _networkLiveBody;
        _networkCachedPanelsAt = DateTime.UtcNow;

        if (generation != _navigationGeneration || _section != "network") return;
        SafeTaskService.Forget(HydrateNetworkHeroAsync(token), "network", "Refresh network hero after mutation");
        if (telemetryHost != null && ReferenceEquals(_networkTelemetryBody, telemetryHost))
            SafeTaskService.Forget(LoadNetworkTelemetryAsync(telemetryHost, token), "network", "Refresh telemetry after mutation");
        if (liveHost != null && ReferenceEquals(_networkLiveBody, liveHost))
            SafeTaskService.Forget(LoadNetworkLiveStatusAsync(liveHost, token), "network", "Refresh live status after mutation");
    }

    private void InvalidateNetworkPageCache()
    {
        _networkPageCache = null;
        _networkTelemetryShellHost = null;
        _networkTelemetryShellQueued = false;
        _networkTelemetryShellQueuedGeneration = -1;
        _networkTelemetryBody = null;
        _networkLiveBody = null;
        _networkDnsPanelHost = null;
        _networkDnsPanelQueued = false;
        _networkDnsPanelQueuedGeneration = -1;
        _networkDnsChartHost = null;
        _networkDnsStatus = null;
        _networkHeroState = null;
        _networkHeroArtHost = null;
        _networkHeroArtQueued = false;
        _networkHeroArtQueuedGeneration = -1;
        _networkMtuStatus = null;
        _networkTweakHost = null;
        _networkTweakQueued = false;
        _networkTweakQueuedGeneration = -1;
        _networkToolsRow = null;
        _networkToolsCard = null;
        _networkToolsQueued = false;
        _networkToolsQueuedGeneration = -1;
        _networkAdvancedBody = null;
        _networkAdvancedLoadGeneration++;
        _networkAdvancedLoadQueued = false;
        _networkRealtekSummary = null;
        _networkDriverCard = null;
        _networkDriverActionToken = default;
        _networkDnsActionToken = default;
        _networkDriverSummaryAt = default;
        _networkDriverSummaryLoadingGeneration = -1;
        _networkCachedPanelsAt = default;
        _networkPageCacheUsedAt = default;
        _networkPageRevisionStamp = 0;
    }
}

