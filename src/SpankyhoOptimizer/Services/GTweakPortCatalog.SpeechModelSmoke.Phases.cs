using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void SpeechModelSmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException(
            "SPEECH_MODEL_SMOKE_FAIL: " + scenario);
    }

    private static void CheckSpeechDefinitionCases()
    {
        // 1. Public UI and registry semantics preserved.
        TweakDefinition tweak = SpeechModelTweak();
        SpeechModelSmokeCheck(tweak.Id == SpeechModelId && tweak.Section == "privacy" &&
            tweak.Group == "Speech / Input" && !tweak.Recommended &&
            tweak.Risk == TweakRisk.Optional && !tweak.RestartRequired &&
            tweak.RequiresAdmin && tweak.RegistryHive == RegistryHive.LocalMachine &&
            tweak.RegistryPath == SpeechModelKey &&
            tweak.RegistryValueName == SpeechModelValueName &&
            tweak.RegistryEnabledValue == 0 && tweak.RevertAsync is not null &&
            tweak.RevertMode == "OriginalRegistryValue", "catalog metadata");

        // 2-5. Exact original key/value existence and original DWORD.
        SpeechModelOriginal missing = DecodeSpeechModelOriginal(
            EncodeSpeechModelOriginal(new SpeechModelOriginal(false, false, 0)));
        SpeechModelSmokeCheck(!missing.KeyExisted && !missing.ValueExisted, "originally absent key");
        SpeechModelOriginal empty = DecodeSpeechModelOriginal(
            EncodeSpeechModelOriginal(new SpeechModelOriginal(true, false, 0)));
        SpeechModelSmokeCheck(empty.KeyExisted && !empty.ValueExisted, "originally absent value");
        SpeechModelOriginal one = DecodeSpeechModelOriginal(
            EncodeSpeechModelOriginal(new SpeechModelOriginal(true, true, 1)));
        SpeechModelSmokeCheck(one.KeyExisted && one.ValueExisted && one.Value == 1, "original DWORD 1");
        SpeechModelOriginal custom = DecodeSpeechModelOriginal(
            EncodeSpeechModelOriginal(new SpeechModelOriginal(true, true, 5)));
        SpeechModelSmokeCheck(custom.Value == 5, "original DWORD 5");

        // 6-8. Never accept other feature, impossible or corrupted receipts.
        bool invalid = false;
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

    private sealed class SpeechModelSmokeState
    {
        internal int? Current { get; set; } = 1;
        internal int? Original { get; set; }
        internal bool Recorded { get; set; }
        internal int Saves { get; set; }
        internal int Applies { get; set; }
        internal int Restores { get; set; }
        internal bool Fault { get; set; }
        internal int OldApplies { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<CancellationToken, Task> Restore { get; set; } = null!;
    }

    private static SpeechModelSmokeState CreateSpeechModelSmokeState()
    {
        var state = new SpeechModelSmokeState();
        state.Capture = ct =>
        {
            SpeechModelSmokeCheck(!ct.IsCancellationRequested, "cancelled receipt storage");
            state.Saves++;
            if (!state.Recorded) { state.Original = state.Current; state.Recorded = true; }
            return Task.CompletedTask;
        };
        state.Apply = ct =>
        {
            SpeechModelSmokeCheck(!ct.IsCancellationRequested, "cancelled policy write");
            state.Applies++;
            state.Current = 0;
            return Task.CompletedTask;
        };
        state.Restore = ct =>
        {
            SpeechModelSmokeCheck(!ct.IsCancellationRequested, "cancelled restore");
            state.Restores++;
            if (!state.Recorded)
                throw new InvalidOperationException("No original state");
            state.Current = state.Original;
            return Task.CompletedTask;
        };
        return state;
    }

    private static async Task RunSpeechMutationCasesAsync(SpeechModelSmokeState state)
    {
        // 11-12. ON 1 -> 0, OFF restores 1 without a synthetic default.
        await ExecuteSpeechModelMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        SpeechModelSmokeCheck(state.Current == 0 && state.Original == 1 && state.Saves == 1 && state.Applies == 1 &&
            state.Restores == 0, "original capture before ON");
        await ExecuteSpeechModelMutationAsync(false, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        SpeechModelSmokeCheck(state.Current == 1 && state.Saves == 1 && state.Applies == 1 && state.Restores == 1,
            "exact original restoration");

        // 13. A missing state.Original DWORD stays missing.
        state.Current = null; state.Original = null; state.Recorded = false;
        await ExecuteSpeechModelMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        await ExecuteSpeechModelMutationAsync(false, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        SpeechModelSmokeCheck(state.Current is null, "missing original preserved");

        // 14. Nondefault state.Original DWORD is not rewritten to a guessed 1.
        state.Current = 5; state.Original = null; state.Recorded = false;
        await ExecuteSpeechModelMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        await ExecuteSpeechModelMutationAsync(false, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        SpeechModelSmokeCheck(state.Current == 5, "custom original preserved");

        // 15. Repeated ON does not replace the first state.Original.
        state.Current = 1; state.Original = null; state.Recorded = false;
        await ExecuteSpeechModelMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        await ExecuteSpeechModelMutationAsync(true, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        SpeechModelSmokeCheck(state.Original == 1 && state.Current == 0, "repeat ON first original");
        await ExecuteSpeechModelMutationAsync(false, state.Capture, state.Apply, state.Restore,
            CancellationToken.None);
        SpeechModelSmokeCheck(state.Current == 1, "repeat ON then restore");

        // 16. Failed first-activation receipt storage blocks any policy write.
        state.OldApplies = state.Applies;
        state.Fault = false;
        try
        {
            await ExecuteSpeechModelMutationAsync(true,
                _ => throw new IOException("atomic receipt failure"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Fault = true; }
        SpeechModelSmokeCheck(state.Fault && state.Applies == state.OldApplies, "durable receipt failure");

        // 17. OFF with missing state.Original refuses to invent a setting.
        state.Fault = false;
        try
        {
            await ExecuteSpeechModelMutationAsync(false, state.Capture, state.Apply,
                _ => throw new InvalidOperationException("no receipt"),
                CancellationToken.None);
        }
        catch (InvalidOperationException) { state.Fault = true; }
        SpeechModelSmokeCheck(state.Fault && state.Applies == state.OldApplies, "no original fails closed");
    }
}

