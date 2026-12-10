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
    // Restore-original uses the same queued engine as Apply. Freeze the
    // caller's selection before waiting for the exclusive coordinator; the
    // AI recovery path can pass a not-yet-detected definition, so IsLoaded
    // is compared with its snapshot rather than required to be true.
    private readonly record struct RestoreIntent(
        TweakDefinition Tweak, bool Current, bool Pending, bool IsLoaded);

    private static bool RestoreIntentStillCurrent(RestoreIntent intent)
    {
        if (RustNativeCore.TryTweakEngineRestoreIntentIsCurrent(
                intent.Tweak.IsBusy,
                intent.Tweak.Current, intent.Current,
                intent.Tweak.Pending, intent.Pending,
                intent.Tweak.IsLoaded, intent.IsLoaded,
                out bool isCurrent))
            return isCurrent;
        return !intent.Tweak.IsBusy &&
            intent.Tweak.Current == intent.Current &&
            intent.Tweak.Pending == intent.Pending &&
            intent.Tweak.IsLoaded == intent.IsLoaded;
    }

    public Task<IReadOnlyList<string>> RestoreOriginalAsync(IEnumerable<TweakDefinition> tweaks, CancellationToken token = default)
    {
        // Do not silently drop a selected tweak with no original-value
        // revert: the batch must explicitly reject it before any native write.
        RestoreIntent[] intents = tweaks
            // Deduplicate repeated references, not distinct definitions
            // with the same ID; restoration must reject those explicitly.
            .Distinct()
            .Select(x => new RestoreIntent(x, x.Current, x.Pending, x.IsLoaded)).ToArray();
        return OperationCoordinator.RunExclusiveAsync<IReadOnlyList<string>>(
            "tweak-engine",
            ct => RestoreOriginalCoreAsync(intents, ct),
            TimeSpan.FromMinutes(10),
            token);
    }

    private static readonly System.Buffers.SearchValues<char> RestoreBatchDelimiters =
        System.Buffers.SearchValues.Create("\t\r\n");

    private static async Task<IReadOnlyList<string>> RestoreOriginalCoreAsync(RestoreIntent[] intents, CancellationToken token)
    {
        var errors = new List<string>();
        // Fail closed before restoring anything: the original-value backup
        // belongs to an ID, so two different definitions sharing an ID
        // cannot safely restore each other's Windows state.
        var (canUseNativeRestoreBatch, restoreRowsBuilder) = PrepareRestoreBatch(intents, token);
        var validationError = ValidateRestoreBatch(canUseNativeRestoreBatch, restoreRowsBuilder, intents, token);
        if (validationError != null) return validationError;

        await RestoreIntentsLoopAsync(intents, errors, token);
        return errors;
    }
}
