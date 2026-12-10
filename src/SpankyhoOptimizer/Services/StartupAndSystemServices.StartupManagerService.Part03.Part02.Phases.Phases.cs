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

    private static void SetRegistryStartupMovePhase(StartupEntry item, bool enabled, CancellationToken token)
    {
        using var root = RegistryKey.OpenBaseKey(item.Hive, item.View);
        var (source, target, value, kind) = SetRegistryStartupValidatePhase(root, item, enabled, token);
        using var sourceOwner = source;
        using var targetOwner = target;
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
    }

    private static (RegistryKey Source, RegistryKey Target, object Value, RegistryValueKind Kind) SetRegistryStartupValidatePhase(RegistryKey root, StartupEntry item, bool enabled, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var sourcePath = item.RunPath + (enabled ? DisabledSuffix : "");
        var targetPath = item.RunPath + (enabled ? "" : DisabledSuffix);
        var source = root.OpenSubKey(sourcePath, writable: true) ?? throw new InvalidOperationException("Položka po spuštění už neexistuje.");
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
        var target = OpenVacantRegistryMoveTarget(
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
        return (source, target, value, kind);
    }
}

