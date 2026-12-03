using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

// Post-removal step of the Debloater that keeps only what an in-app record can
// undo. Windows re-offers the shell experiences through one policy value, so the
// value is captured in RegistryBackupStore before it changes and goes back
// through Centrum obnovy ("Vrátit registry"). The former branches deleted the
// update scheduler's re-provision subtrees and shell context handlers; nothing in
// the app could return those, and neither was ever wired into the removal path,
// so they are gone instead of silently running.
internal static class GTweakDebloatPostCleanupService
{
    internal const string ReofferBackupId = "gt.ui.widgetsreoffer.original-v1";
    internal const string ReofferKey = @"SOFTWARE\Policies\Microsoft\Dsh";
    internal const string ReofferValue = "AllowNewsAndInterests";

    private static readonly string[] ReofferPackages = new[]
    {
        "MicrosoftWindows.Client.WebExperience",
        "Microsoft.WidgetsPlatformRuntime",
        "Microsoft.StartExperiencesApp"
    };

    internal enum ReofferPlan { None, BlockNow, AlreadyBlocked, ForeignSetting }

    // The decision is kept apart from the mutation so the guard table can be
    // checked without writing anything into Windows.
    internal static ReofferPlan Plan(
        bool applies, bool hasOriginal, bool valuePresent, bool blocksNow, bool otherValue)
    {
        if (!applies) return ReofferPlan.None;
        if (!valuePresent) return ReofferPlan.BlockNow;
        if (blocksNow)
            return hasOriginal ? ReofferPlan.AlreadyBlocked : ReofferPlan.ForeignSetting;
        // Any other shape – a different value type, or a DWORD we did not set –
        // belongs to somebody else. Overwriting it would take ownership of a
        // setting this step cannot describe when restoring it.
        return otherValue ? ReofferPlan.ForeignSetting : ReofferPlan.BlockNow;
    }

    // Returns the sentence appended to the removal verdict, or null when the
    // package needs no post-removal step. Throws when the reversible step itself
    // failed; the caller must keep the removal verdict intact.
    internal static async Task<string?> ApplyAsync(
        InstalledAppInfo app, CancellationToken token = default)
    {
        string name = app.PackageName ?? string.Empty;
        bool applies = ReofferPackages.Any(
            package => name.Equals(package, StringComparison.OrdinalIgnoreCase));
        if (!applies) return null;

        bool hasOriginal = await TweakFactory.Backups
            .HasOriginalAsync(ReofferBackupId, token).ConfigureAwait(false);
        (bool present, bool blocks, bool other) = ReadReofferState();
        switch (Plan(applies, hasOriginal, present, blocks, other))
        {
            case ReofferPlan.AlreadyBlocked:
                return "Opakované nabízení widgetů už blokuje Optimizer; vrátí Centrum obnovy.";
            case ReofferPlan.ForeignSetting:
                throw new InvalidOperationException(
                    "Zásadu proti nabízení widgetů už nastavuje něco mimo Optimizer; " +
                    "neznámé původní nastavení nepřebírám.");
            case ReofferPlan.BlockNow:
                break;
            default:
                return null;
        }

        // Capture before the write, like every other DWORD transaction: the store
        // keeps the first recorded original, so a repeated removal cannot replace
        // the Windows default with the value this step is about to create.
        await TweakFactory.Backups.SaveOriginalAsync(
            ReofferBackupId, RegistryHive.LocalMachine, ReofferKey, ReofferValue, token)
            .ConfigureAwait(false);
        await Task.Run(WriteReofferBlock, token).ConfigureAwait(false);
        // WriteReofferBlock read the zero back from Windows, so the backup record
        // can now name the value this step owns. Centrum obnovy refuses to remove
        // the policy if anything else has since written a different number.
        await TweakFactory.Backups.RecordAppliedDwordAsync(
            ReofferBackupId, 0, token).ConfigureAwait(false);
        return "Blokováno opakované nabízení widgetů; vrátí Centrum obnovy.";
    }

    // True only while this app owns the backup record AND the policy still
    // blocks. The record outlives a restore on purpose, so either fact alone
    // would report a block that is no longer in effect.
    internal static async Task<bool> IsBlockedByOptimizerAsync(CancellationToken token)
    {
        try
        {
            if (!await TweakFactory.Backups.HasOriginalAsync(ReofferBackupId, token)
                    .ConfigureAwait(false))
                return false;
            return ReadReofferState().BlocksNow;
        }
        catch (Exception readFailure)
        {
            // An unreadable policy is not a proven block; the neutral sentence is
            // the honest answer, and the removal verdict never depends on it.
            LogService.Error("debloat", "Re-offer policy state unreadable", readFailure);
            return false;
        }
    }

    private static (bool Present, bool BlocksNow, bool OtherValue) ReadReofferState()
    {
        RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
            RegistryHive.LocalMachine, RegistryView.Registry64, ReofferKey, ReofferValue);
        if (reading is { } answer)
            return Describe(answer.Present,
                answer.Present ? (RegistryValueKind)answer.Kind : RegistryValueKind.None,
                answer.Value);

        // Older native core: the managed reader answers the same three facts.
        using RegistryKey root = RegistryKey.OpenBaseKey(
            RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey? key = root.OpenSubKey(ReofferKey, writable: false);
        if (key is null) return (false, false, false);
        bool exists = key.GetValueNames().Contains(ReofferValue, StringComparer.OrdinalIgnoreCase);
        return Describe(exists,
            exists ? key.GetValueKind(ReofferValue) : RegistryValueKind.None,
            exists ? key.GetValue(ReofferValue, null,
                RegistryValueOptions.DoNotExpandEnvironmentNames) : null);
    }

    private static (bool Present, bool BlocksNow, bool OtherValue) Describe(
        bool present, RegistryValueKind kind, object? value)
    {
        if (!present) return (false, false, false);
        if (kind != RegistryValueKind.DWord) return (true, false, true);
        // DWORD 1 is the documented Windows default and stays ours to change; any
        // other number was written by somebody this step cannot describe, so it
        // counts as theirs. Only a value this step cannot name as a DWORD, or a
        // number outside 0 and 1, is somebody else's.
        return value switch
        {
            int number => number switch
            {
                0 => (true, true, false),
                1 => (true, false, false),
                _ => (true, false, true),
            },
            uint unsigned => unsigned switch
            {
                0u => (true, true, false),
                1u => (true, false, false),
                _ => (true, false, true),
            },
            _ => (true, false, true)
        };
    }

    private static void WriteReofferBlock()
    {
        using RegistryKey root = RegistryKey.OpenBaseKey(
            RegistryHive.LocalMachine, RegistryView.Registry64);
        using RegistryKey key = root.CreateSubKey(ReofferKey, writable: true)
            ?? throw new IOException("Policy klíč Microsoft\\Dsh se nepodařilo otevřít pro zápis.");
        key.SetValue(ReofferValue, 0, RegistryValueKind.DWord);
        // The read-back proves type and data together: a silent coercion would
        // leave the policy inert while the dialog claims it was applied.
        object? written = key.GetValue(ReofferValue, null);
        if (key.GetValueKind(ReofferValue) != RegistryValueKind.DWord ||
            written is not int confirmed || confirmed != 0)
            throw new IOException("Windows nepotvrdil zásadu proti nabízení widgetů.");
    }
}
