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

    private void SampleFallbackProcessAppsPhasePhase(
        SampleFallbackScanState scanState, RustNativeCore.AdaptiveProcessCpuSnapshotRow nativeProcess, AdaptiveProcessSnapshotEntry snapshotProcess, int processId, string name, TimeSpan cpu, bool cpuKnown, bool previouslySeen, bool canReuseMemory, TimeSpan previousCpu)
    {
        if (name.Equals("OneDrive", StringComparison.OrdinalIgnoreCase))
        {
            scanState.OneDriveInstanceCount++;
            scanState.OneDrivePid = processId;
            scanState.OneDriveCpuComparable = canReuseMemory;
            scanState.OneDriveMemoryTarget = scanState.OneDriveInstanceCount == 1 ? snapshotProcess : null;
            scanState.OneDriveMemoryReusable = canReuseMemory;
        }
        else if (name.Equals("Dropbox", StringComparison.OrdinalIgnoreCase))
        {
            scanState.DropboxInstanceCount++;
            scanState.DropboxPid = processId;
            scanState.DropboxCpuComparable = canReuseMemory;
            scanState.DropboxMemoryTarget = scanState.DropboxInstanceCount == 1 ? snapshotProcess : null;
            scanState.DropboxMemoryReusable = canReuseMemory;
        }
        else if (name.Equals("EpicGamesLauncher", StringComparison.OrdinalIgnoreCase))
        {
            scanState.EpicInstanceCount++;
            scanState.EpicPid = processId;
            scanState.EpicCpuComparable = canReuseMemory;
            scanState.EpicMemoryTarget = scanState.EpicInstanceCount == 1 ? snapshotProcess : null;
            scanState.EpicMemoryReusable = canReuseMemory;
        }
        else if (name.Equals("qbittorrent", StringComparison.OrdinalIgnoreCase))
        {
            scanState.QbtInstanceCount++;
            scanState.QbtPid = processId;
            scanState.QbtCpuComparable = canReuseMemory;
            scanState.QbtMemoryTarget = scanState.QbtInstanceCount == 1 ? snapshotProcess : null;
            scanState.QbtMemoryReusable = canReuseMemory;
        }
        else if (name.Equals("SearchIndexer", StringComparison.OrdinalIgnoreCase))
        {
            scanState.SearchIndexerInstanceCount++;
            scanState.SearchIndexerPid = processId;
            scanState.SearchIndexerCpuComparable = canReuseMemory;
            scanState.SearchIndexerMemoryTarget = scanState.SearchIndexerInstanceCount == 1 ? snapshotProcess : null;
            scanState.SearchIndexerMemoryReusable = canReuseMemory;
        }
        else if (name.Equals("SearchProtocolHost", StringComparison.OrdinalIgnoreCase))
        {
            scanState.SearchProtocolInstanceCount++;
            scanState.SearchProtocolPid = processId;
            scanState.SearchProtocolCpuComparable = canReuseMemory;
            scanState.SearchProtocolMemoryTarget = scanState.SearchProtocolInstanceCount == 1 ? snapshotProcess : null;
            scanState.SearchProtocolMemoryReusable = canReuseMemory;
        }
        else if (name.Equals("SearchFilterHost", StringComparison.OrdinalIgnoreCase))
        {
            scanState.SearchFilterInstanceCount++;
            scanState.SearchFilterPid = processId;
            scanState.SearchFilterCpuComparable = canReuseMemory;
            scanState.SearchFilterMemoryTarget = scanState.SearchFilterInstanceCount == 1 ? snapshotProcess : null;
            scanState.SearchFilterMemoryReusable = canReuseMemory;
        }

        SampleFallbackProcessAppsPhasePhase(scanState, name, cpu, canReuseMemory, previousCpu);
    }
}

