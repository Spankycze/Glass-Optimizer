using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static Task SetToggleKeysShortcutPhaseAsync(bool disableHotkey, CancellationToken ct) =>
        ExecuteFilterKeysShortcutMutationAsync(
            disableHotkey,
            token => TweakFactory.Backups.SaveOriginalAsync(
                ToggleKeysShortcutId, RegistryHive.CurrentUser, ToggleKeysShortcutPath,
                ToggleKeysShortcutValue, token),
            token =>
            {
                token.ThrowIfCancellationRequested();
                using RegistryKey root = RegistryKey.OpenBaseKey(
                    RegistryHive.CurrentUser, RegistryView.Registry64);
                using RegistryKey key = root.OpenSubKey(ToggleKeysShortcutPath, writable: true)
                    ?? throw new IOException("Nastavení zkratky Toggle Keys není dostupné.");
                key.SetValue(ToggleKeysShortcutValue,
                    ToggleKeysShortcutOffFlags, RegistryValueKind.String);
                token.ThrowIfCancellationRequested();
                object? observed = key.GetValue(ToggleKeysShortcutValue, null,
                    RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (key.GetValueKind(ToggleKeysShortcutValue) != RegistryValueKind.String ||
                    observed is not string flags ||
                    !string.Equals(flags, ToggleKeysShortcutOffFlags, StringComparison.Ordinal))
                    throw new IOException("Windows nepotvrdil vypnutí zkratky Toggle Keys.");
                return Task.CompletedTask;
            },
            async token =>
            {
                if (await TweakFactory.Backups.RestoreAsync(ToggleKeysShortcutId, token).ConfigureAwait(false))
                    return true;

                using RegistryKey root = RegistryKey.OpenBaseKey(
                    RegistryHive.CurrentUser, RegistryView.Registry64);
                using RegistryKey? key = root.OpenSubKey(ToggleKeysShortcutPath, writable: true);
                if (key == null)
                    return false;

                key.SetValue(ToggleKeysShortcutValue, ToggleKeysShortcutDefaultFlags, RegistryValueKind.String);
                object? observed = key.GetValue(ToggleKeysShortcutValue, null,
                    RegistryValueOptions.DoNotExpandEnvironmentNames);
                return key.GetValueKind(ToggleKeysShortcutValue) == RegistryValueKind.String &&
                       observed is string flags &&
                       string.Equals(flags, ToggleKeysShortcutDefaultFlags, StringComparison.Ordinal);
            },
            ct);
}

