using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed record AiTweakPerformanceHistory(DateTime Utc, string Id, string Verdict, string Evidence,
    double ImprovementPercent, AiSystemPerformanceSample[] Baseline,
    AiSystemPerformanceSample[] Candidate, AiSystemPerformanceSample[] Reference);

public sealed partial class AiTweakRuntimeService
{
    private sealed class PerformanceState
    {
        public MeasuredTrial? Trial { get; set; }
        public List<AiTweakPerformanceHistory> History { get; set; } = new();
        public string LastEvidence { get; set; } = "No measured gains established";
    }
    private sealed class MeasuredTrial
    {
        public string Id { get; set; } = "";
        public string Phase { get; set; } = "Baseline A";
        public DateTime StartedUtc { get; set; }
        public List<AiSystemPerformanceSample> Baseline { get; set; } = new();
        public List<AiSystemPerformanceSample> Candidate { get; set; } = new();
        public List<AiSystemPerformanceSample> Reference { get; set; } = new();
    }
    private readonly bool _feedbackRequired;
    private readonly Func<DateTime> _utcNow;
    private readonly AiSystemPerformanceProbe _probe = new();
    private PerformanceState _performance = new();
    private bool _trustedPerformanceJournalKnown;
    private bool _previouslyObservedPerformanceJournal;
    private byte[]? _trustedPerformanceJournalDigest;
    private AiSystemPerformanceSample? _latestSample;
    private bool _performanceInitialized;
    private readonly object _queueGate = new();
    private Task? _worker;
    private CancellationTokenSource? _workerCancellation;
    private long _lastQueuedStamp;
    private volatile bool _productionRegistryAutomationRetired;
    private string PerformancePath => _path + ".performance.json";

    private async Task<FileStream> AcquireOwnershipLeaseAsync(CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        long startedStamp = Stopwatch.GetTimestamp();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try { return new FileStream(_path + ".lease", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (!AiTweakMonotonicTimingPolicy.HasElapsed(
                startedStamp, Stopwatch.GetTimestamp(), Stopwatch.Frequency,
                TimeSpan.FromSeconds(30)))
            {
                await Task.Delay(50, token).ConfigureAwait(false);
            }
        }
    }
    // No benchmark, registry I/O or engine wait runs on the fan caller.
    public void QueueTick(AiSystemRuntimeConfig config, bool realIdle, double load, bool gameActive, CancellationToken token)
    {
        lock (_queueGate)
        {
            if (_path == DefaultPath)
            {
                if (_productionRegistryAutomationRetired)
                    return;
                if (_worker != null && !_worker.IsCompleted)
                    return;

                _workerCancellation?.Dispose();
                _workerCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
                _workerCancellation.CancelAfter(TimeSpan.FromSeconds(30));
                var retirementToken = _workerCancellation.Token;
                _worker = Task.Run(async () =>
                {
                    try
                    {
                        await RestoreAllAsync(retirementToken).ConfigureAwait(false);
                        _productionRegistryAutomationRetired = true;
                        _lastAction = "Production registry-tweak AI retired; protected sections stay manual";
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception ex)
                    {
                        _lastError = ex.GetBaseException().Message;
                        LogService.Error("ai-performance", "Registry-tweak retirement failed", ex);
                    }
                }, CancellationToken.None);
                return;
            }

            if (_worker != null && !_worker.IsCompleted)
            {
                if (!config.Enabled || !config.TweaksEnabled || gameActive || load > 35 ||
                    !AiSharedDecisionContextService.AllowsMutation())
                    _workerCancellation?.Cancel();
                return;
            }
            if (!AiSharedDecisionContextService.AllowsMutation()) return;
            long queueStamp = Stopwatch.GetTimestamp();
            if (!AiTweakMonotonicTimingPolicy.MayQueue(
                    _lastQueuedStamp, queueStamp, Stopwatch.Frequency)) return;
            _lastQueuedStamp = queueStamp;
            _workerCancellation?.Dispose();
            _workerCancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
            _workerCancellation.CancelAfter(TimeSpan.FromSeconds(25));
            var ct = _workerCancellation.Token;
            _worker = Task.Run(async () =>
            {
                try { await TickAsync(config, realIdle, load, gameActive, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { _lastError = ex.GetBaseException().Message; LogService.Error("ai-performance", "System performance worker failed", ex); }
            }, CancellationToken.None);
        }
    }

    private const int MaxPerformanceJournalBytes = 1024 * 1024;

    private async Task<byte[]?> ReadPerformanceJournalBytesAsync(CancellationToken token)
    {
        try
        {
            // Bound the SAME bytes later validated and hashed. The .lease
            // serializes cooperating runtimes; this guard also detects
            // external writers which disregard that lease.
            await using var stream = new FileStream(PerformancePath, FileMode.Open,
                FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                8192, FileOptions.Asynchronous);
            if (stream.Length > MaxPerformanceJournalBytes)
                throw new InvalidDataException("AI measured trial journal exceeds safe size limit.");
            using var buffer = new MemoryStream((int)stream.Length);
            byte[] chunk = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(chunk, token).ConfigureAwait(false)) != 0)
            {
                if (buffer.Length + read > MaxPerformanceJournalBytes)
                    throw new InvalidDataException("AI measured trial journal grew beyond safe size limit.");
                buffer.Write(chunk, 0, read);
            }
            return buffer.ToArray();
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private async Task EnsurePerformanceJournalUnchangedAsync(CancellationToken token)
    {
        if (!_trustedPerformanceJournalKnown)
            throw new IOException("AI measured trial journal has no validated snapshot.");
        byte[]? current = await ReadPerformanceJournalBytesAsync(token).ConfigureAwait(false);
        bool unchanged = _trustedPerformanceJournalDigest is null
            ? current is null
            : current is not null &&
              CryptographicOperations.FixedTimeEquals(
                  _trustedPerformanceJournalDigest, SHA256.HashData(current));
        if (!unchanged)
            throw new IOException(
                "AI measured trial journal changed since validated lease read; refusing stale write.");
    }

    private async Task SavePerformanceAsync(CancellationToken token)
    {
        // An optimistic conflict check, NOT an atomic filesystem CAS.
        await EnsurePerformanceJournalUnchangedAsync(token).ConfigureAwait(false);
        string json = JsonSerializer.Serialize(_performance);
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        if (bytes.Length > MaxPerformanceJournalBytes)
            throw new InvalidDataException("AI measured trial journal would exceed safe size limit.");
        await AtomicFileService.WriteTextAsync(PerformancePath, json, token).ConfigureAwait(false);
        _trustedPerformanceJournalDigest = SHA256.HashData(bytes);
        _trustedPerformanceJournalKnown = true;
        _previouslyObservedPerformanceJournal = true;
    }

    private async Task LoadPerformanceAsync(CancellationToken token)
    {
        byte[]? bytes = await ReadPerformanceJournalBytesAsync(token).ConfigureAwait(false);
        // Do not silently re-trust an unrelated performance journal inside
        // the SAME recovery transaction after a collision or deletion.
        if (_trustedPerformanceJournalKnown)
        {
            bool unchanged = _trustedPerformanceJournalDigest is null
                ? bytes is null
                : bytes is not null &&
                  CryptographicOperations.FixedTimeEquals(
                      _trustedPerformanceJournalDigest, SHA256.HashData(bytes));
            if (!unchanged)
                throw new IOException("AI measured trial journal changed during active recovery.");
        }
        if (bytes is null)
        {
            // New installations legitimately start without a history file.
            // After observing a durable journal, however, its disappearance
            // is NOT evidence of a completed measured rollback. Never discard
            // known history and start a fresh experiment on that basis.
            if (_previouslyObservedPerformanceJournal)
                throw new InvalidDataException(
                    "Previously trusted AI measured trial journal disappeared.");
            _performance = new PerformanceState();
            _trustedPerformanceJournalDigest = null;
        }
        else
        {
            RejectDuplicateJournalJsonProperties(bytes);
            var restored = JsonSerializer.Deserialize<PerformanceState>(bytes)
                ?? throw new InvalidDataException("Invalid system performance trial snapshot");
            ValidatePerformanceState(restored, bytes);
            _performance = restored;
            _trustedPerformanceJournalDigest = SHA256.HashData(bytes);
            _previouslyObservedPerformanceJournal = true;
        }
        _trustedPerformanceJournalKnown = true;
    }

    private static void ValidatePerformanceState(PerformanceState state, byte[] journalBytes)
    {
        using var document = JsonDocument.Parse(journalBytes);
        var root = document.RootElement;
        // Default-initialized properties could otherwise disguise loss of
        // durable history or a missing trial phase/sample set after a crash.
        if (!root.TryGetProperty("History", out var storedHistory) ||
            storedHistory.ValueKind != JsonValueKind.Array ||
            !root.TryGetProperty("LastEvidence", out var storedEvidence) ||
            storedEvidence.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("AI measured history lacks durable required fields.");

        if (root.TryGetProperty("Trial", out var storedTrial) &&
            storedTrial.ValueKind == JsonValueKind.Object)
        {
            foreach (string property in new[]
                { "Id", "Phase", "StartedUtc", "Baseline", "Candidate", "Reference" })
            {
                if (!storedTrial.TryGetProperty(property, out _))
                    throw new InvalidDataException(
                        "AI measured trial is missing required field: " + property);
            }
        }

        if (state.History is null || state.LastEvidence is null ||
            state.History.Any(h => h is null ||
                string.IsNullOrWhiteSpace(h.Id) ||
                h.Baseline is null || h.Candidate is null || h.Reference is null))
            throw new InvalidDataException("AI measured performance history has invalid required fields.");

        if (state.Trial is not { } trial) return;
        bool phaseValid = RustNativeCore.TryValidateAiTweakTrialPhase(trial.Phase, out bool nativePhaseValid)
            ? nativePhaseValid
            : trial.Phase is ("Baseline A" or "Applying B" or
                              "Candidate B" or "Reference A" or
                              "Accepting B" or "Recovery");
        if (string.IsNullOrWhiteSpace(trial.Id) ||
            trial.StartedUtc == default ||
            trial.Baseline is null || trial.Candidate is null || trial.Reference is null ||
            !phaseValid)
            throw new InvalidDataException("AI measured trial has invalid phase or required fields.");
    }


}
