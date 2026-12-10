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

    private static async Task SetLockScreenTimeoutAsyncPhase(bool expose, CancellationToken ct)
    {
        try
        {
            await ExecuteLockScreenTimeoutMutationAsync(
                expose,
                token =>
                {
                    token.ThrowIfCancellationRequested();
                    using RegistryKey root = RegistryKey.OpenBaseKey(
                        RegistryHive.LocalMachine, RegistryView.Registry64);
                    using RegistryKey? key = root.OpenSubKey(LockScreenTimeoutKey, false);
                    if (key is null)
                        throw new InvalidOperationException(
                            "Nastavení Console lock timeout není ve Windows dostupné.");
                    return TweakFactory.Backups.SaveOriginalAsync(
                        LockScreenTimeoutId, RegistryHive.LocalMachine, LockScreenTimeoutKey,
                        LockScreenTimeoutName, token);
                },
                token =>
                {
                    token.ThrowIfCancellationRequested();
                    using RegistryKey root = RegistryKey.OpenBaseKey(
                        RegistryHive.LocalMachine, RegistryView.Registry64);
                    using RegistryKey key = root.OpenSubKey(LockScreenTimeoutKey, writable: true)
                        ?? throw new IOException(
                            "Nastavení Console lock timeout nelze otevřít k zápisu.");
                    key.SetValue(LockScreenTimeoutName, 2, RegistryValueKind.DWord);
                    token.ThrowIfCancellationRequested();
                    if (!IsLockScreenTimeoutExposed(key))
                        throw new IOException(
                            "Windows nepotvrdil hodnotu Console lock timeout Attributes=2.");
                    return Task.CompletedTask;
                },
                token =>
                {
                    using RegistryKey root = RegistryKey.OpenBaseKey(
                        RegistryHive.LocalMachine, RegistryView.Registry64);
                    using RegistryKey? key = root.OpenSubKey(
                        LockScreenTimeoutKey, writable: false);
                    if (key is null)
                        throw new InvalidOperationException(
                            "Nastavení Console lock timeout bylo odstraněno mimo Optimizer.");
                    if (!IsLockScreenTimeoutExposed(key))
                        throw new InvalidOperationException(
                            "Console lock timeout byl změněn mimo Optimizer; " +
                            "původní nastavení nepřepíšu.");
                    return TweakFactory.Backups.RestoreAsync(LockScreenTimeoutId, token);
                }, ct).ConfigureAwait(false);
        }
        finally { LockScreenTimeoutGate.Release(); }
    }
}
