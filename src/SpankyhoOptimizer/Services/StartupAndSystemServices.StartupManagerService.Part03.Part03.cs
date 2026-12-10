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
    private static int ClassifySourceKind(string? sourceKind)
    {
        if (RustNativeCore.TryClassifyStartupSourceKind(sourceKind, out int nativeKind))
            return nativeKind;
        if (string.Equals(sourceKind, "Registry", StringComparison.OrdinalIgnoreCase))
            return RustNativeCore.StartupSourceKindRegistry;
        if (string.Equals(sourceKind, "StartupFolder", StringComparison.OrdinalIgnoreCase))
            return RustNativeCore.StartupSourceKindStartupFolder;
        if (string.Equals(sourceKind, "ScheduledTask", StringComparison.OrdinalIgnoreCase))
            return RustNativeCore.StartupSourceKindScheduledTask;
        return RustNativeCore.StartupSourceKindUnknown;
    }

    private static bool EvaluateAdmissibleRegistryStartupMove(StartupEntry item) =>
        RustNativeCore.TryIsAdmissibleRegistryStartupMove(item, out bool admissible)
            ? admissible
            : IsAdmissibleRegistryStartupMove(item);

    private static bool EvaluateMovableRegistryStartupValueKind(RegistryValueKind kind) =>
        RustNativeCore.TryIsMovableRegistryStartupValueKind(kind, out bool movable)
            ? movable
            : IsMovableRegistryStartupValueKind(kind);

    private static bool EvaluateMatchesExpectedRegistryCommand(object? currentValue, string expectedCommand) =>
        RustNativeCore.TryMatchesExpectedRegistryCommand(currentValue, expectedCommand, out bool matches)
            ? matches
            : MatchesExpectedRegistryCommand(currentValue, expectedCommand);

    private static bool EvaluateMayRecreateStartupSourceDuringRollback(bool sourceDeletedByUs, object? currentSource) =>
        RustNativeCore.TryMayRecreateStartupSourceDuringRollback(sourceDeletedByUs, currentSource, out bool mayRecreate)
            ? mayRecreate
            : MayRecreateStartupSourceDuringRollback(sourceDeletedByUs, currentSource);

    private static bool EvaluateMayDeleteStartupRollbackTarget(
        bool targetWrittenByUs, bool sourceRestored, object? targetValue,
        RegistryValueKind targetKind, string originalCommand, RegistryValueKind originalKind) =>
        RustNativeCore.TryMayDeleteStartupRollbackTarget(
            targetWrittenByUs, sourceRestored, targetValue, targetKind, originalCommand, originalKind, out bool mayDelete)
            ? mayDelete
            : MayDeleteStartupRollbackTarget(targetWrittenByUs, sourceRestored, targetValue, targetKind, originalCommand, originalKind);

    private static bool EvaluateExpectedStartupFolderSource(string? sourceId, string? runPath, bool enabled)
    {
        string userStartup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        string commonStartup = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup);
        if (RustNativeCore.TryValidateStartupFolderSource(sourceId, runPath, userStartup, commonStartup, enabled, out bool valid))
            return valid;
        return IsExpectedStartupFolderSource(sourceId, runPath, enabled);
    }

    private static bool EvaluateRequiresElevation(StartupEntry item, bool isDelete)
    {
        string commonStartup = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup);
        if (RustNativeCore.TryStartupRequiresElevation(item, commonStartup, isDelete, out bool requiresElevation))
            return requiresElevation;
        if (isDelete)
        {
            return ClassifySourceKind(item.SourceKind) switch
            {
                RustNativeCore.StartupSourceKindRegistry => item.Hive != RegistryHive.CurrentUser,
                RustNativeCore.StartupSourceKindStartupFolder => item.RunPath.Equals(commonStartup, StringComparison.OrdinalIgnoreCase),
                RustNativeCore.StartupSourceKindScheduledTask => true,
                _ => false
            };
        }
        return item.Hive != RegistryHive.CurrentUser ||
            (item.SourceKind.Equals("StartupFolder", StringComparison.OrdinalIgnoreCase) &&
             item.RunPath.Equals(commonStartup, StringComparison.OrdinalIgnoreCase));
    }

    private static bool EvaluateProtectedTaskDeletePath(string path) =>
        RustNativeCore.TryIsProtectedStartupTaskDeletePath(path, out bool isProtected)
            ? isProtected
            : path.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase) ||
              path.StartsWith(@"\SpankyhoOptimizer-", StringComparison.OrdinalIgnoreCase);

    private static void EvaluateVacantRegistryTargetAtWrite(
        IEnumerable<string> targetNames, object? currentValue, string entryName)
    {
        if (RustNativeCore.TryCheckStartupTargetVacancy(targetNames, currentValue, entryName, out int status))
        {
            if (status == 0) return;
            if (status == 1)
                throw new InvalidOperationException(
                    $"Položku '{entryName}' nelze přesunout: cílový startup záznam se stejným názvem již existuje.");
            throw new InvalidOperationException(
                "Startup destination was populated after enumeration; move rejected.");
        }
        RequireVacantRegistryTargetAtWrite(targetNames, currentValue, entryName);
    }
}
