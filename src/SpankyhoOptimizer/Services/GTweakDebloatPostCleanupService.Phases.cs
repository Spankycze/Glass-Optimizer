using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakDebloatPostCleanupService
{

    internal static async Task<string?> ApplyAsyncPhase(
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
}

