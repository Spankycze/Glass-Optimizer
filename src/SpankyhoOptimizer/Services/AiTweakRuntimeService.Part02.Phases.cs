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
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiTweakRuntimeService
{

    private async Task TickJournalPhaseAsync(CancellationToken token)
    {
            // A previous lease is a finished transaction. A different
            // cooperating instance may have committed a newer trial journal
            // before THIS lease was obtained, so its digest is not a valid
            // starting point for this cycle. Load a fresh trusted snapshot
            // under the new lease; keep strict checks within the cycle.
            _trustedPerformanceJournalKnown = false;
            _trustedPerformanceJournalDigest = null;
            // Both in-process gate and cross-process lease protect ownership+trial state.
            // Capture the digest of the EXACT bytes validated by this tick;
            // a non-compliant external writer may ignore our .lease entirely.
            byte[]? journalBytes = await ReadOwnershipJournalBytesAsync(token).ConfigureAwait(false);
            if (journalBytes != null)
            {
                // System tweak IDs are case-insensitive in the live catalog.
                // JSON deserialization creates an ordinary case-sensitive
                // dictionary, which can orphan a previously owned restore
                // after a catalog casing change. Reject case-colliding keys
                // rather than choosing either owner silently.
                RejectDuplicateJournalJsonProperties(journalBytes);
                var stored = JsonSerializer.Deserialize<Dictionary<string, Ownership>>(journalBytes)
                    ?? throw new InvalidDataException("AI tweak ownership journal is null.");
                // Never restore using a journal key that points to a
                // different embedded owner. Otherwise a successful restore
                // updates a NEW key while the original managed entry stays
                // live and may be retried after restart.
                foreach (var entry in stored)
                    if (entry.Value is null ||
                        string.IsNullOrWhiteSpace(entry.Key) ||
                        string.IsNullOrWhiteSpace(entry.Value.Id) ||
                        !SameTweakId(entry.Key, entry.Value.Id) ||
                        (entry.Value.Managed &&
                            (string.IsNullOrWhiteSpace(entry.Value.Target) ||
                             string.IsNullOrWhiteSpace(entry.Value.BackupId) ||
                             string.IsNullOrWhiteSpace(entry.Value.Original) ||
                             string.IsNullOrWhiteSpace(entry.Value.Applied))))
                        throw new InvalidDataException(
                            "AI tweak ownership journal has invalid active owner identity or backup evidence.");
                _owned = new Dictionary<string, Ownership>(stored, StringComparer.OrdinalIgnoreCase);
            }
            else if (_owned.Count != 0 || (_trustedJournalKnown && _trustedJournalDigest != null))
            {
                // A deleted journal invalidates earlier in-memory ownership.
                // No restore or new native write may rely on an owner which
                // is no longer durably recorded. A new process with no prior
                // ownership may still initialize an empty journal normally.
                throw new InvalidDataException(
                    "AI tweak ownership journal disappeared during an active session.");
            }
            _trustedJournalDigest = journalBytes is null ? null : SHA256.HashData(journalBytes);
            _trustedJournalKnown = true;
    }

    private async Task<(TweakDefinition[] Defs, bool Enabled)> TickDispatchPhaseAsync(
        AiSystemRuntimeConfig config, bool realIdle, double load, bool gameActive,
        CancellationToken token, AiSystemPerformanceSample? suppliedSample)
    {
        var (defs, enabled, dispatchHandled) = await TickDispatchBranchesPhaseAsync(config, realIdle, load, gameActive, suppliedSample, token);
        if (!dispatchHandled && !gameActive && (realIdle || load <= 5) && DateTime.UtcNow >= _cooldown)
        {
            await TickDispatchScanPhaseAsync(config, defs, token);
        }
        return (defs, enabled);
    }
}

