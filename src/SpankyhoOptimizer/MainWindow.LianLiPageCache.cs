using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    // The fan page is the only heavyweight section that used to rebuild roughly a
    // thousand WinUI elements on every visit while its TextBlock references were
    // also pinned by the _lianLi* fields, so nothing about it could be released.
    private List<UIElement>? _lianLiPageCache;
    private DateTime _lianLiPageCacheUsedAt;
    private Grid? _lianLiRgbHost;

    private static readonly TimeSpan LianLiPageCacheTtl = TimeSpan.FromSeconds(60);

    private bool TryAttachLianLiPageCache(CancellationToken token, int generation)
    {
        if (_lianLiPageCache is not { Count: > 0 })
            return false;

        // A detached controller has to fall back to the full build, which is the
        // only place that renders the "device not present" outcome.
        FanAgentHealth? health = FanProfileService.ReadHealthStatus();
        if (health != null &&
            DateTime.UtcNow - health.UpdatedUtc <= TimeSpan.FromSeconds(10) &&
            !health.HidOk)
        {
            InvalidateLianLiPageCache();
            return false;
        }

        foreach (var element in _lianLiPageCache)
            AttachCachedElement(element, deferHostInvalidation: true);

        ContentStack.InvalidateMeasure();
        ContentStack.InvalidateArrange();
        _contentLayerHost?.InvalidateMeasure();
        PageHost?.InvalidateMeasure();

        if (!_lianLiRgbStudioRendered && _lianLiRgbHost is { } rgbHost)
            SafeTaskService.Forget(
                LoadLianLiRgbStudioDeferredAsync(rgbHost, true, FanProfileService.Load(), token, generation),
                "lianli",
                "Deferred RGB Studio render");

        StartFanTelemetry(token, generation);
        _lianLiPageCacheUsedAt = DateTime.UtcNow;
        return true;
    }

    private void CaptureLianLiPageCache()
    {
        _lianLiPageCache ??= SnapshotChildren(ContentStack);
        _lianLiPageCacheUsedAt = DateTime.UtcNow;
    }

    private void InvalidateLianLiPageCache()
    {
        _lianLiPageCache = null;
        _lianLiStatus = null;
        _lianLiCpuTempText = null;
        _lianLiCpuSensorText = null;
        _lianLiTargetRpmText = null;
        _lianLiAgentStatusText = null;
        Array.Clear(_lianLiRpmTexts, 0, _lianLiRpmTexts.Length);
        _lianLiRgbPreview = null;
        _lianLiRgbHost = null;
        _lianLiRgbStudioRendered = false;
        _lianLiPreviewBrush = null;
        _lianLiPageCacheUsedAt = default;
        _lianLiTelemetryGeneration = -1;
    }
}
