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
