using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AdaptivePowerRuntimeService
{

    private void SampleFallbackProcessAppsPhasePhase(SampleFallbackScanState scanState, string name, TimeSpan cpu, bool canReuseMemory, TimeSpan previousCpu)
    {
        if (canReuseMemory)
        {
            double delta = (cpu - previousCpu).TotalSeconds;
            if (delta > 0)
            {
                scanState.TotalCpuSeconds += delta;
                if (name.Equals("OneDrive", StringComparison.OrdinalIgnoreCase))
                    scanState.OneDriveCpuSeconds += delta;
                else if (name.Equals("Dropbox", StringComparison.OrdinalIgnoreCase))
                    scanState.DropboxCpuSeconds += delta;
                else if (name.Equals("EpicGamesLauncher", StringComparison.OrdinalIgnoreCase))
                    scanState.EpicCpuSeconds += delta;
                else if (name.Equals("qbittorrent", StringComparison.OrdinalIgnoreCase))
                    scanState.QbtCpuSeconds += delta;
                else if (name.Equals("SearchIndexer", StringComparison.OrdinalIgnoreCase))
                    scanState.SearchIndexerCpuSeconds += delta;
                else if (name.Equals("SearchProtocolHost", StringComparison.OrdinalIgnoreCase))
                    scanState.SearchProtocolCpuSeconds += delta;
                else if (name.Equals("SearchFilterHost", StringComparison.OrdinalIgnoreCase))
                    scanState.SearchFilterCpuSeconds += delta;
                if (delta > scanState.TopCpuSeconds)
                {
                    scanState.TopCpuSeconds = delta;
                    scanState.TopProcess = name;
                }
            }
        }
    }
}
