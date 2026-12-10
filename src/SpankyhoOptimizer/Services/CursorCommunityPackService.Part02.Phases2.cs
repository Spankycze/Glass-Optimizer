using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class CursorCommunityPackService
{

    public static void ApplyPhase(CommunityCursorPack pack)
    {
        // Validate *all* source roles before staging files or touching HKCU.
        // Previously Arrow could be written, then a missing Hand would throw,
        // leaving Windows with a partly applied cursor scheme.
        _ = ResolveValidatedRoles(pack.Folder);
        CommunityCursorPack activePack = StagePersistentPack(pack);
        var resolved = ResolveValidatedRoles(activePack.Folder);

        using var key = Registry.CurrentUser.CreateSubKey(CursorKeyPath, true)
            ?? throw new InvalidOperationException("Nelze otevřít Windows cursor registry.");
        using var app = Registry.CurrentUser.CreateSubKey(AppKeyPath, true)
            ?? throw new InvalidOperationException("Nelze otevřít metadata community kurzorů.");

        var changes = new List<CursorMutation>(resolved.Count + 5);
        foreach (var (role, path) in resolved)
            changes.Add(new CursorMutation(false, role, path, RegistryValueKind.String));
        changes.Add(new CursorMutation(false, "", pack.Name, RegistryValueKind.String));
        changes.Add(new CursorMutation(false, "Scheme Source", 1, RegistryValueKind.DWord));
        changes.Add(new CursorMutation(true, "CommunityPack", pack.Id, RegistryValueKind.String));
        changes.Add(new CursorMutation(true, "CommunityPackName", pack.Name, RegistryValueKind.String));
        // Prevent the cursor startup watchdog from overriding a verified pack.
        changes.Add(new CursorMutation(true, "Skin", "WindowsDefault", RegistryValueKind.String));

        RegistryKey SelectKey(CursorMutation change) => change.Metadata ? app : key;
        void Refresh()
        {
            // HKCU already holds the new scheme. SPIF_UPDATEINIFILE fails from this
            // elevated WinUI process on current Windows builds; a flags-0 reload is enough.
            if (RustNativeCore.TryReloadSystemCursorsWithFlags(0, out bool reloaded, out int nativeErr))
            {
                if (!reloaded)
                    throw new System.ComponentModel.Win32Exception(
                        nativeErr, "Windows cursor scheme refresh selhal.");
                return;
            }
            if (!SystemParametersInfo(SpiSetCursors, 0, IntPtr.Zero, 0))
                throw new System.ComponentModel.Win32Exception(
                    Marshal.GetLastWin32Error(), "Windows cursor scheme refresh selhal.");
        }

        ApplyCursorMutationBatch(
            changes,
            change => ReadCursorRegistryValue(SelectKey(change), change.Name),
            change => SelectKey(change).SetValue(change.Name, change.Value, change.Kind),
            change => SelectKey(change).DeleteValue(change.Name, throwOnMissingValue: false),
            () =>
            {
                Refresh();
                if (!IsApplied(activePack))
                    throw new InvalidOperationException(
                        "Windows nepotvrdil community cursor pack po Apply.");
            },
            Refresh);
    }
}

