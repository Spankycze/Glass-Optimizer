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

    private ProcessLoadSample SampleProcessLoadReportPhasePhase(SampleProcessLoadState state, int foregroundPid, double totalPercent, double topPercent, string foregroundProcess, RustNativeCore.AdaptiveProcessLoadSummary summary)
    {
        _cachedProcessSample = new ProcessLoadSample(
            state.NativeSummary is not null ? summary.TotalPercent : totalPercent,
            state.TopProcess,
            state.NativeSummary is not null ? summary.TopPercent : topPercent,
            foregroundProcess,
            state.GameActive,
            state.NativeSummary is not null
                ? summary.OneDrive.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    state.OneDriveInstanceCount, state.OneDriveCpuComparable, state.OneDriveCpuSeconds, state.Elapsed, state.Logical),
            state.NativeSummary is not null
                ? summary.Dropbox.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    state.DropboxInstanceCount, state.DropboxCpuComparable, state.DropboxCpuSeconds, state.Elapsed, state.Logical),
            state.OneDriveInstanceCount,
            state.DropboxInstanceCount,
            state.NativeSummary is not null
                ? summary.SearchIndexer.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    state.SearchIndexerInstanceCount, state.SearchIndexerCpuComparable, state.SearchIndexerCpuSeconds, state.Elapsed, state.Logical),
            state.NativeSummary is not null
                ? summary.SearchProtocolHost.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    state.SearchProtocolInstanceCount, state.SearchProtocolCpuComparable, state.SearchProtocolCpuSeconds, state.Elapsed, state.Logical),
            state.NativeSummary is not null
                ? summary.SearchFilterHost.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    state.SearchFilterInstanceCount, state.SearchFilterCpuComparable, state.SearchFilterCpuSeconds, state.Elapsed, state.Logical),
            state.SearchIndexerInstanceCount,
            state.SearchProtocolInstanceCount,
            state.SearchFilterInstanceCount,
            foregroundPid,
            state.OneDriveInstanceCount == 1 ? state.OneDrivePid : 0,
            state.DropboxInstanceCount == 1 ? state.DropboxPid : 0,
            state.SearchIndexerInstanceCount == 1 ? state.SearchIndexerPid : 0,
            state.SearchProtocolInstanceCount == 1 ? state.SearchProtocolPid : 0,
            state.SearchFilterInstanceCount == 1 ? state.SearchFilterPid : 0,
            state.OneDriveInstanceCount == 1 ? state.OneDriveWorkingSetMiB : null,
            state.DropboxInstanceCount == 1 ? state.DropboxWorkingSetMiB : null,
            state.SearchIndexerInstanceCount == 1 ? state.SearchIndexerWorkingSetMiB : null,
            state.SearchProtocolInstanceCount == 1 ? state.SearchProtocolWorkingSetMiB : null,
            state.SearchFilterInstanceCount == 1 ? state.SearchFilterWorkingSetMiB : null,
            _lastWorkingSetReadUtc,
            state.NativeSummary?.HasRepresentativeCpuCoverage ??
                AiProcessCpuEvidencePolicy.HasRepresentativeForegroundCoverage(
                    state.ComparableCpuCounters, state.ProcessCount, state.ForegroundCpuComparable),
            state.NativeSummary is not null
                ? summary.QBittorrent.CpuPercent
                : AiProcessCpuEvidencePolicy.Percent(
                    state.QbtInstanceCount, state.QbtCpuComparable, state.QbtCpuSeconds, state.Elapsed, state.Logical),
            state.QbtInstanceCount,
            state.QbtInstanceCount == 1 ? state.QbtPid : 0,
            state.QbtInstanceCount == 1 ? state.QbtWorkingSetMiB : null);
        // A baseline-only scan still updates process identities, but must not
        // authorize A/B/A trials, priority mutations, or repeated workload votes.
        _lastProcessSampleUtc = state.ComparableCpuWindow && state.ComparableCpuCounters > 0
            ? state.Now : default;
        ReportProcessSampleMetrics(state.Now, state.MetricDue, state.CpuBeforeTicks, state.SampleStart, state.AllocatedAtStart, state.RefreshWorkingSet, state.NativeWorkingSetReads, state.CachedWorkingSetReads, state.ForegroundFound, state.ForegroundCpuComparable, state.ComparableCpuWindow, state.Elapsed, state.ReusedProcessNames, state.NativeProcessNames, state.NativeCpuReadAttempts, state.ProcessCount, state.ComparableCpuCounters, state.InvalidCpuCounterDeltas, state.DuplicateWorkingSetCandidates, state.ProcessThreadCount, totalPercent);
        return _cachedProcessSample;
    }
}
