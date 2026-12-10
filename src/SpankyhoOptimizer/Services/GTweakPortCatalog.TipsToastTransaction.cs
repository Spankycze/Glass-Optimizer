using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{
    private static readonly string[] TipsToastBackupIds =
    [
        "gt.ui.tipstoast.cu",
        "gt.ui.tipstoast.lm"
    ];

    private static async Task RestoreTipsToastAsync(
        Func<string, CancellationToken, Task<bool>> restore)
    {
        var errors = new List<Exception>();
        foreach (string id in TipsToastBackupIds)
        {
            try
            {
                // Rollback is deliberately not interrupted by an already-cancelled request.
                if (!await restore(id, CancellationToken.None).ConfigureAwait(false))
                    errors.Add(new InvalidOperationException("Chybí původní hodnota pro " + id));
            }
            catch (Exception ex)
            {
                errors.Add(new InvalidOperationException("Nelze obnovit " + id, ex));
            }
        }
        if (errors.Count > 0)
            throw new AggregateException("Obnova nastavení upozornění Windows není úplná.", errors);
    }

    internal static async Task ExecuteTipsToastMutationAsync(
        bool enabled,
        Func<CancellationToken, Task> captureOriginals,
        Func<CancellationToken, Task> apply,
        Func<string, CancellationToken, Task<bool>> restore,
        CancellationToken ct)
    {
        if (!enabled)
        {
            await RestoreTipsToastAsync(restore).ConfigureAwait(false);
            return;
        }

        ct.ThrowIfCancellationRequested();
        // No Windows writes may occur until both original values are safely captured.
        await captureOriginals(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        try
        {
            await apply(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }
        catch (Exception mutationError)
        {
            try
            {
                await RestoreTipsToastAsync(restore).ConfigureAwait(false);
            }
            catch (Exception recoveryError)
            {
                throw new AggregateException("Změna upozornění i rollback selhaly.",
                    mutationError, recoveryError);
            }
            throw;
        }
    }

    private static Task SetTipsToastAsync(bool on, CancellationToken ct)
    {
        const string cu = @"Software\Microsoft\Windows\CurrentVersion\PushNotifications";
        const string lm = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer";
        return ExecuteTipsToastMutationAsync(
            on,
            async token =>
            {
                await TweakFactory.Backups.SaveOriginalsAsync(new[]
                {
                    new RegistryBackupStore.Target(TipsToastBackupIds[0],
                        RegistryHive.CurrentUser, cu, "ToastEnabled"),
                    new RegistryBackupStore.Target(TipsToastBackupIds[1],
                        RegistryHive.LocalMachine, lm, "AllowOnlineTips"),
                }, token).ConfigureAwait(false);
            },
            token =>
            {
                token.ThrowIfCancellationRequested();
                using var userKey = Registry.CurrentUser.CreateSubKey(cu, writable: true);
                userKey.SetValue("ToastEnabled", 0, RegistryValueKind.DWord);
                token.ThrowIfCancellationRequested();
                using var machineKey = Registry.LocalMachine.CreateSubKey(lm, writable: true);
                machineKey.SetValue("AllowOnlineTips", 0, RegistryValueKind.DWord);
                token.ThrowIfCancellationRequested();
                if (userKey.GetValueKind("ToastEnabled") != RegistryValueKind.DWord ||
                    Convert.ToInt32(userKey.GetValue("ToastEnabled", -1)) != 0 ||
                    machineKey.GetValueKind("AllowOnlineTips") != RegistryValueKind.DWord ||
                    Convert.ToInt32(machineKey.GetValue("AllowOnlineTips", -1)) != 0)
                    throw new IOException("Windows nepotvrdil obě změny upozornění.");
                return Task.CompletedTask;
            },
            (id, token) => TweakFactory.Backups.RestoreAsync(id, token),
            ct);
    }

    internal static async Task RunTipsToastMutationSmokeAsync()
    {
        var counters = new int[2];
        var restored = new List<string>();
        Func<CancellationToken, Task> capture = _ =>
        {
            counters[0]++;
            return Task.CompletedTask;
        };
        Func<CancellationToken, Task> write = _ =>
        {
            counters[1]++;
            return Task.CompletedTask;
        };
        Func<string, CancellationToken, Task<bool>> restore = (id, _) =>
        {
            restored.Add(id);
            return Task.FromResult(true);
        };

        await RunTipsToastSmokeCases14Async(capture, write, restore, restored, counters);
        await RunTipsToastSmokeCases58Async(capture, write, restore, restored, counters);
    }
}
