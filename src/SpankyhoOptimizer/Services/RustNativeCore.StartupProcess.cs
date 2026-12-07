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

    internal const int ProcAppendActionSkip = 0;
    internal const int ProcAppendActionLine = 1;
    internal const int ProcAppendActionTruncated = 2;

    internal const int ProcExitClassNormal = 0;
    internal const int ProcExitClassError = 1;
    internal const int ProcExitClassSlow = 2;

    internal const byte ProcDetailSourceNone = 0;
    internal const byte ProcDetailSourceStdOut = 1;
    internal const byte ProcDetailSourceStdErr = 2;

    private static bool StartupProcessAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_startupProcessAbi < 0)
                _startupProcessAbi = Version >= StartupProcessAbi ? 1 : 0;
            return _startupProcessAbi == 1;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct StartupDeltaNative
    {
        public int Added;
        public int Removed;
        public int Changed;
    }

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
    // Process Runner Rules FFI
    // ========================================================================

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_proc_concurrency_limit(int processorCount);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_proc_is_trusted_windows_tool(
        [MarshalAs(UnmanagedType.LPWStr)] string? fileName,
        byte extractBasename);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_proc_resolve_trusted_path_utf8(
        [MarshalAs(UnmanagedType.LPWStr)] string? file,
        [MarshalAs(UnmanagedType.LPWStr)] string? system32,
        [Out] byte[]? outBuf,
        nuint outCap,
        out byte outRequiresExistsCheck);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_proc_harden_arguments_utf8(
        [MarshalAs(UnmanagedType.LPWStr)] string? resolvedFile,
        [MarshalAs(UnmanagedType.LPWStr)] string? arguments,
        [Out] byte[]? outBuf,
        nuint outCap,
        out byte outModified);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_proc_build_hardened_path_utf8(
        [MarshalAs(UnmanagedType.LPWStr)] string? windows,
        [MarshalAs(UnmanagedType.LPWStr)] string? system32,
        [MarshalAs(UnmanagedType.LPWStr)] string? fileName,
        [Out] byte[]? outBuf,
        nuint outCap,
        out byte outIsPowerShell);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_proc_bounded_append_plan(
        int currentLen,
        int lineLen,
        int newlineLen,
        int maxChars,
        out int outCopyLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_proc_classify_exit(
        int exitCode,
        long elapsedTicks,
        byte logNonZeroAsError,
        int stderrLen,
        int stdoutLen,
        out byte outDetailSource,
        out int outDetailMaxChars);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_proc_classify_cancellation(
        byte callerCanceled,
        byte hasTimeout,
        byte linkedCanceled,
        byte isQueueStage);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_proc_is_telemetry_enabled(
        byte sentinelExists,
        long sentinelWriteUtcTicks,
        long nowUtcTicks,
        [MarshalAs(UnmanagedType.LPWStr)] string? envValue);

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

    internal static bool TryShouldPersistStartupDeltaBaseline(
        bool committedPresent,
        int committedCount,
        int currentCount,
        DateTime committedUtc,
        DateTime nowUtc,
        bool sequenceEqual,
        out bool shouldPersist)
    {
        shouldPersist = true;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            int verdict = spanky_startup_should_persist_delta_baseline(
                (byte)(committedPresent ? 1 : 0),
                committedCount,
                currentCount,
                committedUtc.Ticks,
                nowUtc.Ticks,
                (byte)(sequenceEqual ? 1 : 0));
            if (verdict is not (0 or 1))
                return false;
            shouldPersist = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    private static byte[] EncodeStartupDeltaRows(IReadOnlyList<StartupEntry> entries)
    {
        using var ms = new MemoryStream(Math.Max(64, entries.Count * 64));
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, (uint)entries.Count);
        ms.Write(lenBuf);

        foreach (var item in entries)
        {
            ms.WriteByte((byte)(item.Enabled ? 1 : 0));

            byte[] idBytes = Encoding.UTF8.GetBytes(item.Id ?? string.Empty);
            BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, (uint)idBytes.Length);
            ms.Write(lenBuf);
            ms.Write(idBytes);

            byte[] cmdBytes = Encoding.UTF8.GetBytes(item.Command ?? string.Empty);
            BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, (uint)cmdBytes.Length);
            ms.Write(lenBuf);
            ms.Write(cmdBytes);

            if (item.FilePath is null)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, uint.MaxValue);
                ms.Write(lenBuf);
            }
            else
            {
                byte[] pathBytes = Encoding.UTF8.GetBytes(item.FilePath);
                BinaryPrimitives.WriteUInt32LittleEndian(lenBuf, (uint)pathBytes.Length);
                ms.Write(lenBuf);
                ms.Write(pathBytes);
            }
        }
        return ms.ToArray();
    }

    internal static bool TryComputeStartupDelta(
        IReadOnlyList<StartupEntry> previous,
        IReadOnlyList<StartupEntry> current,
        out StartupInventoryDelta delta)
    {
        delta = new StartupInventoryDelta(0, 0, 0);
        if (!StartupProcessAvailable)
            return false;
        try
        {
            byte[] prevBytes = EncodeStartupDeltaRows(previous);
            byte[] currBytes = EncodeStartupDeltaRows(current);
            int verdict = spanky_startup_compute_delta(
                prevBytes,
                (nuint)prevBytes.Length,
                currBytes,
                (nuint)currBytes.Length,
                out StartupDeltaNative native);
            if (verdict != 1)
                return false;
            delta = new StartupInventoryDelta(native.Added, native.Removed, native.Changed);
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

    // ========================================================================
    // Managed Wrappers — Process Runner Rules
    // ========================================================================

    internal static bool TryGetProcessConcurrencyLimit(int processorCount, out int limit)
    {
        limit = 4;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            int verdict = spanky_proc_concurrency_limit(processorCount);
            if (verdict is < 4 or > 6)
                return false;
            limit = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryIsTrustedWindowsTool(string? fileName, bool extractBasename, out bool isTrusted)
    {
        isTrusted = false;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            int verdict = spanky_proc_is_trusted_windows_tool(fileName, (byte)(extractBasename ? 1 : 0));
            if (verdict is not (0 or 1))
                return false;
            isTrusted = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryResolveTrustedExecutablePath(
        string file,
        string system32,
        out string resolvedPath,
        out bool requiresExistsCheck)
    {
        resolvedPath = file;
        requiresExistsCheck = false;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            byte[] buffer = new byte[512];
            nint written = spanky_proc_resolve_trusted_path_utf8(
                file, system32, buffer, (nuint)buffer.Length, out byte req);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 65_536)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_proc_resolve_trusted_path_utf8(
                    file, system32, buffer, (nuint)buffer.Length, out req);
            }
            if (written < 0)
                return false;
            requiresExistsCheck = req == 1;
            resolvedPath = requiresExistsCheck
                ? Encoding.UTF8.GetString(buffer, 0, (int)written)
                : file;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryHardenProcessArguments(
        string resolvedFile,
        string arguments,
        out string hardenedArguments)
    {
        hardenedArguments = arguments;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            byte[] buffer = new byte[Math.Max(256, arguments.Length + 16)];
            nint written = spanky_proc_harden_arguments_utf8(
                resolvedFile, arguments, buffer, (nuint)buffer.Length, out byte modified);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 262_144)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_proc_harden_arguments_utf8(
                    resolvedFile, arguments, buffer, (nuint)buffer.Length, out modified);
            }
            if (written < 0)
                return false;
            hardenedArguments = modified == 1
                ? Encoding.UTF8.GetString(buffer, 0, (int)written)
                : arguments;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryBuildHardenedProcessPath(
        string windows,
        string system32,
        string fileName,
        out string hardenedPath,
        out bool isPowerShell)
    {
        hardenedPath = string.Empty;
        isPowerShell = false;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            byte[] buffer = new byte[1024];
            nint written = spanky_proc_build_hardened_path_utf8(
                windows, system32, fileName, buffer, (nuint)buffer.Length, out byte isPs);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 65_536)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_proc_build_hardened_path_utf8(
                    windows, system32, fileName, buffer, (nuint)buffer.Length, out isPs);
            }
            if (written < 0)
                return false;
            hardenedPath = Encoding.UTF8.GetString(buffer, 0, (int)written);
            isPowerShell = isPs == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryPlanBoundedAppend(
        int currentLen,
        int lineLen,
        int newlineLen,
        int maxChars,
        out int action,
        out int copyLen)
    {
        action = ProcAppendActionSkip;
        copyLen = 0;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            int verdict = spanky_proc_bounded_append_plan(
                currentLen, lineLen, newlineLen, maxChars, out copyLen);
            if (verdict is < 0 or > 2)
                return false;
            action = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryClassifyProcessExit(
        int exitCode,
        long elapsedTicks,
        bool logNonZeroAsError,
        int stderrLen,
        int stdoutLen,
        out int exitClass,
        out byte detailSource,
        out int detailMaxChars)
    {
        exitClass = ProcExitClassNormal;
        detailSource = ProcDetailSourceNone;
        detailMaxChars = 0;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            int verdict = spanky_proc_classify_exit(
                exitCode,
                elapsedTicks,
                (byte)(logNonZeroAsError ? 1 : 0),
                stderrLen,
                stdoutLen,
                out detailSource,
                out detailMaxChars);
            if (verdict is < 0 or > 2)
                return false;
            exitClass = verdict;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryClassifyProcessCancellation(
        bool callerCanceled,
        bool hasTimeout,
        bool linkedCanceled,
        bool isQueueStage,
        out bool isTimeout)
    {
        isTimeout = false;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            int verdict = spanky_proc_classify_cancellation(
                (byte)(callerCanceled ? 1 : 0),
                (byte)(hasTimeout ? 1 : 0),
                (byte)(linkedCanceled ? 1 : 0),
                (byte)(isQueueStage ? 1 : 0));
            if (verdict is not (0 or 1))
                return false;
            isTimeout = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryIsProcessTelemetryEnabled(
        bool sentinelExists,
        DateTime sentinelWriteUtc,
        DateTime nowUtc,
        string? envValue,
        out bool enabled)
    {
        enabled = false;
        if (!StartupProcessAvailable)
            return false;
        try
        {
            int verdict = spanky_proc_is_telemetry_enabled(
                (byte)(sentinelExists ? 1 : 0),
                sentinelWriteUtc.Ticks,
                nowUtc.Ticks,
                envValue);
            if (verdict is not (0 or 1))
                return false;
            enabled = verdict == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { _startupProcessAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
