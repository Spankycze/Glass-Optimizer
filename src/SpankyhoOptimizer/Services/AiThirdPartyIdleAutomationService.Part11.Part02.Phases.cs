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

    private void ReloadJournalUnderLeasePhase()
    {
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
}
