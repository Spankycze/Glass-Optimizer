using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class StartupManagerService
{
    public static async Task SetEnabledAsync(StartupEntry item, bool enabled, CancellationToken token = default)
    {
        // The AI can be switched off while the registry operation is still
        // queued. Reject cancellation before any native startup mutation.
        token.ThrowIfCancellationRequested();
        if (item.Enabled == enabled) return;
        if (!item.CanToggle) throw new InvalidOperationException("Tato startup položka je chráněná.");
        int sourceKindCode = ClassifySourceKind(item.SourceKind);
        if (sourceKindCode == RustNativeCore.StartupSourceKindScheduledTask)
            TaskSchedulerService.EnsureTaskMutationAllowed(
                item.SourceId ?? string.Empty, enabled);
        if (sourceKindCode != RustNativeCore.StartupSourceKindStartupFolder &&
            sourceKindCode != RustNativeCore.StartupSourceKindScheduledTask &&
            !EvaluateAdmissibleRegistryStartupMove(item))
            throw new InvalidOperationException(
                "Startup registry cesta, název, příkaz nebo registr view nejsou v povoleném rozsahu Run/RunOnce.");

        bool requiresElevation = EvaluateRequiresElevation(item, isDelete: false);

        if (!WorkerExecutionContext.IsWorker && !WorkerPrivilegePolicy.IsAdministrator() && requiresElevation)
        {
            try
            {
                await WorkerClientService.RunAsync<WorkerAck>(
                    "startup-set",
                    WorkerPayloads.Encode(new StartupStateChangeRequest(item, enabled)),
                    TimeSpan.FromSeconds(45),
                    token).ConfigureAwait(false);
            }
            finally
            {
                // A worker timeout/failed acknowledgement does not prove
                // that its native write never started. Drop stale inventory.
                InvalidateCache();
            }
            LogService.Info($"Startup privileged state changed and verified via worker: {item.Name}, enabled={enabled}");
            return;
        }


        if (sourceKindCode == RustNativeCore.StartupSourceKindScheduledTask)
        {
            await SetStartupTaskEnabledAsync(item, enabled, token);
            return;
        }

        if (sourceKindCode == RustNativeCore.StartupSourceKindStartupFolder)
        {
            await SetStartupFolderEnabledAsync(item, enabled, token);
            return;
        }

        await SetRegistryStartupEnabledAsync(item, enabled, token);
    }
}
