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

public sealed partial class AiTweakRuntimeService
{

    private async Task LoadPerformanceAsyncPhase(CancellationToken token)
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
}

