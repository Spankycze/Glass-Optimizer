using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task SetFastShutdownAndHungAppAsyncPhase(System.Threading.CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            using RegistryKey root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using RegistryKey key = root.OpenSubKey(DesktopControlPath, writable: true)
                ?? throw new System.IO.IOException("Nelze otevřít klíč Control Panel\\Desktop.");
            key.SetValue("WaitToKillAppTimeout", FastWaitToKillAppMs, RegistryValueKind.String);
            key.SetValue("HungAppTimeout", FastHungAppMs, RegistryValueKind.String);
            ct.ThrowIfCancellationRequested();

            if (!string.Equals(key.GetValue("WaitToKillAppTimeout") as string, FastWaitToKillAppMs, StringComparison.Ordinal) ||
                !string.Equals(key.GetValue("HungAppTimeout") as string, FastHungAppMs, StringComparison.Ordinal))
            {
                throw new System.IO.IOException("Windows nepotvrdil nastavení timeoutů ukončování aplikací.");
            }
        }
        catch (Exception original)
        {
            try
            {
                await RestoreFastShutdownTimeoutsAsync(System.Threading.CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception rollback)
            {
                throw new AggregateException("Změna timeoutů ukončování aplikací i její rollback selhaly.", original, rollback);
            }
            throw;
        }
    }
}
