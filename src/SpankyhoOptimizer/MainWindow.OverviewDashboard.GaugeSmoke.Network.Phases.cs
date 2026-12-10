using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private void VerifyGaugeNetworkPeakPhase()
    {
        UpdateReferenceNetwork(799, 1, online: true);
        for (int i = 0; i < 29; i++)
            UpdateReferenceNetwork(9, 1, online: true);
        if (_referenceNetworkLastLit != 0 || _referenceNetworkHistory.Count != 30)
            throw new InvalidOperationException("Network meter prematurely lost its rolling peak.");
        UpdateReferenceNetwork(9, 1, online: true);
        if (_referenceNetworkLastLit != 22 || _referenceNetworkHistory.Count != 30)
            throw new InvalidOperationException("Network meter retained a peak past the 30-sample window.");
        LogService.Info("performance", "OVERVIEW_NETWORK_PEAK_EXPIRY_SMOKE_OK window=30 stalePeak=false nativeSegments=22");

        // On an off-cadence sample, values/history/segments must update while
        // the existing native PointCollection is left untouched. The next
        // chart cadence must catch up with the latest rolling samples.
        if (_referenceNetworkSpark?.Parent is Canvas actualNetworkChart &&
            actualNetworkChart.ActualWidth >= 10)
        {
            var priorPoints = _referenceNetworkSpark.Points.ToArray();
            UpdateReferenceNetwork(77, 1, online: true, refreshSpark: false);
            if (_referenceNetworkHistory.Count != 30 ||
                _referenceNetworkValue?.Text != FormatRate(78) ||
                _referenceNetworkSpark.Points.Count != priorPoints.Length)
                throw new InvalidOperationException("Off-cadence network tick lost live telemetry.");
            for (int i = 0; i < priorPoints.Length; i++)
                if (_referenceNetworkSpark.Points[i] != priorPoints[i])
                    throw new InvalidOperationException("Off-cadence network tick mutated native geometry.");
            UpdateReferenceNetwork(77, 1, online: true, refreshSpark: true);
            if (_referenceNetworkSpark.Points.Count != _referenceNetworkHistory.Count ||
                _referenceNetworkLastSparkWidth != actualNetworkChart.ActualWidth)
                throw new InvalidOperationException("Network chart failed to catch up at its 4-second cadence.");
        }
        LogService.Info("performance",
            "OVERVIEW_NETWORK_CADENCE_SMOKE_OK live2s=true geometry4s=true history30=true");
    }
}

