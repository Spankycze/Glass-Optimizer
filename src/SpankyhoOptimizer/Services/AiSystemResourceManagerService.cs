using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed record AiSystemRuntimeConfig(
    bool Enabled = true,
    bool ServicesEnabled = true,
    bool ScheduledTasksEnabled = true,
    bool OptionalDevicesEnabled = true,
    bool CloudSyncEnabled = false,
    bool SelfOptimizationEnabled = true,
    int ObservationSeconds = 180,
    int ActionCooldownSeconds = 300,
    bool TweaksEnabled = true,
    bool PowerPlanEnabled = true,
    bool SecurityEnabled = true,
    bool DisableWindowsSearchIndexing = false);

public sealed record AiSystemRuntimeItemState(
    string Kind,
    string Id,
    bool Managed,
    bool Sleeping,
    string BlockedReason,
    DateTime? ObservationSinceUtc,
    DateTime? CooldownUntilUtc,
    int? OriginalServiceStart,
    bool? OriginalTaskEnabled,
    bool WasRunningBefore,
    int Rollbacks,
    string LastAction,
    DateTime? LastChangedUtc = null,
    double? BaselineLoadPercent = null,
    DateTime? VerificationStartedUtc = null,
    DateTime? VerificationLastSampleUtc = null,
    int VerificationSamples = 0,
    double VerificationLoadTotal = 0,
    bool PerformanceVerified = false,
    string VerificationPhase = "",
    double? CandidateLoadPercent = null,
    double? VerificationLoadMin = null,
    double? VerificationLoadMax = null,
    double? CandidateLoadMin = null,
    double? CandidateLoadMax = null,
    int FailedBenefitTrials = 0,
    DateTime? OriginalTaskNextRunUtc = null,
    string PendingMutation = "",
    double LastVerifiedBenefitAbsolute = 0,
    DateTime? LastBenefitVerifiedUtc = null,
    double LastVerifiedBenefitPercent = 0,
    double? BaselineAvailableRamMiB = null,
    int VerificationMemorySamples = 0,
    double VerificationMemoryTotalMiB = 0,
    double? VerificationMemoryMinMiB = null,
    double? VerificationMemoryMaxMiB = null,
    DateTime? VerificationLastMemorySnapshotUtc = null,
    int CandidateMemorySamples = 0,
    double? CandidateAvailableRamMiB = null,
    double? CandidateMemoryMinMiB = null,
    double? CandidateMemoryMaxMiB = null,
    double? LastVerifiedAvailableRamBenefitMiB = null,
    DateTime? FeatureFirstObservedUtc = null,
    DateTime? FeatureLastObservedUtc = null,
    int FeatureObservationSamples = 0,
    bool? FeatureObservedRunning = null,
    AiOptionalFeatureUsage FeatureObservedUsage = AiOptionalFeatureUsage.Unknown,
    DateTime? FeatureLastConfirmedUseUtc = null,
    DateTime? FeatureLastUsageProbeUtc = null,
    DateTime? DriverObservationLastUtc = null);

public sealed record AiSystemActionHistoryEntry(
    DateTime TimestampUtc,
    string Kind,
    string Id,
    string Action,
    string Reason);

public sealed record AiSystemRuntimeHealth(
    DateTime UpdatedUtc,
    bool Enabled,
    bool ServicesEnabled,
    bool ScheduledTasksEnabled,
    bool OptionalDevicesEnabled,
    int Managed,
    int Sleeping,
    int Blocked,
    int Restored,
    int ServiceManaged,
    int TaskManaged,
    int DeviceManaged,
    string LastAction,
    string LastError,
    double LastLoadPercent,
    bool LastGameActive,
    bool LastRealIdle,
    int ActiveVerifiedOptimizations = 0,
    int RecentVerifiedWins = 0,
    double LatestMeasuredCpuBenefitPp = 0,
    double LatestMeasuredBenefitPercent = 0,
    string LatestVerifiedTarget = "",
    DateTime? LatestVerifiedAtUtc = null,
    double? LatestMeasuredAvailableRamBenefitMiB = null);

public sealed partial class AiSystemResourceManagerService
{

    private readonly record struct DriverRegistrySnapshot(
        bool Installed,
        bool WindowsOwned,
        int Type,
        int Start,
        bool AttachedDevice);

    private static readonly string StateDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SpankyhoOptimizer");
    private static readonly string ConfigPath = Path.Combine(StateDirectory, "ai-system-runtime.json");

    private static readonly string HealthPath = Path.Combine(StateDirectory, "ai-system-runtime-health.json");

    private static readonly string ItemStatePath = Path.Combine(StateDirectory, "ai-system-runtime-items.json");

    private static readonly string ActionHistoryPath = Path.Combine(StateDirectory, "ai-system-actions.json");

    private static readonly object ActionHistoryGate = new();

    private static readonly object SnapshotGate = new();

    private static readonly JsonSerializerOptions IndentedJsonOptions = new() { WriteIndented = true };

    private static AiSystemRuntimeConfig? CachedConfig;

    private static AiSystemRuntimeHealth? CachedHealth;

    private static AiSystemRuntimeItemState[]? CachedItems;

    private static AiSystemActionHistoryEntry[]? CachedActionHistory;

    private static readonly ReusableFileMetadata ConfigMetadata = new(ConfigPath);

    private static readonly ReusableFileMetadata HealthMetadata = new(HealthPath);

    private static readonly ReusableFileMetadata ItemsMetadata = new(ItemStatePath);

    private static readonly ReusableFileMetadata ActionHistoryMetadata = new(ActionHistoryPath);

    private static FileMetadataStamp CachedConfigStamp;

    private static FileMetadataStamp CachedHealthStamp;

    private static FileMetadataStamp CachedItemsStamp;

    private static FileMetadataStamp CachedRejectedItemsStamp;

    private static DateTime CachedRejectedItemsReadUtc;

    private static bool CachedItemsRejected;

    private static FileMetadataStamp CachedActionHistoryStamp;
}
