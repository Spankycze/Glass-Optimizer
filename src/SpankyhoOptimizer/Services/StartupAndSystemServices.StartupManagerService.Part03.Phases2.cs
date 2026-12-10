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

    private static void CheckRegistryMoveInventoryCases()
    {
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
    }

    private static void CheckRegistryMoveRollbackGuardCases()
    {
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
    }

    private static void CheckRegistryMoveStaleInventoryCases()
    {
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
    }
}

