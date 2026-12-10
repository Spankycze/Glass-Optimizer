using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void CheckSpeechDefinitionCasesPhase(SpeechModelOriginal missing, SpeechModelOriginal empty, SpeechModelOriginal one, bool invalid)
    {
        try { _ = DecodeSpeechModelOriginal("speech-model-original-v1|other|1|1|1"); }
        catch (InvalidDataException) { invalid = true; }
        SpeechModelSmokeCheck(invalid, "foreign ownership receipt");
        invalid = false;
        try
        {
            _ = DecodeSpeechModelOriginal(
                "speech-model-original-v1|gt.privacy.speechmodel|0|1|1");
        }
        catch (InvalidDataException) { invalid = true; }
        SpeechModelSmokeCheck(invalid, "invalid original key existence");
        invalid = false;
        try
        {
            _ = DecodeSpeechModelOriginal(
                "speech-model-original-v1|gt.privacy.speechmodel|1|1|bad");
        }
        catch (InvalidDataException) { invalid = true; }
        SpeechModelSmokeCheck(invalid, "corrupted DWORD snapshot");

        // 9. Compare both existence fields as well as the value.
        SpeechModelSmokeCheck(SpeechModelMatches(one, new SpeechModelOriginal(true, true, 1)) &&
            !SpeechModelMatches(one, new SpeechModelOriginal(true, true, 0)) &&
            !SpeechModelMatches(missing, empty), "exact original comparison");

        // 10. Strict protection against deleting foreign key data.
        SpeechModelSmokeCheck(CanRemoveSpeechModelOwnedKey(false, false, 0, false, false) &&
            CanRemoveSpeechModelOwnedKey(false, true, 1, false, true) &&
            !CanRemoveSpeechModelOwnedKey(true, true, 1, false, true) &&
            !CanRemoveSpeechModelOwnedKey(false, true, 0, false, false) &&
            !CanRemoveSpeechModelOwnedKey(false, true, 2, false, true) &&
            !CanRemoveSpeechModelOwnedKey(false, true, 1, true, true) &&
            !CanRemoveSpeechModelOwnedKey(false, true, 1, false, false),
            "strict owned leaf cleanup");
    }
}
