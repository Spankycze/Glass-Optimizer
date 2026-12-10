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
    internal static string RunCommunityCursorAtomicSmoke()
    {
        string parent = Path.Combine(Path.GetTempPath(),
            "spanky-cursor-atomic-" + Guid.NewGuid().ToString("N"));
        string root = Path.Combine(parent, "pack");
        string outside = Path.Combine(parent, "outside.cur");
        Directory.CreateDirectory(root);
        return RunCommunityCursorAtomicSmokePhase(parent, root, outside);
    }

    // Commit cursor roles AND app metadata together. In case a registry write,
    // Windows scheme refresh or verification fails, restore all previously
    // written values (including their original registry value kinds).
    private static void ApplyCursorMutationBatch(
        IReadOnlyList<CursorMutation> changes,
        Func<CursorMutation, CursorSavedValue> readOriginal,
        Action<CursorMutation> write,
        Action<CursorMutation> remove,
        Action verifyAndRefresh,
        Action restoreRefresh)
    {
        RegistryBatchCommit.Run(
            changes,
            readOriginal,
            saved => saved.Exists,
            saved => saved.Value,
            saved => saved.Kind,
            write,
            (change, value, kind) => change with { Value = value!, Kind = kind },
            remove,
            verifyAndRefresh,
            restoreRefresh,
            "Community kurzory selhaly a původní schéma se nepodařilo plně obnovit.");
    }

    private static CursorSavedValue ReadCursorRegistryValue(RegistryKey key, string name)
    {
        if (!key.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase))
            return new CursorSavedValue(false, null, RegistryValueKind.String);
        object? value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value == null)
            throw new InvalidDataException($"Nelze zálohovat hodnotu kurzoru: {name}");
        return new CursorSavedValue(true, value, key.GetValueKind(name));
    }

    public static void Apply(CommunityCursorPack pack)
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

    public static bool IsApplied(CommunityCursorPack pack)
    {
        if (IsAppliedFromFolder(pack, pack.Folder))
            return true;

        string persistentFolder = Path.Combine(PersistentRoot, pack.Id);
        if (!string.Equals(
                Path.GetFullPath(persistentFolder).TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(pack.Folder).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase) &&
            IsAppliedFromFolder(pack, persistentFolder))
            return true;

        return false;
    }

    private static bool IsAppliedFromFolder(CommunityCursorPack pack, string folder)
    {
        string ini = Path.Combine(folder, "pack.ini");
        if (!File.Exists(ini)) return false;

        var values = ReadIni(ini);
        using var key = Registry.CurrentUser.OpenSubKey(CursorKeyPath);
        if (key == null) return false;

        bool any = false;
        foreach (string role in Roles)
        {
            string? file = Get(values, role);
            if (string.IsNullOrWhiteSpace(file)) continue;

            string expected = Path.GetFullPath(Path.Combine(folder, file));
            string actual = key.GetValue(role)?.ToString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(actual))
                return false;
            if (!string.Equals(Path.GetFullPath(actual), expected, StringComparison.OrdinalIgnoreCase))
                return false;
            any = true;
        }

        return any;
    }

    private static Dictionary<string, string> ReadIni(string path)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;
            int i = line.IndexOf('=');
            if (i <= 0) continue;
            d[line[..i].Trim()] = line[(i + 1)..].Trim();
        }
        return d;
    }

    private static string? Get(Dictionary<string, string> values, string key) =>
        values.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint param, IntPtr value, uint flags);
}