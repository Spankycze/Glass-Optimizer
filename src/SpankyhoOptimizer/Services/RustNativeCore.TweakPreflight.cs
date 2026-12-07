using System;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint TweakPreflightAbi = 0x000D8B00;

    internal const byte DriftStatusIncomplete = 0;
    internal const byte DriftStatusNoneChecked = 1;
    internal const byte DriftStatusVerifiedClean = 2;
    internal const byte DriftStatusDrifted = 3;

    [StructLayout(LayoutKind.Sequential)]
    internal struct TweakDriftNativeEval
    {
        public byte IsVerifiedClean;
        public byte StatusCode;
        public byte Reserved0;
        public byte Reserved1;
        public int UnverifiedTotal;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BgActivityRowKeyNative
    {
        public int OriginalIndex;
        public int ProcessCount;
        public int TotalStartupMatches;
        public int Preference;
        public double WorkingSetMb;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_tweak_preflight_find_batch_conflicts_utf8(
        [In] byte[] rowsUtf8,
        nuint rowsLen,
        [Out] byte[]? outBuf,
        nuint outCap);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_tweak_preflight_find_dependency_blocks_utf8(
        [In] byte[] rowsUtf8,
        nuint rowsLen,
        [Out] byte[]? outBuf,
        nuint outCap);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_drift_evaluate(
        int checkedCount,
        int driftedCount,
        int failedCount,
        int unavailableCount,
        out TweakDriftNativeEval eval);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_bg_needs_startup_scoring(byte includeDormant);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_bg_filter_active_indices(
        [In] BgActivityRowKeyNative[] rows,
        nuint count,
        [Out] int[] outIndices,
        nuint outCap);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_bg_startup_matches_token_utf16(
        [MarshalAs(UnmanagedType.LPWStr)] string? name,
        [MarshalAs(UnmanagedType.LPWStr)] string? command,
        [MarshalAs(UnmanagedType.LPWStr)] string? filePath,
        [MarshalAs(UnmanagedType.LPWStr)] string? publisher,
        [MarshalAs(UnmanagedType.LPWStr)] string token);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_bg_should_keep_preference_entry(
        [MarshalAs(UnmanagedType.LPWStr)] string entry,
        [MarshalAs(UnmanagedType.LPWStr)] string appKey);

    private static bool TryRunPreflightUtf8Export(
        string rowsText,
        Func<byte[], nuint, byte[]?, nuint, nint> exportCall,
        out string output)
    {
        output = string.Empty;
        if (rowsText is null || !IsAvailable || Version < TweakPreflightAbi)
            return false;
        try
        {
            byte[] inputBytes = Encoding.UTF8.GetBytes(rowsText);
            byte[] buffer = new byte[2048];
            nint written = exportCall(inputBytes, (nuint)inputBytes.Length, buffer, (nuint)buffer.Length);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 4 * 1024 * 1024)
                    return false;
                buffer = new byte[(int)required];
                written = exportCall(inputBytes, (nuint)inputBytes.Length, buffer, (nuint)buffer.Length);
            }
            if (written < 0) return false;
            output = written == 0 ? string.Empty : Encoding.UTF8.GetString(buffer, 0, (int)written);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryFindTweakBatchConflicts(string rowsTsv, out string conflictsTsv) =>
        TryRunPreflightUtf8Export(rowsTsv, spanky_tweak_preflight_find_batch_conflicts_utf8, out conflictsTsv);

    internal static bool TryFindTweakDependencyBlocks(string rowsTsv, out string blocksTsv) =>
        TryRunPreflightUtf8Export(rowsTsv, spanky_tweak_preflight_find_dependency_blocks_utf8, out blocksTsv);

    internal static bool TryEvaluateTweakDrift(
        int checkedCount,
        int driftedCount,
        int failedCount,
        int unavailableCount,
        out TweakDriftNativeEval eval)
    {
        eval = default;
        if (!IsAvailable || Version < TweakPreflightAbi)
            return false;
        try
        {
            return spanky_tweak_drift_evaluate(
                checkedCount, driftedCount, failedCount, unavailableCount, out eval) == 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryBgNeedsStartupScoring(bool includeDormant, out bool needsScoring)
    {
        needsScoring = !includeDormant;
        if (!IsAvailable || Version < TweakPreflightAbi)
            return false;
        try
        {
            int rc = spanky_bg_needs_startup_scoring((byte)(includeDormant ? 1 : 0));
            if (rc < 0) return false;
            needsScoring = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryBgFilterActiveIndices(
        BgActivityRowKeyNative[] rows,
        int[] outIndices,
        out int count)
    {
        count = 0;
        if (rows is null || outIndices is null || outIndices.Length < rows.Length ||
            !IsAvailable || Version < TweakPreflightAbi)
            return false;
        if (rows.Length == 0)
            return true;
        try
        {
            nint written = spanky_bg_filter_active_indices(
                rows, (nuint)rows.Length, outIndices, (nuint)outIndices.Length);
            if (written < 0 || written > outIndices.Length) return false;
            count = (int)written;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryBgStartupMatchesToken(
        string? name,
        string? command,
        string? filePath,
        string? publisher,
        string token,
        out bool matched)
    {
        matched = false;
        if (token is null || !IsAvailable || Version < TweakPreflightAbi)
            return false;
        try
        {
            int rc = spanky_bg_startup_matches_token_utf16(name, command, filePath, publisher, token);
            if (rc < 0) return false;
            matched = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryBgShouldKeepPreferenceEntry(string entry, string appKey, out bool keep)
    {
        keep = true;
        if (entry is null || appKey is null || !IsAvailable || Version < TweakPreflightAbi)
            return false;
        try
        {
            int rc = spanky_bg_should_keep_preference_entry(entry, appKey);
            if (rc < 0) return false;
            keep = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
