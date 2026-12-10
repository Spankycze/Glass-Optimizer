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

    private static async Task<bool> DeleteRegistryStartupItemAsync(StartupEntry item, CancellationToken token)
    {
        int deleteKindCode = ClassifySourceKind(item.SourceKind);
        return await DeleteRegistryStartupItemAsyncPhase(item, token, deleteKindCode);
    }

    private static async Task<bool> DeleteStartupFolderItemAsync(StartupEntry item, CancellationToken token)
    {
        int deleteKindCode = ClassifySourceKind(item.SourceKind);
        if (deleteKindCode == RustNativeCore.StartupSourceKindStartupFolder)
        {
            bool requiresElevation = EvaluateRequiresElevation(item, isDelete: true);
            if (!WorkerExecutionContext.IsWorker && !WorkerPrivilegePolicy.IsAdministrator() && requiresElevation)
            {
                try
                {
                    await WorkerClientService.RunAsync<WorkerAck>(
                        "startup-delete",
                        WorkerPayloads.Encode(new StartupDeleteRequest(item)),
                        TimeSpan.FromSeconds(45),
                        token).ConfigureAwait(false);
                }
                finally { InvalidateCache(); }
                LogService.Info($"Startup folder item deleted via worker: {item.Name}");
                return true;
            }

            try
            {
                await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    string source = item.SourceId
                        ?? throw new InvalidOperationException("Startup file path chybí.");
                    if (!EvaluateExpectedStartupFolderSource(source, item.RunPath, item.Enabled))
                        throw new InvalidOperationException(
                            "Startup soubor neleží v očekávané složce Po spuštění, smazání zablokováno.");
                    if (!File.Exists(source))
                        throw new InvalidOperationException("Startup soubor už neexistuje.");
                    token.ThrowIfCancellationRequested();
                    File.Delete(source);
                    if (File.Exists(source))
                        throw new InvalidOperationException(
                            "Read-back stále vidí startup soubor.");
                }, token).ConfigureAwait(false);
            }
            finally
            {
                InvalidateCache();
            }
            LogService.Info($"Startup folder item deleted and verified: {item.Name}");
            return true;
        }
        return false;
    }

    private static async Task<bool> DeleteScheduledTaskItemAsync(StartupEntry item, CancellationToken token)
    {
        int deleteKindCode = ClassifySourceKind(item.SourceKind);
        if (deleteKindCode == RustNativeCore.StartupSourceKindScheduledTask)
        {
            string path = item.SourceId
                ?? throw new InvalidOperationException("Task path chybí.");
            if (EvaluateProtectedTaskDeletePath(path) ||
                !TaskSafetyService.CanDisable(path))
                throw new InvalidOperationException("Tato plánovaná úloha je chráněná.");

            if (!WorkerExecutionContext.IsWorker && !WorkerPrivilegePolicy.IsAdministrator())
            {
                try
                {
                    await WorkerClientService.RunAsync<WorkerAck>(
                        "startup-delete",
                        WorkerPayloads.Encode(new StartupDeleteRequest(item)),
                        TimeSpan.FromSeconds(45),
                        token).ConfigureAwait(false);
                }
                finally { InvalidateCache(invalidateTaskScheduler: true); }
                LogService.Info($"Startup scheduled task deleted via worker: {path}");
                return true;
            }

            try
            {
                await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    _ = TaskSchedulerComService.DeleteIfExists(path);
                    if (TaskSchedulerComService.TryGetTaskXml(path) != null)
                        throw new InvalidOperationException(
                            "Read-back stále vidí plánovanou úlohu.");
                }, token).ConfigureAwait(false);
            }
            finally
            {
                // A COM failure in the read-back can follow a successful
                // deletion; both inventories must stop serving the task.
                InvalidateCache(invalidateTaskScheduler: true);
            }
            LogService.Info($"Startup scheduled task deleted and verified: {path}");
            return true;
        }
        return false;
    }

}
