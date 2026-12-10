using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    internal async Task RunNetworkDeferredRenderSmokeAsyncPhase(int expectedTweaks)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            bool advancedReady = _networkAdvancedBody != null &&
                !(_networkAdvancedBody.Children.Count == 1 &&
                  _networkAdvancedBody.Children[0] is TextBlock loading &&
                  loading.Text.StartsWith("Načítám", StringComparison.OrdinalIgnoreCase));
            if (advancedReady &&
                (_networkDnsPanelHost?.Children.Count ?? 0) == 1 &&
                (_networkTelemetryShellHost?.Children.Count ?? 0) == 1 &&
                _networkToolsCard != null && ContentStack.Children.Contains(_networkToolsCard) &&
                _networkToolsRow?.Children.Count == 3 &&
                (UseCompactSectionChrome || _networkHeroArtHost?.Children.Count == 1) &&
                CountClassicTweakCards(_networkTweakHost) == expectedTweaks &&
                !_networkDnsPanelQueued && !_networkTweakQueued &&
                !_networkTelemetryShellQueued && !_networkToolsQueued && !_networkHeroArtQueued)
                break;
            await Task.Delay(50);
        }
        if (_networkAdvancedBody == null ||
            (_networkAdvancedBody.Children.Count == 1 &&
             _networkAdvancedBody.Children[0] is TextBlock pending &&
             pending.Text.StartsWith("Načítám", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Network deferred Advanced NIC controls did not complete.");
        if ((_networkDnsPanelHost?.Children.Count ?? 0) != 1 ||
            (_networkTelemetryShellHost?.Children.Count ?? 0) != 1 ||
            _networkToolsCard == null || !ContentStack.Children.Contains(_networkToolsCard) ||
            _networkToolsRow?.Children.Count != 3 ||
            (!UseCompactSectionChrome && _networkHeroArtHost?.Children.Count != 1) ||
            CountClassicTweakCards(_networkTweakHost) != expectedTweaks ||
            _networkDnsPanelQueued || _networkTweakQueued ||
            _networkTelemetryShellQueued || _networkToolsQueued || _networkHeroArtQueued)
            throw new InvalidOperationException(
                $"Network generation handoff incomplete: dns={_networkDnsPanelHost?.Children.Count ?? -1} telemetry={_networkTelemetryShellHost?.Children.Count ?? -1} tools={_networkToolsCard != null && ContentStack.Children.Contains(_networkToolsCard)} toolButtons={_networkToolsRow?.Children.Count ?? -1} hero={_networkHeroArtHost?.Children.Count ?? -1} tweaks={CountClassicTweakCards(_networkTweakHost)}/{expectedTweaks} queued={_networkDnsPanelQueued}/{_networkTweakQueued}/{_networkTelemetryShellQueued}/{_networkToolsQueued}/{_networkHeroArtQueued}.");
        LogService.Info("NETWORK_DEFERRED_SMOKE_OK hops=3 dns=1 telemetry=1 tools=1 queued=false");
    }
}
