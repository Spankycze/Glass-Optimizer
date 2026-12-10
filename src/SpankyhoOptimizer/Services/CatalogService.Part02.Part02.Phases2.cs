using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class CatalogService
{

    private static TweakDefinition ExplorerFolderDiscoveryTweakPhase(string path, string backupId)
    {
        return TweakFactory.Command(
            backupId, "ui", "Explorer",
            "Vypnout automatické rozpoznávání typu složek",
            "Nastaví obecný typ složek bez mazání vlastních pohledů Exploreru.",
            ct =>
            {
                // TweakEngine runs DetectAsync on a thread-pool slot; the inner
                // Task.Run hop only added a second scheduler dispatch.
                ct.ThrowIfCancellationRequested();
                using var key = Registry.CurrentUser.OpenSubKey(path);
                return Task.FromResult(key?.GetValue("FolderType") is string value &&
                    string.Equals(value, "NotSpecified", StringComparison.OrdinalIgnoreCase));
            },
            async (on, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                if (on)
                {
                    // Old implementation irreversibly erased Bags and BagMRU.
                    // Preserve the original REG_SZ type and its absence instead.
                    await TweakFactory.Backups.SaveOriginalAsync(
                        backupId, RegistryHive.CurrentUser, path, "FolderType", ct)
                        .ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    using var key = Registry.CurrentUser.CreateSubKey(path, writable: true);
                    key.SetValue("FolderType", "NotSpecified", RegistryValueKind.String);
                }
                else if (!await TweakFactory.Backups.RestoreAsync(backupId, ct)
                    .ConfigureAwait(false))
                {
                    throw new InvalidOperationException(
                        "Chybí záloha původního typu složek; nebudu mazat nastavení Exploreru.");
                }
            },
            false, TweakRisk.Optional, true, "Nízký",
            "Původní individuální pohledy složek zůstávají zachované. Změna se může projevit až po novém otevření okna Exploreru.");
    }
}
