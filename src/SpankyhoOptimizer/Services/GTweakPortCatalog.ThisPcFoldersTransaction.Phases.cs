using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static async Task RemoveThisPcEntryAsyncPhase(string clsid, CancellationToken token, bool originallyExisted)
    {
        await Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            using RegistryKey root = RegistryKey.OpenBaseKey(
                RegistryHive.LocalMachine, RegistryView.Registry64);
            using RegistryKey? witness = root.OpenSubKey(
                ThisPcNamespacePath, writable: false);
            if (witness is null) return;
            using RegistryKey? parent = root.OpenSubKey(
                ThisPcNamespacePath, writable: true);
            // Podklíč se čtením nalezen, ale pro zápis otevřít nejde, není
            // „nemáte co odebrat": je to odmítnutí, po kterém položka dál
            // existuje, a tichý návrat by hlásil odebráno.
            if (parent is null)
                throw new UnauthorizedAccessException(
                    "Nadřazené místo Tento počítač nelze otevřít pro zápis, " +
                    "položka tedy zůstala na místě.");

            using (RegistryKey? entry = parent.OpenSubKey(clsid, writable: false))
            {
                if (entry is null) return;
                if (!originallyExisted)
                    throw new InvalidOperationException(
                        "Položka vznikla po uložení původního stavu; její mazání je zablokováno.");
                if (!IsNamespaceEntryEmpty(entry))
                    throw new InvalidOperationException(
                        "Položka Tento počítač obsahuje vlastní hodnoty nebo podklíče. " +
                        "Mazání je zablokováno.");
            }
            token.ThrowIfCancellationRequested();
            // DeleteSubKey (not DeleteSubKeyTree) refuses non-empty entries.
            parent.DeleteSubKey(clsid, throwOnMissingSubKey: false);
            using RegistryKey? after = parent.OpenSubKey(clsid, false);
            if (after is not null)
                throw new IOException(
                    "Windows nepotvrdil odebrání položky Tento počítač.");
        }, token).ConfigureAwait(false);
    }
}
