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

    private static string CheckAudioMutexEvidence()
    {
        string mutexEvidence = RunAudioMutexCancellationSmoke();
        // A fresh capture must not treat an outside 0 -> 1 transition as
        // our own successful write, or a later rollback might revert it.
        // An older durable journal, however, can legitimately reflect our
        // already-applied 1 from an interrupted previous attempt.
        if (AudioEnhancementsOwnershipPolicy.SelectApplyForNewCapture(
                true, 0, true, 1) != AudioOwnedWriteDecision.Conflict ||
            AudioEnhancementsOwnershipPolicy.SelectApplyForNewCapture(
                false, 0, true, 1) != AudioOwnedWriteDecision.Conflict ||
            AudioEnhancementsOwnershipPolicy.SelectApplyForNewCapture(
                true, 7, true, 1) != AudioOwnedWriteDecision.Conflict ||
            AudioEnhancementsOwnershipPolicy.SelectApplyForNewCapture(
                true, 0, true, 0) != AudioOwnedWriteDecision.Apply ||
            AudioEnhancementsOwnershipPolicy.SelectApplyForNewCapture(
                false, 0, false, 0) != AudioOwnedWriteDecision.Apply ||
            AudioEnhancementsOwnershipPolicy.SelectApply(
                true, 0, true, 1) != AudioOwnedWriteDecision.AlreadyApplied)
            throw new InvalidOperationException(
                "Audio fresh-capture preflight can misattribute an external change.");
        return mutexEvidence;
    }

    private static void CheckAudioRestoreContinuationCases()
    {
        // Test partial failure and cancellation without touching HKLM or the user's journal.
        int restoredOk = 0;
        (List<int> unresolved, Exception? deniedReason, bool wasCancelled) =
            ExecuteRestoreWithPending(new[] { 0, 1, 2 }, CancellationToken.None, index =>
            {
                if (index == 1) throw new UnauthorizedAccessException("synthetic protected endpoint");
                restoredOk++;
            });
        if (restoredOk != 2 || unresolved.Count != 1 || unresolved[0] != 1 ||
            deniedReason is not UnauthorizedAccessException || wasCancelled)
            throw new InvalidOperationException("Audio partial restore journal failed to retain only blocked endpoints.");
        int continued = 0;
        (List<int> volatilePending, Exception? transientFailure, bool volatileCancelled) =
            ExecuteRestoreWithPending(new[] { 0, 1, 2, 3 }, CancellationToken.None, index =>
            {
                if (index == 1) throw new ArgumentException("synthetic changed endpoint type");
                if (index == 2) throw new System.ComponentModel.Win32Exception(5,
                    "synthetic vendor registry read failed");
                continued++;
            });
        if (continued != 2 || volatilePending.Count != 2 || volatilePending[0] != 1 ||
            volatilePending[1] != 2 || transientFailure is not ArgumentException ||
            volatileCancelled)
            throw new InvalidOperationException("Audio rollback stopped after independent vendor failures.");
        (List<int> numericPending, Exception? numericFailure, bool numericCancelled) =
            ExecuteRestoreWithPending(new[] { 0, 1, 2, 3 }, CancellationToken.None, index =>
            {
                if (index == 1) throw new FormatException("synthetic malformed DWORD");
                if (index == 2) throw new OverflowException("synthetic DWORD conversion overflow");
            });
        if (numericCancelled || numericPending.Count != 2 ||
            numericPending[0] != 1 || numericPending[1] != 2 ||
            numericFailure is not FormatException)
            throw new InvalidOperationException("Audio numeric read lost rollback endpoints.");
        using var interrupted = new CancellationTokenSource();
        (List<int> interruptedPending, _, bool interruptedCancelled) =
            ExecuteRestoreWithPending(new[] { 0, 1, 2 }, interrupted.Token, index =>
            {
                if (index != 0) throw new InvalidOperationException("Later endpoint was reached.");
                interrupted.Cancel();
                throw new OperationCanceledException(interrupted.Token);
            });
        if (!interruptedCancelled || interruptedPending.Count != 3 ||
            interruptedPending[0] != 0 || interruptedPending[1] != 1 ||
            interruptedPending[2] != 2)
            throw new InvalidOperationException("Audio in-flight cancel dropped current endpoint journal.");
        using var partialCancel = new CancellationTokenSource();
        (List<int> cancelledPending, _, bool cancelledPartway) =
            ExecuteRestoreWithPending(new[] { 0, 1, 2 }, partialCancel.Token,
                index => { if (index == 0) partialCancel.Cancel(); });
        if (!cancelledPartway || cancelledPending.Count != 2 ||
            cancelledPending[0] != 1 || cancelledPending[1] != 2)
            throw new InvalidOperationException("Audio cancel did not retain unattempted journal entries.");
    }

    private static void CheckAudioEndpointPartialCases()
    {
        string firstEndpoint = Render + @"\{11111111-1111-1111-1111-111111111111}\FxProperties";
        string inputEndpoint = Capture + @"\{33333333-3333-3333-3333-333333333333}\FxProperties";
        if (!DescribeEndpoint(firstEndpoint).StartsWith("výstup {11111111", StringComparison.Ordinal) ||
            !DescribeEndpoint(inputEndpoint).StartsWith("vstup {33333333", StringComparison.Ordinal) ||
            DescribeEndpoint(@"SOFTWARE\Unrelated\Key") != "neznámé zvukové zařízení")
            throw new InvalidOperationException("Audio endpoint permission diagnostics regressed.");
        string secondEndpoint = Render + @"\{22222222-2222-2222-2222-222222222222}\FxProperties";
        string partialTestFile = Path.Combine(Path.GetTempPath(),
            "SpankyAudioPartial-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var originals = new[]
            {
                new OriginalValue(firstEndpoint, true, 0),
                new OriginalValue(secondEndpoint, false, 0)
            };
            File.WriteAllText(partialTestFile, JsonSerializer.Serialize(originals),
                new UTF8Encoding(false));
            AtomicFileService.WriteText(partialTestFile,
                JsonSerializer.Serialize(new[] { originals[1] }));
            OriginalValue[] compacted = ReadJournalFile(partialTestFile);
            if (compacted.Length != 1 || compacted[0] != originals[1])
                throw new InvalidOperationException("Audio partial journal atomic compaction failed.");
        }
        finally { if (File.Exists(partialTestFile)) File.Delete(partialTestFile); }
    }
}

