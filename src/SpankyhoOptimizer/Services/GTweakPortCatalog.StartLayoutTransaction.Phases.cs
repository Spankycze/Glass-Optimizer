using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static Task SetStartLayoutPhaseAsync(bool enable, CancellationToken ct) =>
        ExecuteStartLayoutMutationAsync(
            enable,
            async token =>
            {
                await TweakFactory.Backups.SaveOriginalAsync(StartLayoutCuBackup,
                    RegistryHive.CurrentUser, StartLayoutCuPath, "Start_Layout", token)
                    .ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                await TweakFactory.Backups.SaveOriginalAsync(StartLayoutLmBackup,
                    RegistryHive.LocalMachine, StartLayoutLmPath, "HideRecommendedSection", token)
                    .ConfigureAwait(false);
            },
            token =>
            {
                token.ThrowIfCancellationRequested();
                using RegistryKey cuRoot = RegistryKey.OpenBaseKey(
                    RegistryHive.CurrentUser, RegistryView.Registry64);
                using RegistryKey lmRoot = RegistryKey.OpenBaseKey(
                    RegistryHive.LocalMachine, RegistryView.Registry64);
                using RegistryKey cu = cuRoot.OpenSubKey(StartLayoutCuPath, writable: true)
                    ?? throw new IOException("Nelze otevřít uživatelské nastavení Start menu.");
                // Policy subtree can be absent; create it only during an explicit ON.
                using RegistryKey lm = lmRoot.CreateSubKey(StartLayoutLmPath, writable: true)
                    ?? throw new IOException("Nelze otevřít zásady Start menu.");

                cu.SetValue("Start_Layout", 1, RegistryValueKind.DWord);
                token.ThrowIfCancellationRequested();
                lm.SetValue("HideRecommendedSection", 1, RegistryValueKind.DWord);
                token.ThrowIfCancellationRequested();

                static bool Verified(RegistryKey key, string valueName)
                {
                    object? actual = key.GetValue(valueName, null,
                        RegistryValueOptions.DoNotExpandEnvironmentNames);
                    return actual is int value && value == 1 &&
                           key.GetValueKind(valueName) == RegistryValueKind.DWord;
                }
                if (!AreStartLayoutTargetsApplied(
                    Verified(cu, "Start_Layout"),
                    Verified(lm, "HideRecommendedSection")))
                    throw new IOException("Windows nepotvrdil obě hodnoty Start menu.");
                return Task.CompletedTask;
            },
            (index, token) => TweakFactory.Backups.RestoreAsync(
                index == 0 ? StartLayoutCuBackup : StartLayoutLmBackup, token),
            ct);
}

