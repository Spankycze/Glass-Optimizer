using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;


public sealed partial class TaskSchedulerService
{
    // Mutable caller-owned batch lists cannot be trusted across await/IPC or
    // between batch COM operations. Capture a stable snapshot, validate all
    // mutations, and fail closed if one physical task has both requested
    // enable and disable states. Duplicates with the same state are harmless
    // and kept for compatibility; conflicts are never partially applied.
    internal static (string Path, bool Enabled)[] PrepareTaskMutationBatch(
        IReadOnlyList<(string Path, bool Enabled)> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        (string Path, bool Enabled)[] approved = changes.ToArray();
        var requested = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var change in approved)
        {
            EnsureTaskMutationAllowed(change.Path, change.Enabled);
            if (requested.TryGetValue(change.Path, out bool previous))
            {
                if (previous != change.Enabled)
                    throw new InvalidOperationException(
                        $"Konfliktní dávka Plánovače úloh: '{change.Path}' má současně povolení i zakázání.");
            }
            else requested.Add(change.Path, change.Enabled);
        }
        return approved;
    }

    internal static bool RunTaskBatchConflict189Smoke()
    {
        var mutable = new List<(string Path, bool Enabled)>
        {
            (@"\ThirdParty\Updater", false),
            (@"\THIRDPARTY\UPDATER", false)
        };
        var approved = PrepareTaskMutationBatch(mutable);
        mutable[0] = (@"\ThirdParty\Updater", true);
        if (approved.Length != 2 || approved[0].Enabled ||
            approved[1].Enabled || approved[0].Path != @"\ThirdParty\Updater")
            return false;
        bool conflictRejected = false, criticalRejected = false;
        try
        {
            _ = PrepareTaskMutationBatch(new[]
            {
                (Path: @"\ThirdParty\Updater", Enabled: false),
                (Path: @"\THIRDPARTY\Updater", Enabled: true)
            });
        }
        catch (InvalidOperationException) { conflictRejected = true; }
        try
        {
            _ = PrepareTaskMutationBatch(new[]
            {
                (Path: @"\ThirdParty\Updater", Enabled: false),
                (Path: @"\Microsoft\Windows\TaskScheduler\Maintenance", Enabled: false)
            });
        }
        catch (InvalidOperationException) { criticalRejected = true; }
        return conflictRejected && criticalRejected &&
            PrepareTaskMutationBatch(
                Array.Empty<(string Path, bool Enabled)>()).Length == 0;
    }

    // This policy applies identically to the GUI service, privileged worker
    // and native COM. Enable remains available for recovery of protected
    // tasks; disabling critical Windows tasks is never an allowed mutation.
    internal static void EnsureTaskMutationAllowed(string path, bool enabled)
    {
        ValidatePath(path);
        if (!enabled && !TaskSafetyService.CanDisable(path))
            throw new InvalidOperationException(
                "Kritickou systémovou úlohu Windows nelze vypnout.");
    }

    internal static bool RunTaskMutationSafety187Smoke()
    {
        EnsureTaskMutationAllowed(@"\ThirdParty\Updater", false);
        EnsureTaskMutationAllowed(@"\ThirdParty\Updater", true);
        EnsureTaskMutationAllowed(@"\Microsoft\Windows\TaskScheduler\Maintenance", true);
        bool rejected = false;
        try { EnsureTaskMutationAllowed(@"\Microsoft\Windows\TaskScheduler\Maintenance", false); }
        catch (InvalidOperationException) { rejected = true; }
        bool batchRejected = false;
        try
        {
            foreach (var change in new[]
            {
                (Path: @"\ThirdParty\Updater", Enabled: false),
                (Path: @"\Microsoft\Windows\UpdateOrchestrator\Schedule Scan", Enabled: false)
            })
                EnsureTaskMutationAllowed(change.Path, change.Enabled);
        }
        catch (InvalidOperationException) { batchRejected = true; }
        return rejected && batchRejected;
    }

}
