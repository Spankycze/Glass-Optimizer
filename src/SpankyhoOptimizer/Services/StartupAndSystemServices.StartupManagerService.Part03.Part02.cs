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
            token.ThrowIfCancellationRequested();
            string path = item.SourceId ?? throw new InvalidOperationException("Task path chybí.");
            try
            {
                await new TaskSchedulerService().SetEnabledAsync(path, enabled, token).ConfigureAwait(false);
            }
            finally
            {
                // Readback/cancellation failures may follow a successful COM
                // mutation. Do not retain a stale Startup page snapshot.
                InvalidateCache();
            }
            LogService.Info($"Startup task changed and verified: {path}, enabled={enabled}");
            return;
        }

        if (sourceKindCode == RustNativeCore.StartupSourceKindStartupFolder)
        {
            Task fileMove = Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                string source = item.SourceId ?? throw new InvalidOperationException("Startup file path chybí.");
                if (!EvaluateExpectedStartupFolderSource(source, item.RunPath, item.Enabled))
                    throw new InvalidOperationException(
                        "Startup soubor neleží v očekávané složce Po spuštění, přesun zablokován.");
                string disabledDir = Path.Combine(item.RunPath, "SpankyhoDisabled");
                string target = enabled
                    ? Path.Combine(item.RunPath, Path.GetFileName(source))
                    : Path.Combine(disabledDir, Path.GetFileName(source));
                if (!File.Exists(source)) throw new InvalidOperationException("Startup soubor už neexistuje.");
                if (File.Exists(target)) throw new IOException("Cílový startup soubor už existuje.");
                token.ThrowIfCancellationRequested();
                // Re-enabling never needs to create the disabled folder.
                // Only a pending disable creates its destination directory.
                if (!enabled)
                {
                    Directory.CreateDirectory(disabledDir);
                    token.ThrowIfCancellationRequested();
                    if (File.Exists(target)) throw new IOException("Cílový startup soubor už existuje.");
                }
                File.Move(source, target);
                if (!File.Exists(target) || File.Exists(source))
                {
                    try { if (File.Exists(target) && !File.Exists(source)) File.Move(target, source); } catch { }
                    throw new InvalidOperationException("Read-back nepotvrdil přesun startup souboru.");
                }
            }, token);
            try { await fileMove.ConfigureAwait(false); }
            finally { InvalidateCache(); }
            LogService.Info($"Startup folder item changed and verified: {item.Name}, enabled={enabled}");
            return;
        }

        Task registryMove = Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            using var root = RegistryKey.OpenBaseKey(item.Hive, item.View);
            var sourcePath = item.RunPath + (enabled ? DisabledSuffix : "");
            var targetPath = item.RunPath + (enabled ? "" : DisabledSuffix);
            using var source = root.OpenSubKey(sourcePath, writable: true) ?? throw new InvalidOperationException("Položka po spuštění už neexistuje.");
            var value = source.GetValue(item.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) ?? throw new InvalidOperationException("Hodnotu nelze přečíst.");
            // Revalidate actual registry contents immediately before the
            // write, not only the earlier StartupEntry/AI inventory object.
            // Fail closed rather than moving a replaced/updated Run command.
            if (!EvaluateMatchesExpectedRegistryCommand(value, item.Command))
                throw new InvalidOperationException(
                    "Startup příkaz se od inventáře změnil, přesun je zablokován.");
            var kind = source.GetValueKind(item.Name);
            // Revalidate the native REG_SZ / REG_EXPAND_SZ type as well as
            // the command before creating any destination. A stale, forged
            // or unexpected value kind must never be migrated.
            if (!EvaluateMovableRegistryStartupValueKind(kind))
                throw new InvalidOperationException(
                    "Typ položky startup registru není REG_SZ ani REG_EXPAND_SZ, přesun zablokován.");
            token.ThrowIfCancellationRequested();
            using var target = OpenVacantRegistryMoveTarget(
                () => root.OpenSubKey(targetPath, writable: true),
                () => root.CreateSubKey(targetPath, writable: true)
                    ?? throw new InvalidOperationException(
                        "Startup registry target could not be created."),
                key => key.GetValueNames(), item.Name);
            // Existing targets are checked without a CreateSubKey attempt.
            // If the target does not exist, create it and check again after
            // creation, before writing. After writing, finish or rollback;
            // never intentionally strand half a startup move.
            token.ThrowIfCancellationRequested();
            // The source may also have been removed or replaced by the
            // user since the initial read. Do not resurrect that command
            // by copying it to the target from our stale snapshot.
            if (!EvaluateMatchesExpectedRegistryCommand(
                    source.GetValue(item.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames),
                    item.Command) || source.GetValueKind(item.Name) != kind)
                throw new InvalidOperationException(
                    "Startup source changed before the move write; operation cancelled.");
            // Fail before entering the rollback catch when another writer
            // fills the target between the first inventory check and now.
            // Never allow the rollback to delete someone else's value.
            EvaluateVacantRegistryTargetAtWrite(
                target.GetValueNames(),
                target.GetValue(item.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames),
                item.Name);
            bool sourceDeletedByUs = false;
            bool targetWrittenByUs = false;
            try
            {
                target.SetValue(item.Name, value, kind);
                // A native SetValue that throws is ambiguous: never delete a
                // potentially external matching target in our rollback.
                targetWrittenByUs = true;
                // A successful SetValue call is not enough to delete the
                // only original. Verify the exact copied command and type,
                // and check the source again before deleting it.
                if (!EvaluateMatchesExpectedRegistryCommand(
                        target.GetValue(item.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames),
                        item.Command) || target.GetValueKind(item.Name) != kind ||
                    !EvaluateMatchesExpectedRegistryCommand(
                        source.GetValue(item.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames),
                        item.Command) || source.GetValueKind(item.Name) != kind)
                    throw new InvalidOperationException(
                        "Startup položka se změnila během přesunu, zdroj ponechán.");
                // A concurrent external delete must throw, not be
                // mistaken for our completed deletion. Otherwise rollback
                // could resurrect the user-removed Run entry.
                sourceDeletedByUs = CompleteStrictStartupSourceDelete(
                    throwOnMissing => source.DeleteValue(item.Name, throwOnMissing));
                var targetValue = target.GetValue(item.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                var sourceValue = source.GetValue(item.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (!EvaluateMatchesExpectedRegistryCommand(targetValue, item.Command) ||
                    sourceValue != null || target.GetValueKind(item.Name) != kind)
                    throw new InvalidOperationException("Read-back nepotvrdil příkaz, typ a přesun startup položky.");
            }
            catch
            {
                // Restore source only if it is still vacant. Never overwrite
                // a user-modified value that raced with this operation.
                bool originalRestored = false;
                try
                {
                    object? currentSource = source.GetValue(
                        item.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (EvaluateMayRecreateStartupSourceDuringRollback(
                            sourceDeletedByUs, currentSource))
                    {
                        source.SetValue(item.Name, value, kind);
                        currentSource = source.GetValue(
                            item.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    }
                    originalRestored = EvaluateMatchesExpectedRegistryCommand(
                        currentSource, item.Command) && source.GetValueKind(item.Name) == kind;
                }
                catch { }
                // Critical: if restoring the source FAILED, the matching
                // target may be the only surviving copy. Never delete it.
                // Also preserve a target changed by any external writer.
                try
                {
                    object? currentTarget = target.GetValue(
                        item.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    RegistryValueKind currentKind = currentTarget is null
                        ? RegistryValueKind.None : target.GetValueKind(item.Name);
                    if (EvaluateMayDeleteStartupRollbackTarget(
                            targetWrittenByUs, originalRestored, currentTarget,
                            currentKind, item.Command, kind))
                        target.DeleteValue(item.Name, false);
                }
                catch { }
                throw;
            }
        }, token);
        try { await registryMove.ConfigureAwait(false); }
        finally { InvalidateCache(); }
        LogService.Info($"Startup registry state changed and verified: {item.Name}, enabled={enabled}, view={item.View}");
    }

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
