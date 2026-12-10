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
    private async Task PreserveOverrideAsync(Ownership row, CancellationToken token)
    {
        _owned[row.Id] = row with { Managed = false, Suppressed = true, ManualOverride = true, Reason = "Manual override preserved" };
        _lastAction = "Preserved manual override " + row.Id;
        await PersistAsync(token).ConfigureAwait(false);
    }

    private async Task RestoreOwnedAsync(TweakDefinition t, Ownership row, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        string current = await _backend.CaptureAsync(t, timeout.Token).ConfigureAwait(false);
        if (_feedbackRequired && _performance.Trial != null)
            await EnsurePerformanceJournalUnchangedAsync(timeout.Token).ConfigureAwait(false);
        if (current == row.Original)
        {
            // The original is already present before OUR restore. This may be
            // an external/manual reversal or crash recovery after an earlier
            // native restore. Relinquish ownership and conservatively suppress
            // future automatic reapplication instead of silently re-enabling.
            _owned[row.Id] = row with
            {
                Managed = false, Suppressed = true, ManualOverride = true,
                Reason = "Original already present; external change or recovered restore preserved"
            };
            _lastAction = "Preserved already-original value " + row.Id;
        }
        else if (current != row.Applied) { await PreserveOverrideAsync(row, timeout.Token).ConfigureAwait(false); return; }
        else
        {
            await EnsureOwnershipJournalUnchangedAsync(timeout.Token).ConfigureAwait(false);
            await _backend.RestoreAsync(t, row.BackupId, row.Original, timeout.Token).ConfigureAwait(false);
            if (await _backend.CaptureAsync(t, timeout.Token).ConfigureAwait(false) != row.Original)
                throw new InvalidOperationException("AI restore read-back failed: " + t.Id);
            _owned[row.Id] = row with { Managed = false, Reason = "Original value restored" };
            _restored++; _lastAction = "Restored " + t.Id;
        }
        await PersistAsync(timeout.Token).ConfigureAwait(false);
    }

    private static void RejectDuplicateJournalJsonProperties(byte[] bytes)
    {
        using var document = JsonDocument.Parse(bytes);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("AI journal root must be a JSON object.");

        // Dictionary deserialization silently keeps the last exact duplicate.
        // Validate the raw JSON tree first so no ambiguous owner/backup fields
        // are discarded before our ownership checks can inspect them.
        static void Walk(JsonElement element, bool isRoot = false)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                // Root case aliases retain the established dictionary
                // collision guard. An OWNERSHIP FIELD differs only in case
                // must be rejected too, including across serializer versions.
                var names = new HashSet<string>(
                    isRoot ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
                foreach (var property in element.EnumerateObject())
                {
                    if (!names.Add(property.Name))
                        throw new InvalidDataException(
                            "AI journal contains duplicate JSON properties.");
                    Walk(property.Value);
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray()) Walk(item);
            }
        }

        Walk(document.RootElement, isRoot: true);
    }

    private async Task<byte[]?> ReadOwnershipJournalBytesAsync(CancellationToken token)
    {
        try
        {
            await using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 8192, FileOptions.Asynchronous);
            // A corrupted or hostile journal must never allocate unbounded RAM.
            if (stream.Length > MaxOwnershipJournalBytes)
                throw new InvalidDataException("AI tweak ownership journal exceeds safe size limit.");
            using var buffer = new MemoryStream((int)stream.Length);
            byte[] chunk = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(chunk, token).ConfigureAwait(false)) != 0)
            {
                if (buffer.Length + read > MaxOwnershipJournalBytes)
                    throw new InvalidDataException("AI tweak ownership journal grew beyond safe size limit.");
                buffer.Write(chunk, 0, read);
            }
            return buffer.ToArray();
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private async Task EnsureOwnershipJournalUnchangedAsync(CancellationToken token)
    {
        if (!_trustedJournalKnown)
            throw new IOException("AI tweak ownership journal has no validated snapshot.");
        byte[]? current = await ReadOwnershipJournalBytesAsync(token).ConfigureAwait(false);
        bool unchanged = _trustedJournalDigest is null
            ? current is null
            : current is not null &&
              CryptographicOperations.FixedTimeEquals(
                  _trustedJournalDigest, SHA256.HashData(current));
        if (!unchanged)
            throw new IOException(
                "AI tweak ownership journal changed since validated lease read; refusing stale write.");
    }

    private async Task PersistAsync(CancellationToken token)
    {
        // Detect writers which ignore our exclusive cross-process .lease.
        // Hash verification before replacement is optimistic, not filesystem CAS.
        await EnsureOwnershipJournalUnchangedAsync(token).ConfigureAwait(false);
        string json = JsonSerializer.Serialize(_owned);
        await AtomicFileService.WriteTextAsync(_path, json, token).ConfigureAwait(false);
        _trustedJournalDigest = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        _trustedJournalKnown = true;
    }
}
