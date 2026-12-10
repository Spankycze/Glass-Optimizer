using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class AudioEnhancementsTweakService
{

    private static (int Attempted, int Restored, int Blocked, int Disconnected) CheckAudioBestEffortRestoreCases()
    {
        int attempted = 0, restored = 0;
        (int blocked, Exception? first) = ExecuteBestEffortRestore(
            new[] { 0, 1, 2 }, CancellationToken.None, index =>
            {
                attempted++;
                if (index == 0) throw new UnauthorizedAccessException("synthetic denied");
                restored++;
            });
        if (blocked != 1 || attempted != 3 || restored != 2 ||
            first is not UnauthorizedAccessException)
            throw new InvalidOperationException(
                "Audio Enhancements denied endpoint interrupted remaining rollbacks.");
        (int disconnected, Exception? disconnectedFailure) = ExecuteBestEffortRestore(
            new[] { 0, 1 }, CancellationToken.None, index =>
            {
                if (index == 0)
                    throw new InvalidOperationException("synthetic unplugged endpoint");
            });
        if (disconnected != 1 || disconnectedFailure is not InvalidOperationException)
            throw new InvalidOperationException(
                "Audio Enhancements disconnected endpoint recovery regressed.");
        (int clean, Exception? failure) = ExecuteBestEffortRestore(
            new[] { 0, 1 }, CancellationToken.None, _ => { });
        if (clean != 0 || failure != null ||
            AudioEnhancementsOwnershipPolicy.SelectRestore(true, true, 0) !=
                AudioOwnedRestoreDecision.LeaveExternalChange ||
            AudioEnhancementsOwnershipPolicy.SelectRestore(true, true, 1) !=
                AudioOwnedRestoreDecision.RestoreOriginal ||
            AudioEnhancementsOwnershipPolicy.SelectApply(true, 0, true, 1) !=
                AudioOwnedWriteDecision.AlreadyApplied ||
            AudioEnhancementsOwnershipPolicy.SelectApply(true, 0, true, 0) !=
                AudioOwnedWriteDecision.Apply)
            throw new InvalidOperationException("Audio Enhancements ownership policy regressed.");
        return (attempted, restored, blocked, disconnected);
    }

    private static bool CheckAudioCancellationCase()
    {
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        bool cancellationHonored = false;
        try
        {
            _ = ExecuteBestEffortRestore(new[] { 0 }, canceled.Token, _ =>
                throw new InvalidOperationException("Canceled rollback attempted a write."));
        }
        catch (OperationCanceledException) { cancellationHonored = true; }
        if (!cancellationHonored)
            throw new InvalidOperationException("Audio Enhancements rollback ignored cancellation.");
        return cancellationHonored;
    }

    private static (int BlockedJournals, string Valid) CheckAudioMalformedJournalCases()
    {
        // Synthetic safety cases only: malformed rollback records cannot
        // silently default original Existed/Value and remove an unknown key.
        string endpoint = Render + @"\{11111111-1111-1111-1111-111111111111}\FxProperties";
        var original = new OriginalValue(endpoint, false, 0);
        string valid = JsonSerializer.Serialize(new[] { original });
        OriginalValue[] roundTrip = ParseJournal(valid);
        if (roundTrip.Length != 1 || roundTrip[0] != original ||
            ParseJournal(JsonSerializer.Serialize(new[] {
                new OriginalValue(endpoint, true, 9) }))[0].Value != 9)
            throw new InvalidOperationException("Audio Enhancements strict journal rejected a valid original.");
        string[] rejected = {
            "[]",
            "null",
            "[{]",
            JsonSerializer.Serialize(new { Path = endpoint }),
            JsonSerializer.Serialize(new { Path = endpoint, Existed = false }),
            valid.Replace("\"Existed\":false", "\"Existed\":false,\"Existed\":true",
                StringComparison.Ordinal),
            valid.Replace("\"Value\":0", "\"Value\":0,\"Unknown\":true",
                StringComparison.Ordinal),
            JsonSerializer.Serialize(new[] { original, original }),
            JsonSerializer.Serialize(new[] { new OriginalValue(endpoint, false, 7) }),
            JsonSerializer.Serialize(new[] { new OriginalValue(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\other",
                false, 0) })
        };
        int blockedJournals = 0;
        foreach (string json in rejected)
        {
            try { _ = ParseJournal(json); }
            catch (InvalidDataException) { blockedJournals++; }
        }
        if (blockedJournals != rejected.Length)
            throw new InvalidOperationException(
                $"Audio Enhancements unsafe journals rejected {blockedJournals}/{rejected.Length}.");
        return (blockedJournals, valid);
    }

    private static (bool OversizedRejected, bool TruncatedRejected, bool InvalidEncodingRejected, bool Utf16LeRejected, bool Utf16BeRejected, bool Utf8BomAccepted) CheckAudioBoundedJournalFileCases(string valid)
    {
        return CheckAudioBoundedJournalFileCasesPhase(valid);
    }
}

