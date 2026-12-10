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

    private static async Task CaptureOneDriveNavOriginalsAsyncPhase(CancellationToken token, bool[] existed)
    {
        using (RegistryKey root = RegistryKey.OpenBaseKey(
            RegistryHive.CurrentUser, RegistryView.Registry64))
        {
            for (int i = 0; i < OneDriveUserPaths.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                using RegistryKey? key = root.OpenSubKey(OneDriveUserPaths[i], writable: false);
                existed[i] = key is not null;
            }
        }
        var originals = new RegistryBackupStore.Target[OneDriveUserPaths.Length];
        for (int i = 0; i < OneDriveUserPaths.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            originals[i] = new RegistryBackupStore.Target(
                OneDriveBackupIds[i], RegistryHive.CurrentUser,
                OneDriveUserPaths[i], OneDrivePinnedName);
        }
        await TweakFactory.Backups.SaveOriginalsAsync(originals, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        await AtomicFileService.WriteTextAsync(
            OneDriveNavReceiptFile, EncodeOneDriveNavReceipt(existed[0], existed[1]),
            token).ConfigureAwait(false);
    }
}
