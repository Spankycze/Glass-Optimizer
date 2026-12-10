using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class TweakEngine
{

    private static (bool CanUseNativeRestoreBatch, System.Text.StringBuilder RestoreRowsBuilder) PrepareRestoreBatch(
        RestoreIntent[] intents, CancellationToken token)
    {
        bool canUseNativeRestoreBatch = true;
        var restoreRowsBuilder = new System.Text.StringBuilder(intents.Length * 64);
        foreach (RestoreIntent intent in intents)
        {
            token.ThrowIfCancellationRequested();
            TweakDefinition c = intent.Tweak;
            string id = c.Id ?? string.Empty;
            string regPath = c.RegistryPath ?? string.Empty;
            string regValue = c.RegistryValueName ?? string.Empty;
            if (id.AsSpan().IndexOfAny(RestoreBatchDelimiters) >= 0 ||
                regPath.AsSpan().IndexOfAny(RestoreBatchDelimiters) >= 0 ||
                regValue.AsSpan().IndexOfAny(RestoreBatchDelimiters) >= 0)
            {
                canUseNativeRestoreBatch = false;
                break;
            }
            restoreRowsBuilder.Append(id).Append('\t')
                .Append(c.RegistryHive.HasValue ? '1' : '0').Append('\t')
                .Append(c.RegistryHive.HasValue ? (int)c.RegistryHive.Value : 0).Append('\t')
                .Append(regPath).Append('\t')
                .Append(regValue).Append('\t')
                .Append(c.RevertAsync != null ? '1' : '0').Append('\n');
        }
        return (canUseNativeRestoreBatch, restoreRowsBuilder);
    }

    private static IReadOnlyList<string>? ValidateRestoreBatch(
        bool canUseNativeRestoreBatch, System.Text.StringBuilder restoreRowsBuilder, RestoreIntent[] intents, CancellationToken token)
    {
        if (canUseNativeRestoreBatch &&
            RustNativeCore.TryTweakEngineValidateRestoreBatch(
                restoreRowsBuilder.ToString(), out int batchCode, out int failedIdx))
        {
            if (batchCode == RustNativeCore.TweakRestoreBatchErrDuplicateOrEmptyId)
                return new[] { "Obnova zablokována: duplicitní nebo prázdná identita tweaku." };
            if (batchCode == RustNativeCore.TweakRestoreBatchErrDuplicateRegistryTarget)
                return new[] { "Obnova zablokována: více tweaků míří na stejnou hodnotu registru." };
            if (batchCode == RustNativeCore.TweakRestoreBatchErrMissingRevert &&
                failedIdx >= 0 && failedIdx < intents.Length)
                return new[] { intents[failedIdx].Tweak.Name +
                    ": obnova zablokována: explicitní original-value revert není dostupný." };
        }
        else
        {
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenRegistryTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (RestoreIntent intent in intents)
            {
                token.ThrowIfCancellationRequested();
                TweakDefinition candidate = intent.Tweak;
                if (string.IsNullOrWhiteSpace(candidate.Id) || !seenIds.Add(candidate.Id))
                    return new[] { "Obnova zablokována: duplicitní nebo prázdná identita tweaku." };
                if (candidate.RegistryHive is { } hive &&
                    !string.IsNullOrWhiteSpace(candidate.RegistryPath) &&
                    !string.IsNullOrWhiteSpace(candidate.RegistryValueName) &&
                    !seenRegistryTargets.Add(
                        $"{(int)hive}|{candidate.RegistryPath.TrimEnd('\\')}|{candidate.RegistryValueName}"))
                    return new[] { "Obnova zablokována: více tweaků míří na stejnou hodnotu registru." };
                // Validate the WHOLE batch, not just the next item. Otherwise a
                // later unsupported restore could strand already-restored items.
                if (candidate.RevertAsync == null)
                    return new[] { candidate.Name +
                        ": obnova zablokována: explicitní original-value revert není dostupný." };
            }
        }
        // Reject an already-stale later item before restoring an earlier
        // item. Keep the per-item recheck below for changes during I/O.
        if (intents.Any(intent => !RestoreIntentStillCurrent(intent)))
            return new[] { "Obnova zablokována: výběr nebo stav některého tweaku se během čekání změnil." };
        return null;
    }

}
