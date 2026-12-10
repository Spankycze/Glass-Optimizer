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

    private static Task SetSecurityNotificationsAsyncPhase(bool on, System.Threading.CancellationToken ct, string cu, string lm, string policy)
    {
        return ExecuteSecurityNotificationsMutationAsync(
            on,
            async token =>
            {
                await TweakFactory.Backups.SaveOriginalsAsync(new[]
                {
                    new RegistryBackupStore.Target(SecurityNotificationBackupIds[0],
                        RegistryHive.CurrentUser, cu, "Enabled"),
                    new RegistryBackupStore.Target(SecurityNotificationBackupIds[1],
                        RegistryHive.LocalMachine, lm, "DisableNotifications"),
                    new RegistryBackupStore.Target(SecurityNotificationBackupIds[2],
                        RegistryHive.LocalMachine, policy, "DisableNotifications"),
                }, token).ConfigureAwait(false);
            },
            token =>
            {
                token.ThrowIfCancellationRequested();
                using var a = Registry.CurrentUser.CreateSubKey(cu, true);
                a.SetValue("Enabled", 0, RegistryValueKind.DWord);
                token.ThrowIfCancellationRequested();
                using var b = Registry.LocalMachine.CreateSubKey(lm, true);
                b.SetValue("DisableNotifications", 1, RegistryValueKind.DWord);
                token.ThrowIfCancellationRequested();
                using var c = Registry.LocalMachine.CreateSubKey(policy, true);
                c.SetValue("DisableNotifications", 1, RegistryValueKind.DWord);
                token.ThrowIfCancellationRequested();
                if (Convert.ToInt32(a.GetValue("Enabled", -1)) != 0 ||
                    Convert.ToInt32(b.GetValue("DisableNotifications", -1)) != 1 ||
                    Convert.ToInt32(c.GetValue("DisableNotifications", -1)) != 1)
                    throw new InvalidOperationException("Windows nepotvrdil změnu všech upozornění.");
                return Task.CompletedTask;
            },
            (id, token) => TweakFactory.Backups.RestoreAsync(id, token),
            ct);
    }
}
