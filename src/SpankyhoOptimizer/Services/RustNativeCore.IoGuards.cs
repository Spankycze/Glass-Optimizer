using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal const uint IoGuardsAbi = 0x000D8900;
    private static int _ioGuardsAbi = -1;

    private static bool IoGuardsAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            if (_ioGuardsAbi < 0)
                _ioGuardsAbi = Version >= IoGuardsAbi ? 1 : 0;
            return _ioGuardsAbi == 1;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CrashLoopEvaluationNative
    {
        public int ConsecutiveFailures;
        public byte SafeMode;
        public byte PreviousIncomplete;
        public byte VersionMatched;
        public byte Reserved;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_atomic_write_bytes(
        [MarshalAs(UnmanagedType.LPWStr)] string path,
        byte[]? bytes,
        nuint len);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_atomic_write_durable_temp(
        [MarshalAs(UnmanagedType.LPWStr)] string path,
        byte[]? bytes,
        nuint len);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_atomic_replace_file(
        [MarshalAs(UnmanagedType.LPWStr)] string tempPath,
        [MarshalAs(UnmanagedType.LPWStr)] string destPath);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_crash_loop_evaluate(
        [MarshalAs(UnmanagedType.LPWStr)] string currentVersion,
        byte hasPrevious,
        [MarshalAs(UnmanagedType.LPWStr)] string? previousVersion,
        int previousFailures,
        long previousLastStartTicks,
        byte hasPreviousLastComplete,
        long previousLastCompleteTicks,
        byte forcedForRun,
        out CrashLoopEvaluationNative evaluation);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_crash_loop_read_hkcu(
        [MarshalAs(UnmanagedType.LPWStr)] string subkey,
        [Out] ushort[] versionBuf,
        uint versionCapUnits,
        out uint outVersionLen,
        out int outFailures,
        out long outLastStartBinary,
        out long outLastCompleteBinary);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_crash_loop_write_hkcu(
        [MarshalAs(UnmanagedType.LPWStr)] string subkey,
        [MarshalAs(UnmanagedType.LPWStr)] string version,
        int consecutiveFailures,
        long lastStartBinary,
        long lastCompleteBinary);

    internal static bool TryAtomicWriteBytes(string path, byte[] bytes)
    {
        if (!IoGuardsAvailable || string.IsNullOrWhiteSpace(path) || bytes is null)
            return false;
        try
        {
            int rc = spanky_atomic_write_bytes(
                path,
                bytes.Length == 0 ? null : bytes,
                (nuint)bytes.Length);
            return rc == 0;
        }
        catch (EntryPointNotFoundException) { _ioGuardsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAtomicWriteDurableTemp(string tempPath, byte[] bytes, out bool alreadyExists)
    {
        alreadyExists = false;
        if (!IoGuardsAvailable || string.IsNullOrWhiteSpace(tempPath) || bytes is null)
            return false;
        try
        {
            int rc = spanky_atomic_write_durable_temp(
                tempPath,
                bytes.Length == 0 ? null : bytes,
                (nuint)bytes.Length);
            if (rc == 0)
                return true;
            if (rc == -2)
            {
                alreadyExists = true;
                return false;
            }
            return false;
        }
        catch (EntryPointNotFoundException) { _ioGuardsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryAtomicReplaceFile(string tempPath, string destPath)
    {
        if (!IoGuardsAvailable || string.IsNullOrWhiteSpace(tempPath) || string.IsNullOrWhiteSpace(destPath))
            return false;
        try
        {
            return spanky_atomic_replace_file(tempPath, destPath) == 0;
        }
        catch (EntryPointNotFoundException) { _ioGuardsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryEvaluateCrashLoop(
        string currentVersion,
        StartupState? previous,
        bool forcedForRun,
        out int consecutiveFailures,
        out bool safeMode)
    {
        consecutiveFailures = 0;
        safeMode = false;
        if (!IoGuardsAvailable || string.IsNullOrEmpty(currentVersion))
            return false;
        try
        {
            byte hasPrevious = (byte)(previous is not null ? 1 : 0);
            byte hasLastComplete = (byte)(previous?.LastCompleteUtc.HasValue == true ? 1 : 0);
            int rc = spanky_crash_loop_evaluate(
                currentVersion,
                hasPrevious,
                previous?.Version,
                previous?.ConsecutiveFailures ?? 0,
                previous?.LastStartUtc.Ticks ?? 0L,
                hasLastComplete,
                previous?.LastCompleteUtc?.Ticks ?? 0L,
                (byte)(forcedForRun ? 1 : 0),
                out CrashLoopEvaluationNative eval);
            if (rc != 0)
                return false;
            consecutiveFailures = eval.ConsecutiveFailures;
            safeMode = eval.SafeMode != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { _ioGuardsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryReadCrashLoopRegistryState(
        string subkey,
        out bool present,
        out StartupState? state)
    {
        present = false;
        state = null;
        if (!IoGuardsAvailable || string.IsNullOrWhiteSpace(subkey))
            return false;
        try
        {
            var versionBuf = new ushort[256];
            int rc = spanky_crash_loop_read_hkcu(
                subkey,
                versionBuf,
                (uint)versionBuf.Length,
                out uint versionLen,
                out int failures,
                out long startBinary,
                out long completeBinary);
            if (rc == 0)
            {
                present = false;
                state = null;
                return true;
            }
            if (rc != 1 || versionLen == 0 || versionLen > (uint)versionBuf.Length || startBinary == 0)
                return false;

            string version = new string(MemoryMarshal.Cast<ushort, char>(versionBuf.AsSpan(0, (int)versionLen)));
            if (string.IsNullOrWhiteSpace(version))
            {
                present = false;
                state = null;
                return true;
            }

            DateTime start = DateTime.FromBinary(startBinary);
            DateTime? complete = completeBinary == 0 ? null : DateTime.FromBinary(completeBinary);
            present = true;
            state = new StartupState(version, failures, start, complete);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (EntryPointNotFoundException) { _ioGuardsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }

    internal static bool TryWriteCrashLoopRegistryState(string subkey, StartupState state)
    {
        if (!IoGuardsAvailable || string.IsNullOrWhiteSpace(subkey) || state is null || string.IsNullOrWhiteSpace(state.Version))
            return false;
        try
        {
            int rc = spanky_crash_loop_write_hkcu(
                subkey,
                state.Version,
                state.ConsecutiveFailures,
                state.LastStartUtc.ToBinary(),
                state.LastCompleteUtc?.ToBinary() ?? 0L);
            return rc == 0;
        }
        catch (EntryPointNotFoundException) { _ioGuardsAbi = 0; return false; }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        { _available = false; return false; }
    }
}
