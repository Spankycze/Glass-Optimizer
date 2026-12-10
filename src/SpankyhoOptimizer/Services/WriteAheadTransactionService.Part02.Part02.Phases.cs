using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class WriteAheadTransactionService
{

    internal static async Task<List<string>> RecoverOneTransactionAsyncPhase(WriteAheadTransaction tx, IReadOnlyDictionary<string, TweakDefinition> definitions, Func<TweakDefinition, CancellationToken, Task<bool>> readCurrent, Func<TweakDefinition, bool> matchesApplied, Func<TweakDefinition, CancellationToken, Task<bool>> matchesOriginal, Func<TweakDefinition, bool, CancellationToken, Task> restore, CancellationToken token, System.Collections.Generic.List<string> errors)
    {
        foreach (var item in tx.Items.Reverse())
        {
            token.ThrowIfCancellationRequested();
            if (!definitions.TryGetValue(item.Id, out var tweak))
            {
                errors.Add(item.Id + ": definice nenalezena");
                continue;
            }
            try
            {
                bool before = await readCurrent(tweak, token).ConfigureAwait(false);
                bool exactApplied = !item.Previous && item.Target && before &&
                    matchesApplied(tweak);
                RecoveryAdmission plan = PlanRecovery(item, tweak, before, exactApplied);
                switch (plan)
                {
                    case RecoveryAdmission.AlreadyOriginal:
                        // A Boolean OFF is not proof of the exact first-original.
                        if (!await matchesOriginal(tweak, token).ConfigureAwait(false))
                            errors.Add(item.Id +
                                ": logický stav souhlasí, ale původní registr a záloha se neshodují; automatické potvrzení odmítnuto.");
                        continue;
                    case RecoveryAdmission.PreserveUnownedValue:
                        errors.Add(item.Id +
                            ": stav nebo cíl se od posledního běhu změnil; " +
                            "automatická obnova odmítnuta, Windows ponechán beze změny.");
                        continue;
                    case RecoveryAdmission.RestoreExactOwnedDword:
                        token.ThrowIfCancellationRequested();
                        // Native provider also checks the applied signature
                        // immediately before mutation. Never bypass ownership.
                        if (!matchesApplied(tweak))
                            throw new InvalidOperationException(
                                "Registry hodnota se před obnovou změnila.");
                        await restore(tweak, item.Previous, token).ConfigureAwait(false);
                        bool actual = await readCurrent(tweak, token).ConfigureAwait(false);
                        if (actual != item.Previous ||
                            !await matchesOriginal(tweak, token).ConfigureAwait(false))
                            errors.Add(item.Id +
                                ": původní registry hodnota nebo její typ nebyly obnoveny podle zálohy.");
                        break;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                errors.Add(item.Id + ": " + ex.GetBaseException().Message);
            }
        }
        return errors;
    }
}
