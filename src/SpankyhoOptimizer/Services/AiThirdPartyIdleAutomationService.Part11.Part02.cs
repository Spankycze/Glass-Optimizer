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
    // Fail closed on malformed persisted owners: a corrupted/misplaced
    // journal must never authorize arbitrary service start or task enable.
    // Only IDs that this implementation can itself create are acceptable.
    private static bool IsValidPersistedOwner(string key, Owner? owner)
    {
        if (owner is null || string.IsNullOrWhiteSpace(owner.Id) ||
            string.IsNullOrWhiteSpace(owner.AppKey) || !owner.OriginalEnabled ||
            owner.AppliedUtc.Kind != DateTimeKind.Utc ||
            owner.AppliedUtc.Ticks == 0 ||
            owner.AppliedUtc > DateTime.UtcNow.AddMinutes(5) ||
            !key.Equals(Key(owner.Kind, owner.Id), StringComparison.OrdinalIgnoreCase) ||
            !HasValidOwnerTelemetry(owner))
            return false;

        if (owner.Kind is "service" or "task")
            return false;
        if (owner.Kind == "startup")
            return IsManagedJournalApp(owner.AppKey) &&
                   !string.IsNullOrWhiteSpace(owner.StartupName) &&
                   !string.IsNullOrWhiteSpace(owner.StartupCommand) &&
                   // JSON may explicitly contain null despite non-null C#
                   // annotations. Reject it, never crash journal recovery.
                   string.Equals(owner.StartupRunPath,
                       @"Software\Microsoft\Windows\CurrentVersion\Run",
                       StringComparison.OrdinalIgnoreCase) &&
                   owner.StartupView is 256 or 512 &&
                   string.Equals(owner.Id,
                       $"CurrentUser|{(Microsoft.Win32.RegistryView)owner.StartupView}|{owner.StartupRunPath}|{owner.StartupName}",
                       StringComparison.OrdinalIgnoreCase);
        return false;
    }

    private void CaptureJournalStamp(byte[]? validatedDigest = null)
    {
        var file = new FileInfo(JournalPath);
        file.Refresh();
        _journalStampExists = file.Exists;
        _journalStampLength = file.Exists ? file.Length : 0;
        _journalStampWriteUtc = file.Exists ? file.LastWriteTimeUtc : default;
        _journalDigest = file.Exists ? validatedDigest : null;
        _journalStampKnown = true;
    }

    // Read-only FileInfo metadata every 10s, never JSON parsing, service
    // enumeration or new background task. A stamp change still goes through
    // the same exclusive lease and full journal validation.
    internal static bool HasJournalStampChanged(
        bool knownExists, long knownLength, DateTime knownWriteUtc,
        bool currentExists, long currentLength, DateTime currentWriteUtc) =>
        RustNativeCore.TryThirdPartyHasJournalStampChanged(
            knownExists, knownLength, knownWriteUtc,
            currentExists, currentLength, currentWriteUtc,
            out bool changed)
            ? changed
            : knownExists != currentExists ||
              (currentExists && (knownLength != currentLength ||
                                 knownWriteUtc != currentWriteUtc));

    private bool ExternalJournalChangeDue(DateTime now)
    {
        bool probeDue = RustNativeCore.TryThirdPartyIsJournalMetadataProbeDue(
            _lastJournalMetadataProbeUtc, now, out bool nativeDue)
            ? nativeDue
            : !(_lastJournalMetadataProbeUtc.Kind == DateTimeKind.Utc &&
                now >= _lastJournalMetadataProbeUtc &&
                now - _lastJournalMetadataProbeUtc < TimeSpan.FromSeconds(10));
        if (!probeDue)
            return false;
        _lastJournalMetadataProbeUtc = now;
        if (!_journalStampKnown) return true;
        try
        {
            var file = new FileInfo(JournalPath);
            file.Refresh();
            return HasJournalStampChanged(
                _journalStampExists, _journalStampLength, _journalStampWriteUtc,
                file.Exists, file.Exists ? file.Length : 0,
                file.Exists ? file.LastWriteTimeUtc : default);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true; // Indeterminate metadata must not hide recovery.
        }
    }

    // Best-effort optimistic guard against EXTERNAL writers which ignore
    // our cross-Host .lease: reject an overwrite if the source changed
    // after our last complete, validated journal read or atomic write.
    // This is intentionally not claimed as a filesystem CAS guarantee.
    internal static bool CanReplaceJournalStamp(
        bool stampKnown, bool oldExists, long oldLength, DateTime oldUtc,
        bool diskExists, long diskLength, DateTime diskUtc) =>
        RustNativeCore.TryThirdPartyCanReplaceJournalStamp(
            stampKnown, oldExists, oldLength, oldUtc,
            diskExists, diskLength, diskUtc, out bool canReplace)
            ? canReplace
            : stampKnown && !HasJournalStampChanged(
                oldExists, oldLength, oldUtc, diskExists, diskLength, diskUtc);

    private void CaptureJournalRejectionStamp()
    {
        try
        {
            var file = new FileInfo(JournalPath);
            file.Refresh();
            _journalRejectionStamp = file.Exists
                ? (true, file.Length, file.LastWriteTimeUtc)
                : (false, 0L, default);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _journalRejectionStamp = null;
        }
    }

    private bool RejectedJournalUnchanged()
    {
        if (_journalRejectionStamp is not { } stamp) return false;
        try
        {
            var file = new FileInfo(JournalPath);
            file.Refresh();
            return !HasJournalStampChanged(
                stamp.Exists, stamp.Length, stamp.WriteUtc,
                file.Exists, file.Exists ? file.Length : 0,
                file.Exists ? file.LastWriteTimeUtc : default);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool MatchesJournalDigest(byte[]? expected, byte[]? actual) =>
        expected is { Length: 32 } && actual is { Length: 32 } &&
        CryptographicOperations.FixedTimeEquals(expected, actual);

    private bool JournalUnchangedSinceLeaseRead()
    {
        if (!_journalStampKnown) return false;
        var file = new FileInfo(JournalPath);
        file.Refresh();
        if (!CanReplaceJournalStamp(_journalStampKnown,
            _journalStampExists, _journalStampLength, _journalStampWriteUtc,
            file.Exists, file.Exists ? file.Length : 0,
            file.Exists ? file.LastWriteTimeUtc : default))
            return false;
        if (!file.Exists) return _journalDigest is null;
        if (_journalDigest is null) return false;
        // Avoid a second JSON deserialization. Under the exclusive lease
        // hash the bounded on-disk bytes only for real durable commits.
        // External writers changing data AFTER this read are not atomic-CAS
        // protected; this is intentionally a best-effort conflict guard.
        using var stream = File.OpenRead(JournalPath);
        return MatchesJournalDigest(_journalDigest,
            SHA256.HashData(ReadBoundedJournalBytes(stream).AsSpan()));
    }

    // A previously observed durable journal disappearing is NOT evidence
    // that its owned Windows resources were restored. Keep in-memory owners
    // and fail closed instead of silently forgetting service/task changes.
    private static bool MissingJournalRequiresFailClosed(
        bool stampKnown, bool previousFileExists, int activeOwners,
        int activeReferences) =>
        RustNativeCore.TryThirdPartyMissingJournalRequiresFailClosed(
            stampKnown, previousFileExists, activeOwners, activeReferences,
            out bool failClosed)
            ? failClosed
            : (stampKnown && previousFileExists) ||
              activeOwners > 0 || activeReferences > 0;

    private void ReloadJournalUnderLease()
    {
        _journalRejectionStamp = null;
        try
        {
            if (!File.Exists(JournalPath))
            {
                if (MissingJournalRequiresFailClosed(
                    _journalStampKnown, _journalStampExists,
                    _owned.Count, _references.Count))
                    throw new InvalidDataException(
                        "Previously trusted AI owner journal disappeared; ownership cannot be discarded");
                _owned.Clear();
                _feedback.Clear();
                _references.Clear();
                _learningRepairPending = false;
                _journalHealthy = true;
                _lastJournalErrorUtc = default;
                CaptureJournalStamp();
                return;
            }
            var info = new FileInfo(JournalPath);
            if (info.Length is <= 0 or > 262144)
                throw new InvalidDataException("AI app owner journal size outside safe bounds");
            using var stream = File.OpenRead(JournalPath);
            var payload = ReadBoundedJournalPayload(stream);
            var rows = DeserializeJournalStrict(payload.Text);
            if (!HasValidOwnedJournal(rows?.Owned))
                throw new InvalidDataException("Invalid AI app OWNER journal");
            // Learning can be quarantined WITHOUT losing ownership of an
            // already stopped service or disabled startup/task. Invalid
            // OWNERS remain fail-closed and must never be guessed/repaired.
            Journal safe = RecoverValidLearning(rows, out bool degraded);
            _owned.Clear();
            foreach (var pair in safe.Owned) _owned[pair.Key] = pair.Value;
            _feedback.Clear();
            if (safe.Feedback != null)
                foreach (var pair in safe.Feedback) _feedback[pair.Key] = pair.Value;
            _references.Clear();
            if (safe.References != null)
                foreach (var pair in safe.References) _references[pair.Key] = pair.Value;
            _learningRepairPending = degraded;
            _journalHealthy = true;
            _lastJournalErrorUtc = default;
            CaptureJournalStamp(payload.Digest);
        }
        catch (Exception ex)
        {
            _journalHealthy = false;
            _lastJournalErrorUtc = DateTime.UtcNow;
            // Cache deterministic content failures only; transient I/O must
            // keep the existing one-minute retry even when metadata is stable.
            if (ex is InvalidDataException or JsonException or DecoderFallbackException)
                CaptureJournalRejectionStamp();
            LogService.Error("ai-system", "Third party AI owner journal unreadable", ex);
        }
    }

    // Keep persisted AI learning small even after years of app/task cycles.
    // Never discard an active transaction or an A2 reference, and never
    // discard a feedback row that could still affect the 7-day cooldown.
    private void PruneFeedback(DateTime now)
    {
        if (_feedback.Count <= 96) return;
        // .NET 10 Dictionary.Remove does not invalidate its enumerator.
        // Walk the existing validated map in place instead of allocating a
        // full KeyValuePair snapshot whenever durable learning is pruned.
        // Active owners/A2 references are still protected from eviction.
        foreach (var pair in _feedback)
        {
            bool evictPass1 = RustNativeCore.TryThirdPartyFeedbackPruneAction(
                pair.Value.UpdatedUtc, now,
                _owned.ContainsKey(pair.Key), _references.ContainsKey(pair.Key),
                out int pruneAction)
                ? pruneAction == RustNativeCore.ThirdPartyFeedbackPruneEvictPass1
                : now - pair.Value.UpdatedUtc > TimeSpan.FromDays(30) &&
                  !_owned.ContainsKey(pair.Key) && !_references.ContainsKey(pair.Key);
            if (!evictPass1)
                continue;
            _feedback.Remove(pair.Key);
        }
        if (_feedback.Count <= 128) return;
        foreach (var key in _feedback
            .Where(x => RustNativeCore.TryThirdPartyFeedbackPruneAction(
                x.Value.UpdatedUtc, now,
                _owned.ContainsKey(x.Key), _references.ContainsKey(x.Key),
                out int pruneAction)
                ? pruneAction >= RustNativeCore.ThirdPartyFeedbackPruneEvictPass2
                : now - x.Value.UpdatedUtc > TimeSpan.FromDays(7) &&
                  !_owned.ContainsKey(x.Key) && !_references.ContainsKey(x.Key))
            .OrderBy(x => x.Value.UpdatedUtc)
            .Take(_feedback.Count - 96)
            .Select(x => x.Key).ToArray())
            _feedback.Remove(key);
    }

    // After ANY journal write failure, the host's pending owner/feedback
    // dictionaries are no longer proof of what's durable on disk. Never
    // start another native action from them: force a leased re-read next
    // retry window, preserving the last known owners until then.
    private void InvalidateJournalAfterFailedWrite(DateTime atUtc)
    {
        _journalHealthy = false;
        _journalRejectionStamp = null;
        _lastJournalErrorUtc = atUtc;
        _lastScanUtc = DateTime.MinValue;
        _lastFailedOffRestoreUtc = default;
    }
}
