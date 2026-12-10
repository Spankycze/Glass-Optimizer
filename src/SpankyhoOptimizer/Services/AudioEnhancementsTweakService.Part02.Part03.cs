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

    internal static string RunPermissionFlowSmoke()
    {
        string mutexEvidence = CheckAudioMutexEvidence();
        CheckAudioRestoreContinuationCases();
        CheckAudioEndpointPartialCases();
        var (attempted, restored, blocked, disconnected) = CheckAudioBestEffortRestoreCases();
        bool cancellationHonored = CheckAudioCancellationCase();
        var (blockedJournals, validJournal) = CheckAudioMalformedJournalCases();
        var (oversizedRejected, truncatedRejected, invalidEncodingRejected, utf16LeRejected, utf16BeRejected, utf8BomAccepted) =
            CheckAudioBoundedJournalFileCases(validJournal);
        return $"AUDIO_PERMISSION_ROLLBACK_SMOKE_OK attempted={attempted} restored={restored} " +
            $"blocked={blocked} disconnectedRetained={disconnected} cancellationHonored={cancellationHonored} " +
            $"validJournal=true malformedRejected={blockedJournals} " +
            $"boundedFile=true truncatedRejected={truncatedRejected} oversizedRejected={oversizedRejected} " +
            $"invalidEncodingRejected={invalidEncodingRejected} utf8BomAccepted={utf8BomAccepted} " +
            $"utf16LeRejected={utf16LeRejected} utf16BeRejected={utf16BeRejected} {mutexEvidence}";
    }

    private const int MaxJournalBytes = 512 * 1024;
}
