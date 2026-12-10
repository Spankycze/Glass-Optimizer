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
    // Permanent removal of an app-owned startup entry. Scheduled tasks stay
    // toggle-only; registry Run values and Startup-folder shortcuts are the
    // narrow, reversible-by-reinstall scope offered by the UI.
    public static async Task DeleteAsync(StartupEntry item, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!item.CanToggle)
            throw new InvalidOperationException("Tato startup položka je chráněná.");

        int deleteKindCode = ClassifySourceKind(item.SourceKind);
        if (deleteKindCode == RustNativeCore.StartupSourceKindRegistry)
        {
            if (!EvaluateAdmissibleRegistryStartupMove(item))
                throw new InvalidOperationException(
                    "Startup registry cesta, název, příkaz nebo registr view nejsou v povoleném rozsahu Run/RunOnce.");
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
                LogService.Info($"Startup registry item deleted via worker: {item.Name}");
                return;
            }

            try
            {
                await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    using var root = RegistryKey.OpenBaseKey(item.Hive, item.View);
                    string path = item.RunPath + (item.Enabled ? "" : DisabledSuffix);
                    using var key = root.OpenSubKey(path, writable: true)
                        ?? throw new InvalidOperationException("Položka po spuštění už neexistuje.");
                    object? value = key.GetValue(item.Name, null,
                        RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (value is null ||
                        !EvaluateMatchesExpectedRegistryCommand(value, item.Command) ||
                        !EvaluateMovableRegistryStartupValueKind(key.GetValueKind(item.Name)))
                        throw new InvalidOperationException(
                            "Startup příkaz se od inventáře změnil, smazání je zablokováno.");
                    token.ThrowIfCancellationRequested();
                    key.DeleteValue(item.Name, throwOnMissingValue: false);
                    if (key.GetValueNames().Any(x =>
                            string.Equals(x, item.Name, StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidOperationException(
                            "Read-back stále vidí startup hodnotu.");
                }, token).ConfigureAwait(false);
            }
            finally
            {
                // DeleteValue may have landed before an unexpected read-back
                // or registry failure throws; the toggle path already drops the
                // inventory in a finally, keep deletion symmetric.
                InvalidateCache();
            }
            LogService.Info($"Startup registry item deleted and verified: {item.Name}");
            return;
        }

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
                return;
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
            return;
        }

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
                return;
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
            return;
        }

        throw new InvalidOperationException(
            "Mazání je povoleno jen pro registry, složku Po spuštění a bezpečné plánované úlohy.");
    }
}
