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

public sealed record AdaptivePowerRuntimeStatus(
    DateTime UpdatedUtc,
    string Mode,
    double LoadPercent,
    string Blocker,
    double? TemperatureC,
    double? ClockMHz,
    double? PackagePowerW,
    bool RealIdle,
    bool GameActive,
    int Epp,
    int Boost,
    string Workload = "Unknown", string EppEvidence = "",
    string TopCpuProcess = "", double TopCpuProcessPercent = 0,
    string ForegroundProcess = "",
    double? OneDriveCpuPercent = null, double? DropboxCpuPercent = null,
    int OneDriveInstanceCount = -1, int DropboxInstanceCount = -1,
    double? SearchIndexerCpuPercent = null, double? SearchProtocolHostCpuPercent = null,
    double? SearchFilterHostCpuPercent = null,
    int SearchIndexerInstanceCount = -1, int SearchProtocolHostInstanceCount = -1,
    int SearchFilterHostInstanceCount = -1,
    int ForegroundProcessId = 0,
    int OneDriveProcessId = 0, int DropboxProcessId = 0,
    int SearchIndexerProcessId = 0, int SearchProtocolHostProcessId = 0,
    int SearchFilterHostProcessId = 0,
    double? OneDriveWorkingSetMiB = null, double? DropboxWorkingSetMiB = null,
    double? SearchIndexerWorkingSetMiB = null,
    double? SearchProtocolHostWorkingSetMiB = null,
    double? SearchFilterHostWorkingSetMiB = null,
    DateTime WorkingSetObservedUtc = default,
    string SamplerSummary = "", DateTime ProcessCpuObservedUtc = default,
    long ForegroundWindowHandle = 0,
    int VerifiedPowerSettingTransitionsThisSession = 0,
    int DeferredOrdinaryTransitionEvaluationsThisSession = 0,
    string EppTrialOpportunityStatus = "",
    double? QBittorrentCpuPercent = null,
    int QBittorrentInstanceCount = -1,
    int QBittorrentProcessId = 0,
    double? QBittorrentWorkingSetMiB = null);

internal readonly record struct AdaptivePowerStatusKey(
    string Mode, bool GameActive, bool RealIdle, int Epp, int Boost, string EppEvidence)
{
    internal static AdaptivePowerStatusKey From(AdaptivePowerRuntimeStatus status) =>
        new(status.Mode, status.GameActive, status.RealIdle,
            status.Epp, status.Boost, status.EppEvidence);
}

public sealed partial class AdaptivePowerRuntimeService
{
    private const string CpuSubgroup = "54533251-82be-4824-96c1-47b60b740d00";
    private const string EppSetting = "36687f9e-e3a5-4dbf-b1dc-15eb381c6863";
    private const string BoostSetting = "be337238-0d82-4146-a960-4f3749d470c7";
    // Náběhová rampa: práh, od kterého Windows zvyšují takt, délka kroku, v němž
    // se zatížení přepočítává, a počet kroků pod poklesovým prahem, které musí
    // uběhnout, než se takt skutečně sníží. Bez nich zůstane EPP samo: Windows
    // sice chtějí být agresivnější, ale i tak přepínají takt jen po svých krocích.
    private const string PerfIncThresholdSetting = "06cadf0e-64ed-448a-8927-ce7bf90eb35d";
    private const string PerfCheckSetting = "4d2b0152-7d5c-498b-88e2-34345392a2c5";
    private const string PerfDecTimeSetting = "d8edeb9b-95cf-4f95-a73c-b061973693c8";
    private const string CoreParkMinSetting = "0cc5b647-c1df-4637-891a-dec35c318583";
    public static string StatusPath => AdaptivePowerRuntimePathPolicy.WritablePath;
    private static readonly AdaptiveRuntimeStatusReadCache<AdaptivePowerRuntimeStatus> StatusReadCache =
        new(AdaptivePowerRuntimePathPolicy.WritablePath, AdaptivePowerRuntimePathPolicy.LegacyPath);

    private enum RuntimeMode
    {
        Unknown,
        Idle,
        Balanced,
        Performance
    }

    private sealed record ProcessLoadSample(
        double TotalPercent, string TopProcess, double TopPercent,
        string ForegroundProcess, bool GameActive,
        double? OneDriveCpuPercent = null, double? DropboxCpuPercent = null,
        int OneDriveInstanceCount = 0, int DropboxInstanceCount = 0,
        double? SearchIndexerCpuPercent = null, double? SearchProtocolHostCpuPercent = null,
        double? SearchFilterHostCpuPercent = null,
        int SearchIndexerInstanceCount = 0, int SearchProtocolHostInstanceCount = 0,
        int SearchFilterHostInstanceCount = 0,
        int ForegroundProcessId = 0,
        int OneDriveProcessId = 0, int DropboxProcessId = 0,
        int SearchIndexerProcessId = 0, int SearchProtocolHostProcessId = 0,
        int SearchFilterHostProcessId = 0,
        double? OneDriveWorkingSetMiB = null, double? DropboxWorkingSetMiB = null,
        double? SearchIndexerWorkingSetMiB = null,
        double? SearchProtocolHostWorkingSetMiB = null,
        double? SearchFilterHostWorkingSetMiB = null,
        DateTime WorkingSetObservedUtc = default,
        bool HasRepresentativeCpuCoverage = false,
        double? QBittorrentCpuPercent = null,
        int QBittorrentInstanceCount = 0,
        int QBittorrentProcessId = 0,
        double? QBittorrentWorkingSetMiB = null);

    private readonly SemaphoreSlim _tickGate = new(1, 1);
    private readonly AdaptiveProcessCpuHistory _processCpuHistory = new();
    private readonly AdaptiveCpuAccessDeniedCache _cpuDeniedCache = new();
    private long _previousProcessSampleTimestamp;
    private RuntimeMode _mode = RuntimeMode.Unknown;
    private int _idleVotes;
    private int _performanceVotes;
    private int _exitPerformanceVotes;
    private int _thermalGuardVotes;
    private readonly AiWorkloadStabilizer _workloadStabilizer = new();
    private readonly AdaptivePowerEppTuner _eppTuner = new();
    private bool _loadInitialized;
    private AiCpuLoadSource _lastCpuLoadSource = AiCpuLoadSource.Unknown;
    private double _smoothedLoad;
    private long _lastApplyStamp; // periodic power readback, monotonic
    private DateTime _lastModeTransitionUtc = DateTime.MinValue;
    private long _lastModeTransitionStamp; // EPP admission, monotonic elapsed
    private DateTime _lastIdleExitUtc = DateTime.MinValue;
    private int _verifiedPowerSettingTransitions;
    private int _deferredOrdinaryTransitions;
    private DateTime _lastLogUtc = DateTime.MinValue;
    private DateTime _lastCoolingLimitLogUtc = DateTime.MinValue;
    private long _lastBaseHealStamp; // baseline repair cadence, monotonic
    private DateTime _lastDisabledRestoreUtc = DateTime.MinValue;
    private bool _wasPowerManaged;
    private DateTime _lastStatusWriteUtc = DateTime.MinValue;
    private DateTime _lastStatusFailureUtc = DateTime.MinValue;
    private DateTime _lastStatusErrorLogUtc = DateTime.MinValue;
    private DateTime _lastProcessSampleUtc = DateTime.MinValue;
    private DateTime _lastProcessSampleMetricUtc = DateTime.MinValue;
    private int _processSnapshotCacheReuses;
    private nint _lastSampledForegroundHwnd;
    private long _lastMetricProcessCpuTicks = -1;
    private readonly AdaptiveProcessSampleMetricWindow _sampleMetrics = new();
    private string _lastSamplerSummary = "Měření nákladů monitoringu se připravuje";
    private DateTime _lastWorkingSetReadUtc = DateTime.MinValue;
    private readonly Dictionary<int, double?> _workingSetByPid = new(5);
    private int _processNameRefreshCycle;
    private ProcessLoadSample _cachedProcessSample = new(0, "none", 0, string.Empty, false);
    private AdaptivePowerStatusKey? _lastCriticalStatusKey;
    private string _lastBlocker = string.Empty;

    public string LastBlocker => _lastBlocker;
    public string ModeName => _mode.ToString();
    // Same-agent consumers can use this live immutable status without a
    // redundant JSON/file-metadata round-trip on every runtime cycle.
    public AdaptivePowerRuntimeStatus? CurrentStatus { get; private set; }
    // Same tick's immutable configuration; avoids the second file metadata
    // probe in AiSystemResourceManagerService after adaptive power sampling.
    public AiSystemRuntimeConfig? CurrentAiConfig { get; private set; }
    public bool GameActive { get; private set; }
    public bool RealIdle { get; private set; }
    public double LoadPercent { get; private set; }
    public bool CpuLoadKnown { get; private set; }
    public AiWorkloadClass WorkloadClass { get; private set; } = AiWorkloadClass.Unknown;


    // No native power changes: status can share its preflight EPP value only
    // when this tick did not even attempt a mutation and plan identity matches.
}
