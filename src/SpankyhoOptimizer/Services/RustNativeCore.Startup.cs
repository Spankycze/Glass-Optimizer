using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint StartupProcessAbi = 0x000D8E00;

    private static int _startupProcessAbi = -1;

    internal const int StartupSourceKindUnknown = 0;

    internal const int StartupSourceKindRegistry = 1;

    internal const int StartupSourceKindStartupFolder = 2;

    internal const int StartupSourceKindScheduledTask = 3;

    // ========================================================================
    // Startup Manager Rules FFI
    // ========================================================================

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_startup_classify_source_kind(
        [MarshalAs(UnmanagedType.LPWStr)] string? sourceKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_startup_is_legacy_desktop_ini(
        [MarshalAs(UnmanagedType.LPWStr)] string? sourceKind,
        [MarshalAs(UnmanagedType.LPWStr)] string? sourceId);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_startup_should_persist_delta_baseline(
        byte committedPresent,
        int committedCount,
        int currentCount,
        long committedUtcTicks,
        long nowUtcTicks,
        byte sequenceEqual);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_startup_compute_delta(
        [In] byte[]? prevBuf,
        nuint prevLen,
        [In] byte[]? currBuf,
        nuint currLen,
        out StartupDeltaNative outDelta);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_startup_is_admissible_registry_move(
        [MarshalAs(UnmanagedType.LPWStr)] string? sourceKind,
        byte canToggle,
        [MarshalAs(UnmanagedType.LPWStr)] string? name,
        [MarshalAs(UnmanagedType.LPWStr)] string? command,
        int hiveCode,
        int viewCode,
        [MarshalAs(UnmanagedType.LPWStr)] string? runPath);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_startup_is_movable_reg_value_kind(int kindCode);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_startup_requires_elevation(
        [MarshalAs(UnmanagedType.LPWStr)] string? sourceKind,
        int hiveCode,
        [MarshalAs(UnmanagedType.LPWStr)] string? runPath,
        [MarshalAs(UnmanagedType.LPWStr)] string? commonStartup,
        byte isDelete);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_startup_is_protected_task_delete_path(
        [MarshalAs(UnmanagedType.LPWStr)] string? taskPath);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_startup_matches_expected_command(
        byte valueIsString,
        [MarshalAs(UnmanagedType.LPWStr)] string? currentValue,
        [MarshalAs(UnmanagedType.LPWStr)] string? expectedCommand);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_startup_may_recreate_source_rollback(
        byte sourceDeletedByUs,
        byte currentSourcePresent);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_startup_may_delete_rollback_target(
        byte targetWrittenByUs,
        byte sourceRestored,
        byte targetIsString,
        [MarshalAs(UnmanagedType.LPWStr)] string? targetValue,
        int targetKind,
        [MarshalAs(UnmanagedType.LPWStr)] string? originalCommand,
        int originalKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_startup_validate_folder_source(
        [MarshalAs(UnmanagedType.LPWStr)] string? sourceId,
        [MarshalAs(UnmanagedType.LPWStr)] string? runPath,
        [MarshalAs(UnmanagedType.LPWStr)] string? userStartup,
        [MarshalAs(UnmanagedType.LPWStr)] string? commonStartup,
        byte enabled);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_startup_check_target_vacancy(
        [In] byte[]? targetNamesUtf8,
        nuint targetNamesLen,
        [MarshalAs(UnmanagedType.LPWStr)] string? entryName,
        byte currentValuePresent);

    // ========================================================================
    // Managed Wrappers — Startup Manager Rules
    // ========================================================================

    private static int MapHiveCode(RegistryHive hive) => hive switch
    {
        RegistryHive.CurrentUser => 1,
        RegistryHive.LocalMachine => 2,
        _ => 0
    };

    private static int MapViewCode(RegistryView view) => view switch
    {
        RegistryView.Registry32 => 32,
        RegistryView.Registry64 => 64,
        _ => 0
    };

    internal static bool TryClassifyStartupSourceKind(string? sourceKind, out int kindCode)
    {
        kindCode = StartupSourceKindUnknown;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            int verdict = spanky_startup_classify_source_kind(sourceKind);
            if (verdict < 0)
                return false;
            kindCode = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryIsLegacyStartupDesktopIni(string? sourceKind, string? sourceId, out bool isLegacy)
    {
        isLegacy = false;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            int verdict = spanky_startup_is_legacy_desktop_ini(sourceKind, sourceId);
            if (verdict is not (0 or 1))
                return false;
            isLegacy = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryIsAdmissibleRegistryStartupMove(StartupEntry item, out bool admissible)
    {
        admissible = false;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            int verdict = spanky_startup_is_admissible_registry_move(
                item.SourceKind,
                (byte)(item.CanToggle ? 1 : 0),
                item.Name,
                item.Command,
                MapHiveCode(item.Hive),
                MapViewCode(item.View),
                item.RunPath);
            if (verdict is not (0 or 1))
                return false;
            admissible = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryIsMovableRegistryStartupValueKind(RegistryValueKind kind, out bool movable)
    {
        movable = false;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            int verdict = spanky_startup_is_movable_reg_value_kind((int)kind);
            if (verdict is not (0 or 1))
                return false;
            movable = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryStartupRequiresElevation(
        StartupEntry item,
        string commonStartupFolder,
        bool isDelete,
        out bool requiresElevation)
    {
        requiresElevation = true;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            int verdict = spanky_startup_requires_elevation(
                item.SourceKind,
                MapHiveCode(item.Hive),
                item.RunPath,
                commonStartupFolder,
                (byte)(isDelete ? 1 : 0));
            if (verdict is not (0 or 1))
                return false;
            requiresElevation = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryIsProtectedStartupTaskDeletePath(string? taskPath, out bool isProtected)
    {
        isProtected = true;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            int verdict = spanky_startup_is_protected_task_delete_path(taskPath);
            if (verdict is not (0 or 1))
                return false;
            isProtected = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryMatchesExpectedRegistryCommand(
        object? currentValue,
        string expectedCommand,
        out bool matches)
    {
        matches = false;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            bool isString = currentValue is string;
            int verdict = spanky_startup_matches_expected_command(
                (byte)(isString ? 1 : 0),
                isString ? (string)currentValue! : null,
                expectedCommand);
            if (verdict is not (0 or 1))
                return false;
            matches = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryMayRecreateStartupSourceDuringRollback(
        bool sourceDeletedByUs,
        object? currentSource,
        out bool mayRecreate)
    {
        mayRecreate = false;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            int verdict = spanky_startup_may_recreate_source_rollback(
                (byte)(sourceDeletedByUs ? 1 : 0),
                (byte)(currentSource is not null ? 1 : 0));
            if (verdict is not (0 or 1))
                return false;
            mayRecreate = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryMayDeleteStartupRollbackTarget(
        bool targetWrittenByUs,
        bool sourceRestored,
        object? targetValue,
        RegistryValueKind targetKind,
        string originalCommand,
        RegistryValueKind originalKind,
        out bool mayDelete)
    {
        mayDelete = false;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            bool targetIsString = targetValue is string;
            int verdict = spanky_startup_may_delete_rollback_target(
                (byte)(targetWrittenByUs ? 1 : 0),
                (byte)(sourceRestored ? 1 : 0),
                (byte)(targetIsString ? 1 : 0),
                targetIsString ? (string)targetValue! : null,
                (int)targetKind,
                originalCommand,
                (int)originalKind);
            if (verdict is not (0 or 1))
                return false;
            mayDelete = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryValidateStartupFolderSource(
        string? sourceId,
        string? runPath,
        string userStartup,
        string commonStartup,
        bool enabled,
        out bool valid)
    {
        valid = false;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            int verdict = spanky_startup_validate_folder_source(
                sourceId,
                runPath,
                userStartup,
                commonStartup,
                (byte)(enabled ? 1 : 0));
            if (verdict is not (0 or 1))
                return false;
            valid = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryCheckStartupTargetVacancy(
        IEnumerable<string> targetNames,
        object? currentValue,
        string entryName,
        out int statusCode)
    {
        statusCode = -1;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            string joined = string.Join('\0', targetNames);
            byte[] namesBytes = joined.Length == 0 ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(joined);
            int verdict = spanky_startup_check_target_vacancy(
                namesBytes.Length == 0 ? null : namesBytes,
                (nuint)namesBytes.Length,
                entryName,
                (byte)(currentValue is not null ? 1 : 0));
            if (verdict is < 0 or > 2)
                return false;
            statusCode = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
