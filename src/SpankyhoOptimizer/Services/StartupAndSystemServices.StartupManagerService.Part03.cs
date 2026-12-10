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
    internal static string RunRegistryMoveCollisionSmoke()
    {
        string[] existing = { "Spotify", "Notion" };
        RequireVacantRegistryTarget(existing, "DifferentApp");
        int rejected = 0;
        foreach (string colliding in new[] { "Spotify", "SPOTIFY", "notion" })
        {
            try { RequireVacantRegistryTarget(existing, colliding); }
            catch (InvalidOperationException) { rejected++; }
        }
        if (rejected != 3)
            throw new InvalidOperationException(
                "Startup registry move would overwrite an existing active/disabled entry.");

        // v16.183: the collision check must use OpenSubKey first, without
        // invoking CreateSubKey for a pre-existing destination. Pure synthetic
        // IDisposable handles stand in for registry keys; no OS key is opened.
        int createdDuringCollision = 0;
        using var occupiedHandle = new MemoryStream();
        bool collisionRejected = false;
        try
        {
            _ = OpenVacantRegistryMoveTarget(
                () => occupiedHandle,
                () => { createdDuringCollision++; return new MemoryStream(); },
                _ => new[] { "SPOTIFY", "Notion" }, "Spotify");
        }
        catch (InvalidOperationException) { collisionRejected = true; }
        if (!collisionRejected || createdDuringCollision != 0 ||
            occupiedHandle.CanRead)
            throw new InvalidOperationException(
                "Existing startup collision created target or leaked registry handle.");

        int createsForMissingKey = 0;
        using var createdHandle = new MemoryStream();
        var admitted = OpenVacantRegistryMoveTarget(
            () => (MemoryStream?)null,
            () => { createsForMissingKey++; return createdHandle; },
            _ => Array.Empty<string>(), "Spotify");
        if (createsForMissingKey != 1 || !ReferenceEquals(admitted, createdHandle) ||
            !admitted.CanRead)
            throw new InvalidOperationException(
                "Missing startup registry destination was not created exactly once.");

        // v16.184: the destination may be populated after GetValueNames()
        // but before SetValue, and an unrelated user can remove the source
        // before our own DeleteValue. Neither scenario authorizes rollback
        // to overwrite somebody else's choice. No registry operations.
        RequireVacantRegistryTargetAtWrite(Array.Empty<string>(), null, "Spotify");
        bool lateTargetOccupied = false;
        try
        {
            RequireVacantRegistryTargetAtWrite(
                Array.Empty<string>(), "external-override.exe", "Spotify");
        }
        catch (InvalidOperationException) { lateTargetOccupied = true; }
        bool newlyEnumeratedCollision = false;
        try
        {
            RequireVacantRegistryTargetAtWrite(
                new[] { "SPOTIFY" }, null, "Spotify");
        }
        catch (InvalidOperationException) { newlyEnumeratedCollision = true; }
        if (!lateTargetOccupied || !newlyEnumeratedCollision ||
            MayRecreateStartupSourceDuringRollback(false, null) ||
            MayRecreateStartupSourceDuringRollback(false, "old.exe") ||
            MayRecreateStartupSourceDuringRollback(true, "user-new.exe") ||
            !MayRecreateStartupSourceDuringRollback(true, null))
            throw new InvalidOperationException(
                "Registry startup rollback would resurrect an external deletion or overwrite the target.");

        // v16.185: native DeleteValue must throw if another process
        // removed the source between readback and our own deletion.
        // Only an ACTUALLY completed strict delete grants rollback rights.
        var syntheticSource = new Dictionary<string, string>
        {
            ["Spotify"] = "original.exe"
        };
        bool sourceWasDeletedByUs = false, strictMissingRejected = false;
        syntheticSource.Remove("Spotify"); // external user removed it
        try
        {
            sourceWasDeletedByUs = CompleteStrictStartupSourceDelete(
                throwOnMissing =>
                {
                    if (!syntheticSource.Remove("Spotify") && throwOnMissing)
                        throw new ArgumentException("Synthetic source is already gone.");
                });
        }
        catch (ArgumentException) { strictMissingRejected = true; }
        if (!strictMissingRejected || sourceWasDeletedByUs ||
            MayRecreateStartupSourceDuringRollback(
                sourceWasDeletedByUs, syntheticSource.GetValueOrDefault("Spotify")))
            throw new InvalidOperationException(
                "Strict registry source delete treated an external deletion as our own.");

        syntheticSource["Spotify"] = "original.exe";
        sourceWasDeletedByUs = CompleteStrictStartupSourceDelete(
            throwOnMissing =>
            {
                if (!syntheticSource.Remove("Spotify") && throwOnMissing)
                    throw new ArgumentException("Synthetic source is absent.");
            });
        if (!sourceWasDeletedByUs || syntheticSource.ContainsKey("Spotify") ||
            !MayRecreateStartupSourceDuringRollback(
                sourceWasDeletedByUs, syntheticSource.GetValueOrDefault("Spotify")))
            throw new InvalidOperationException(
                "Strict registry source delete did not grant legitimate rollback rights.");

        // No registry reads/writes: exercise stale inventory, unchanged
        // command, changed command, wrong data type and null values.
        if (!MatchesExpectedRegistryCommand("app.exe --silent", "app.exe --silent") ||
            MatchesExpectedRegistryCommand("app.exe --update", "app.exe --silent") ||
            MatchesExpectedRegistryCommand("APP.exe --silent", "app.exe --silent") ||
            MatchesExpectedRegistryCommand(null, "app.exe --silent") ||
            MatchesExpectedRegistryCommand(new[] { "app.exe" }, "app.exe"))
            throw new InvalidOperationException(
                "Startup Run command changed after inventory: stale move admission regressed.");

        var source = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Spotify"] = "disabled-command"
        };
        var target = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["SPOTIFY"] = "original-active-command"
        };
        bool blockedBeforeWrite = false;
        try
        {
            RequireVacantRegistryTarget(target.Keys, "Spotify");
            target["Spotify"] = source["Spotify"];
            source.Remove("Spotify");
        }
        catch (InvalidOperationException) { blockedBeforeWrite = true; }
        if (!blockedBeforeWrite || source["Spotify"] != "disabled-command" ||
            target["Spotify"] != "original-active-command")
            throw new InvalidOperationException(
                "Startup collision validation did not preserve both existing commands.");

        // The rollback must not delete a target when the native SetValue
        // never completed, when source restore failed, or when data/kind differ.
        if (MayDeleteStartupRollbackTarget(false, true, "app.exe", RegistryValueKind.String,
                "app.exe", RegistryValueKind.String) ||
            MayDeleteStartupRollbackTarget(true, false, "app.exe", RegistryValueKind.String,
                "app.exe", RegistryValueKind.String) ||
            !MayDeleteStartupRollbackTarget(true, true, "app.exe", RegistryValueKind.String,
                "app.exe", RegistryValueKind.String) ||
            MayDeleteStartupRollbackTarget(true, true, "other.exe", RegistryValueKind.String,
                "app.exe", RegistryValueKind.String) ||
            MayDeleteStartupRollbackTarget(true, true, "app.exe", RegistryValueKind.ExpandString,
                "app.exe", RegistryValueKind.String) ||
            MayDeleteStartupRollbackTarget(true, true, null, RegistryValueKind.None,
                "app.exe", RegistryValueKind.String))
            throw new InvalidOperationException(
                "Startup rollback might discard the sole surviving registry command.");

        // v16.182: a stale inventory/worker payload must not authorize
        // arbitrary native registry mutations outside real Run/RunOnce
        // slots, nor a default/blank value. All test entries are synthetic.
        var validRun = new StartupEntry("synthetic", "Spotify",
            "\"C:\\Apps\\Spotify.exe\" --silent",
            RegistryHive.CurrentUser, RunPaths[0], true,
            "Spotify", @"C:\Apps\Spotify.exe",
            View: RegistryView.Registry64);
        if (!IsAdmissibleRegistryStartupMove(validRun) ||
            !IsAdmissibleRegistryStartupMove(validRun with
                { RunPath = RunPaths[1], Hive = RegistryHive.LocalMachine,
                  View = RegistryView.Registry32 }) ||
            IsAdmissibleRegistryStartupMove(validRun with { Name = "" }) ||
            IsAdmissibleRegistryStartupMove(validRun with { Command = " " }) ||
            IsAdmissibleRegistryStartupMove(validRun with
                { RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run\Other" }) ||
            IsAdmissibleRegistryStartupMove(validRun with
                { RunPath = RunPaths[0] + DisabledSuffix }) ||
            IsAdmissibleRegistryStartupMove(validRun with
                { Hive = RegistryHive.ClassesRoot }) ||
            IsAdmissibleRegistryStartupMove(validRun with
                { View = RegistryView.Default }) ||
            IsAdmissibleRegistryStartupMove(validRun with
                { SourceKind = "ScheduledTask" }) ||
            !IsMovableRegistryStartupValueKind(RegistryValueKind.String) ||
            !IsMovableRegistryStartupValueKind(RegistryValueKind.ExpandString) ||
            IsMovableRegistryStartupValueKind(RegistryValueKind.DWord) ||
            IsMovableRegistryStartupValueKind(RegistryValueKind.MultiString))
            throw new InvalidOperationException(
                "Startup registry move allowed a malformed location, kind or worker payload.");

        // Pure path fixtures: no Windows startup files are created or moved.
        string startupFolder = Environment.GetFolderPath(
            Environment.SpecialFolder.Startup);
        string launcher = Path.Combine(startupFolder, "fixture.lnk");
        string disabled = Path.Combine(startupFolder,
            "SpankyhoDisabled", "fixture.lnk");
        if (!IsExpectedStartupFolderSource(launcher, startupFolder, true) ||
            !IsExpectedStartupFolderSource(disabled, startupFolder, false) ||
            IsExpectedStartupFolderSource(launcher, startupFolder, false) ||
            IsExpectedStartupFolderSource(disabled, startupFolder, true) ||
            IsExpectedStartupFolderSource(
                Path.Combine(startupFolder, "Subfolder", "fixture.lnk"),
                startupFolder, true) ||
            IsExpectedStartupFolderSource(launcher,
                Path.GetTempPath(), true) ||
            IsExpectedStartupFolderSource(@"fixture.lnk",
                startupFolder, true))
            throw new InvalidOperationException(
                "Startup folder source admission is not restricted to Windows startup folders.");

        return "STARTUP_REGISTRY_MOVE_COLLISION_SMOKE_OK cases=5 collisionsRejected=4 " +
            "existingSourcePreserved=true existingTargetPreserved=true registryWrites=0";
    }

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
