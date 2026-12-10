using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiThirdPartyIdleAutomationService
{
    // This exception is reserved exclusively for admission checks that run
    // BEFORE any Windows write. Only these failures may safely discard the
    // write-ahead owner; unknown/partial mutations must keep recovery.
    private sealed class PrewriteAdmissionException(string message)
        : InvalidOperationException(message);

    private sealed record Owner(
        string Kind, string Id, string AppKey, DateTime AppliedUtc,
        bool OriginalEnabled, bool OriginallyRunning,
        string StartupName = "", string StartupCommand = "",
        string StartupRunPath = "", int StartupView = 0, bool Pending = true,
        double? BaselineCpuPercent = null, double? BaselineRamMiB = null,
        int FeedbackSamples = 0, double SumCpuPercent = 0, double SumRamMiB = 0,
        DateTime LastFeedbackSampleUtc = default,
        double? MinCpuPercent = null, double? MaxCpuPercent = null,
        double? MinRamMiB = null, double? MaxRamMiB = null,
        int? OriginalServiceStartMode = null);
    private sealed record FeedbackOutcome(
        DateTime UpdatedUtc, string Verdict, int Samples,
        double? CpuDropPercentPoints = null, double? AvailableRamGainMiB = null,
        string AppKey = "");
    private sealed record ReferenceTrial(
        string Id, string AppKey, DateTime RestoredUtc,
        double BaselineCpu, double BaselineRamMiB,
        double CandidateCpu, double CandidateRamMiB,
        int Samples = 0, double CpuSum = 0, double RamSum = 0,
        DateTime LastSampleUtc = default,
        double? MinCpu = null, double? MaxCpu = null,
        double? MinRamMiB = null, double? MaxRamMiB = null);
    private sealed record Journal(
        Dictionary<string, Owner> Owned,
        Dictionary<string, FeedbackOutcome>? Feedback = null,
        Dictionary<string, ReferenceTrial>? References = null);
    private static readonly string JournalPath =
        Path.Combine(LogService.Root, "ai-third-party-idle-ownership.json");
    // Strict UTF-8 decoder is stateless for these one-shot GetString calls;
    // do not allocate a new Encoding on every journal load or UI visit.
    private static readonly UTF8Encoding StrictJournalUtf8 = new(false, true);
    private readonly Dictionary<string, Owner> _owned =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FeedbackOutcome> _feedback =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ReferenceTrial> _references =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _absentSince =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _externallyOverriddenUntil =
        new(StringComparer.OrdinalIgnoreCase);
    private bool _journalHealthy = true;
    private bool _learningRepairPending;
    private DateTime _lastJournalErrorUtc;
    private DateTime _lastScanUtc = DateTime.MinValue;
    // Last validated journal identity. Poll only metadata between ordinary
    // scans to discover a second RuntimeHost's newly owned resources.
    private bool _journalStampKnown;
    private bool _journalStampExists;
    private long _journalStampLength;
    private DateTime _journalStampWriteUtc;
    // Digest is only evaluated during a validated load or a real journal
    // commit, never during the periodic 10-second metadata-only probe.
    private byte[]? _journalDigest;
    private (bool Exists, long Length, DateTime WriteUtc)? _journalRejectionStamp;
    private DateTime _lastJournalMetadataProbeUtc;
    private DateTime _lastUrgentProbeUtc;
    private DateTime _lastObservationUtc;
    // GUI and RuntimeHost are separate processes. Keep only the last
    // validated preference object so a changed KEEP choice can break an
    // idle window without waiting for the full Windows inventory.
    private UserFeatureProfile? _lastObservedFeatureProfile;
    private DateTime _lastFailedOffRestoreUtc;
    private bool? _lastAiEnabled;
    private bool? _lastServicesEnabled;
    private bool? _lastTasksEnabled;

    // Low-overhead operational measurements, one aggregate report every
    // 15 minutes. Never create a sampler thread or log on individual ticks.
    private readonly object _perfGate = new();
    private DateTime _perfReportAtUtc = DateTime.UtcNow;
    private long _perfTicks, _perfWallTicks, _perfMaxTicks;
    private long _perfLeaseAcquired, _perfStartupScans, _perfAppScans;
    private long _perfStartupSkips;
    private long _perfAppInventorySkips;
    // Timings are Stopwatch deltas from EXISTING native reads, not extra
    // scans or CPU sampling. Interlocked counters need no per-tick objects.
    private long _perfJournalLoadTicks, _perfJournalLoadMaxTicks;
    private long _perfStartupLoadTicks, _perfStartupLoadMaxTicks;
    private long _perfAppLoadTicks, _perfAppLoadMaxTicks;
    private double _perfLastCpuTotalSec = double.NaN;
    // Monotonic CPU interval denominator: wall-clock adjustments (time sync
    // or daylight saving) cannot fabricate CPU spikes or negative usage.
    private long _perfLastCpuClockTicks;

    // Read only the tiny persistent outcome summary on navigation to the AI
    // page; no new background poll and no Windows service/task inspection.
    internal static AiThirdPartyFeedbackView[] ReadFeedbackForUi()
    {
        try
        {
            var file = new FileInfo(JournalPath);
            if (!file.Exists || file.Length is <= 0 or > 262144)
                return Array.Empty<AiThirdPartyFeedbackView>();
            using var stream = File.OpenRead(JournalPath);
            Journal? journal = DeserializeJournalStrict(
                ReadBoundedJournalText(stream));
            return SelectTrustedFeedbackForUi(journal, DateTime.UtcNow);
        }
        catch (Exception)
        {
            // An in-progress journal swap must not break AI navigation.
            return Array.Empty<AiThirdPartyFeedbackView>();
        }
    }


}
