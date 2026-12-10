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
    public Task DetectAsync(
        IEnumerable<TweakDefinition> tweaks, CancellationToken token = default,
        bool resetPending = false)
    {
        var items = tweaks.ToArray();
        // Background reads must never discard a user-edited Pending value.
        // Only explicit post-Apply or cancellation reconciliation resets it.
        return OperationCoordinator.RunExclusiveAsync("tweak-engine",
            ct => DetectCoreAsync(items, ct, resetPending), TimeSpan.FromMinutes(5), token);
    }

    private async Task DetectCoreAsync(
        IEnumerable<TweakDefinition> tweaks, CancellationToken token, bool resetPending)
    {
        var items = tweaks as TweakDefinition[] ?? tweaks.ToArray();
        if (items.Length == 0) return;

        HardwareSnapshot? hardwareSnapshot = null;
        if (items.Any(x => !string.Equals(x.HardwareScope, "Any", StringComparison.OrdinalIgnoreCase)))
            hardwareSnapshot = await HardwareSnapshotService.GetAsync(false, token).ConfigureAwait(false);

        // Partition once instead of Where.ToArray + Except(HashSet).ToArray.
        // Exact old Except semantics: custom commands are de-duplicated by
        // TweakDefinition identity, registry rows preserve their original order.
        List<TweakDefinition>? registry = null;
        List<TweakDefinition>? commands = null;
        HashSet<TweakDefinition>? seenCommands = null;
        foreach (TweakDefinition tweak in items)
        {
            if (tweak.RegistryHive.HasValue && tweak.RegistryPath != null &&
                tweak.RegistryValueName != null && tweak.RegistryEnabledValue.HasValue)
            {
                (registry ??= new List<TweakDefinition>()).Add(tweak);
            }
            else if ((seenCommands ??= new HashSet<TweakDefinition>()).Add(tweak))
            {
                (commands ??= new List<TweakDefinition>()).Add(tweak);
            }
        }
        var hives = registry is null
            ? Array.Empty<IGrouping<RegistryHive, TweakDefinition>>()
            : registry.GroupBy(x => x.RegistryHive!.Value).ToArray();

        // Most pages contain only custom OR registry tweaks. Do not launch an
        // empty parallel branch when that domain has no actual work.
        Task registryTask = hives.Length == 0 ? Task.CompletedTask : Parallel.ForEachAsync(
            hives,
            new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = token },
            (hiveGroup, ct) =>
            {
                DetectRegistryHive(hiveGroup.Key, hiveGroup.ToArray(), hardwareSnapshot, ct, resetPending);
                return ValueTask.CompletedTask;
            });

        int commandParallelism = RustNativeCore.TryTweakCoreCommandParallelism(
            Environment.ProcessorCount, out int nativeParallelism)
            ? nativeParallelism
            : Math.Clamp(Environment.ProcessorCount / 2, 3, 6);

        Task commandTask = commands is null ? Task.CompletedTask : Parallel.ForEachAsync(
            commands,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = commandParallelism,
                CancellationToken = token
            },
            (tweak, ct) => new ValueTask(DetectOneAsync(tweak, hardwareSnapshot, ct, resetPending)));

        await Task.WhenAll(registryTask, commandTask).ConfigureAwait(false);
    }

    public Task DetectFreshAsync(IEnumerable<TweakDefinition> tweaks, TimeSpan maxAge, CancellationToken token = default)
    {
        DateTime nowUtc = DateTime.UtcNow;
        var cutoff = nowUtc - maxAge;
        // A cached detection timestamp from the future is not fresh: wall
        // clock rollback must force a new native read, not freeze the row.
        // Most refreshes reuse already-verified tweaks. Avoid a LINQ closure,
        // enumerator and empty result array when an indexed page is fresh.
        // Stale records keep the exact original selection/cancellation path.
        if (tweaks is IReadOnlyList<TweakDefinition> list)
        {
            bool fresh = true;
            for (int i = 0; i < list.Count; i++)
            {
                if (!IsDetectionFresh(list[i], nowUtc, cutoff, maxAge))
                {
                    fresh = false;
                    break;
                }
            }
            if (fresh) return Task.CompletedTask;
        }
        var stale = tweaks.Where(x => !IsDetectionFresh(x, nowUtc, cutoff, maxAge)).ToArray();
        return stale.Length == 0 ? Task.CompletedTask : DetectAsync(stale, token);
    }

    private static bool IsDetectionFresh(
        TweakDefinition tweak, DateTime nowUtc, DateTime cutoff, TimeSpan maxAge)
    {
        if (RustNativeCore.TryTweakCoreIsDetectionFresh(
            tweak.IsLoaded, tweak.LastVerifiedUtc, nowUtc, maxAge, out bool nativeFresh))
            return nativeFresh;
        return tweak.IsLoaded && tweak.LastVerifiedUtc.HasValue &&
            tweak.LastVerifiedUtc.Value >= cutoff &&
            tweak.LastVerifiedUtc.Value <= nowUtc;
    }


    // A target is immutable from user confirmation to its individual write.
    // A queued job must never substitute a later Pending value while
    // waiting for the exclusive engine, restore-point or preflight tasks.
    private readonly record struct ApplyIntent(
        TweakDefinition Tweak, bool Previous, bool Expected);

    // Rollback uses the confirmed apply target, not whatever Pending happens
    // to contain after a concurrent edit in the WinUI row.
    private readonly record struct RollbackIntent(
        TweakDefinition Tweak, bool Previous, bool Expected);


}
