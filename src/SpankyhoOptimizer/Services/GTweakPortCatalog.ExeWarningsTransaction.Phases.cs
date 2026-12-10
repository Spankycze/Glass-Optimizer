using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task CaptureExeWarningsOriginalAsyncPhase(CancellationToken ct, bool lmExisted, bool cuExisted)
    {
        using (RegistryKey lm = RegistryKey.OpenBaseKey(
            RegistryHive.LocalMachine, RegistryView.Registry64))
        using (RegistryKey cu = RegistryKey.OpenBaseKey(
            RegistryHive.CurrentUser, RegistryView.Registry64))
        using (RegistryKey? lmKey = lm.OpenSubKey(ExeWarningsLmPath, false))
        using (RegistryKey? cuKey = cu.OpenSubKey(ExeWarningsCuPath, false))
        {
            lmExisted = lmKey is not null;
            cuExisted = cuKey is not null;
            // An old version may already have lowered a security prompt without
            // an ownership receipt. Do not capture that as a new pristine state.
            if (HasExpectedExeWarningValue(lmKey, ExeWarningsLmName, 1) ||
                HasExpectedExeWarningValue(cuKey, ExeWarningsCuName, 0))
                throw new InvalidOperationException(
                    "Jedna z hodnot EXE varování je již změněná; bez původního " +
                    "záznamu ji nelze bezpečně převzít ani přepsat.");
        }

        await TweakFactory.Backups.SaveOriginalsAsync(new[]
        {
            new RegistryBackupStore.Target(
                ExeWarningsBackupIds[0], RegistryHive.LocalMachine,
                ExeWarningsLmPath, ExeWarningsLmName),
            new RegistryBackupStore.Target(
                ExeWarningsBackupIds[1], RegistryHive.CurrentUser,
                ExeWarningsCuPath, ExeWarningsCuName),
        }, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        ct.ThrowIfCancellationRequested();
        await AtomicFileService.WriteTextAsync(
            ExeWarningsReceiptPath,
            EncodeExeWarningsReceipt(lmExisted, cuExisted), ct).ConfigureAwait(false);
    }
}
