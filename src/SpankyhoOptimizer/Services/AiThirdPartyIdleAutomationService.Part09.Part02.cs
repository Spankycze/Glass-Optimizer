using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiThirdPartyIdleAutomationService
{
    // v16.180: a registry value can disappear between enumeration and read.
    // ReadKey must never manufacture a phantom enabled slot in that race;
    // even a legitimately present empty REG_SZ cannot prove external
    // restoration and must not discard an AI-owned durable journal.
    // Read-only synthetic snapshots only; no live registry or services.
    internal static bool RunStartupRegistryRace180Smoke()
    {
        bool missing = StartupManagerService.TryReadPresentRegistryCommand(
            null, out string missingCommand);
        bool empty = StartupManagerService.TryReadPresentRegistryCommand(
            "", out string emptyCommand);
        bool changed = StartupManagerService.TryReadPresentRegistryCommand(
            "\"C:\\Apps\\Spotify\\Spotify.exe\" --manual",
            out string replacementCommand);
        bool whitespace = StartupManagerService.TryReadPresentRegistryCommand(
            "  ", out string whitespaceCommand);
        if (missing || missingCommand != "" || !empty || emptyCommand != "" ||
            !changed || replacementCommand != "\"C:\\Apps\\Spotify\\Spotify.exe\" --manual" ||
            !whitespace || whitespaceCommand != "  ")
            return false;

        DateTime at = new(2026, 10, 25, 1, 0, 0, DateTimeKind.Utc);
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string originalCommand = "\"C:\\Apps\\Spotify\\Spotify.exe\"";
        var owner = new Owner("startup", "fixture", "spotify", at,
            true, false, "Spotify", originalCommand, run, 0);
        var enabled = new StartupEntry("fixture", "Spotify", originalCommand,
            Microsoft.Win32.RegistryHive.CurrentUser, run, true, "Spotify",
            @"C:\Apps\Spotify\Spotify.exe",
            View: Microsoft.Win32.RegistryView.Default);
        var blank = enabled with { Command = emptyCommand };
        var spaces = enabled with { Command = whitespaceCommand };
        var replacement = enabled with { Command = replacementCommand };
        var disabled = enabled with { Enabled = false };
        return !IsExternallyResolvedStartupWithoutDisabledSlot(owner,
                   Array.Empty<StartupEntry>()) &&
               !IsExternallyResolvedStartupWithoutDisabledSlot(owner,
                   new[] { blank }) &&
               !IsExternallyResolvedStartupWithoutDisabledSlot(owner,
                   new[] { spaces }) &&
               !IsExternallyResolvedStartupWithoutDisabledSlot(owner,
                   new[] { enabled }) &&
               !IsExternallyResolvedStartupWithoutDisabledSlot(owner,
                   new[] { replacement, disabled }) &&
               IsExternallyResolvedStartupWithoutDisabledSlot(owner,
                   new[] { replacement }) &&
               IsExternallyResolvedStartupWithoutDisabledSlot(owner,
                   new[] { blank, replacement });
    }

    // A user-owned Run replacement may legitimately outlive its AI-owned
    // disabled twin (which the user has independently removed). That journal
    // has nothing left to restore and should not block other AI experiments
    // forever. Preserve ownership on ANY ambiguous or still-disabled slot.
    internal static bool RunStartupExternalResolution168Smoke()
    {
        DateTime at = new(2026, 10, 24, 22, 0, 0, DateTimeKind.Utc);
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string command = "\"" + @"C:\Apps\Spotify\Spotify.exe" + "\"";
        var owner = new Owner("startup", "fixture", "spotify", at,
            true, false, "Spotify", command, run, 0);
        var disabled = new StartupEntry("fixture", "Spotify", command,
            Microsoft.Win32.RegistryHive.CurrentUser, run, false, "Spotify",
            @"C:\Apps\Spotify\Spotify.exe",
            View: Microsoft.Win32.RegistryView.Default);
        var enabled = disabled with { Enabled = true };
        var changedRun = enabled with { Command = command + " --manual" };
        var changedDisabled = disabled with { Command = command + " --manual" };
        var differentView = changedDisabled with
            { View = Microsoft.Win32.RegistryView.Registry64 };
        var differentHive = changedDisabled with
            { Hive = Microsoft.Win32.RegistryHive.LocalMachine };
        var differentName = changedRun with { Name = "Other" };
        var differentPath = changedRun with { RunPath = run + @"\Other" };
        var differentSource = changedRun with { SourceKind = "TaskScheduler" };
        bool Resolved(params StartupEntry[] rows) =>
            IsExternallyResolvedStartupWithoutDisabledSlot(owner, rows);

        return Resolved(changedRun) &&
            Resolved(changedRun with { Name = "sPoTiFy" }) &&
            Resolved(differentView, changedRun) &&
            Resolved(changedRun, differentHive) &&
            !Resolved(enabled) &&
            !Resolved(disabled) &&
            !Resolved() &&
            !Resolved(differentName) &&
            !Resolved(differentPath) &&
            !Resolved(differentSource) &&
            !Resolved(changedRun, disabled) &&
            !Resolved(disabled, changedRun) &&
            !Resolved(changedDisabled, changedRun) &&
            !Resolved(changedRun, changedDisabled) &&
            !IsExternallyResolvedStartupWithoutDisabledSlot(
                owner with { OriginalEnabled = false }, new[] { changedRun }) &&
            !IsExternallyResolvedStartupWithoutDisabledSlot(
                owner with { Kind = "task" }, new[] { changedRun }) &&
            // Same evidence was previously classified as not restored, and
            // MUST still be blocked by the restorative write candidate gate.
            !IsStartupRestoreConfirmed(owner, new[] { changedRun }) &&
            FindAdmissibleOwnedRestore(owner, new[] { changedRun }) is null &&
            IsStartupRestoreConfirmed(owner, new[] { enabled }) &&
            FindAdmissibleOwnedRestore(owner, new[] { disabled }) is not null;
    }

    // Read-only synthetic verification of the physical registry slot rule:
    // user-edited values occupy the same Run/SpankyhoDisabled destination,
    // while separate registry views and hives must not be conflated.
    internal static bool RunStartupRestoreSlotCollision166Smoke()
    {
        DateTime at = new(2026, 10, 24, 22, 0, 0, DateTimeKind.Utc);
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string command = "\"" + @"C:\Apps\Spotify\Spotify.exe" + "\"";
        var owner = new Owner("startup", "fixture", "spotify", at, true, false,
            "Spotify", command, run, 0);
        var disabled = new StartupEntry("fixture", "Spotify", command,
            Microsoft.Win32.RegistryHive.CurrentUser, run, false, "Spotify",
            @"C:\Apps\Spotify\Spotify.exe",
            View: Microsoft.Win32.RegistryView.Default);
        var enabled = disabled with { Enabled = true };
        var edited = disabled with { Command = command + " --new-user-command" };
        var editedCaps = edited with { Name = "sPoTiFy" };
        var otherView = edited with { View = Microsoft.Win32.RegistryView.Registry64 };
        var otherHive = edited with { Hive = Microsoft.Win32.RegistryHive.LocalMachine };
        var otherPath = edited with { RunPath = run + @"\Other" };

        return IsStartupRestoreConfirmed(owner, new[] { enabled }) &&
            FindAdmissibleOwnedRestore(owner, new[] { disabled }) is not null &&
            !IsStartupRestoreConfirmed(owner, new[] { enabled, edited }) &&
            !IsStartupRestoreConfirmed(owner, new[] { edited, enabled }) &&
            !IsStartupRestoreConfirmed(owner, new[] { enabled, editedCaps }) &&
            FindAdmissibleOwnedRestore(owner,
                new[] { disabled, edited with { Enabled = true } }) is null &&
            FindAdmissibleOwnedRestore(owner,
                new[] { editedCaps with { Enabled = true }, disabled }) is null &&
            !IsStartupRestoreConfirmed(owner,
                new[] { edited with { Enabled = true } }) &&
            IsStartupRestoreConfirmed(owner, new[] { enabled, otherView }) &&
            IsStartupRestoreConfirmed(owner, new[] { enabled, otherHive }) &&
            IsStartupRestoreConfirmed(owner, new[] { enabled, otherPath }) &&
            ReferenceEquals(disabled, FindAdmissibleOwnedRestore(
                owner, new[] { disabled, otherView with { Enabled = true } })) &&
            ReferenceEquals(disabled, FindAdmissibleOwnedRestore(
                owner, new[] { otherHive with { Enabled = true }, disabled }));
    }
}
