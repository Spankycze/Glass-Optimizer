using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint HistoryAndProfileAbi = 0x000D8D00;

    internal const int ProfileRawOk = 0;
    internal const int ProfileRawTooLarge = 1;
    internal const int ProfileRawInvalidUtf8 = 2;

    internal const int ProfileFailureNotFound = 0;
    internal const int ProfileFailureJson = 1;
    internal const int ProfileFailureInvalidData = 2;
    internal const int ProfileFailureInvalidUtf8 = 3;
    internal const int ProfileFailureTransientIo = 4;

    private const nint ProfileCanonFallback = -1;
    private const nint ProfileCanonInvalidKey = -2;

    [StructLayout(LayoutKind.Sequential)]
    internal struct TweakBatchSortKeyNative
    {
        public int OriginalIndex;
        public int Reserved;
        public long UtcTicks;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct TweakBatchRestoreSummaryNative
    {
        public int ItemCount;
        public int RestoredCount;
        public int FailedCount;
        public byte CompletelyRestored;
        public byte Reserved0;
        public byte Reserved1;
        public byte Reserved2;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct OverviewCacheProbeNative
    {
        public long ObservedWriteUtcTicks;
        public long CachedOverviewWriteUtcTicks;
        public long CachedListWriteUtcTicks;
        public int RequestedMaxRecent;
        public int CachedMaxRecent;
        public int RequestedMaxBatches;
        public int CachedMaxBatches;
        public byte HasOverviewCache;
        public byte HasListCache;
        public byte Reserved0;
        public byte Reserved1;
        public byte Reserved2;
        public byte Reserved3;
        public byte Reserved4;
        public byte Reserved5;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ProfileMetadataStampNative
    {
        public long LastWriteUtcTicks;
        public long Length;
        public long CreationUtcTicks;
        public ulong FileIdentity;
        public byte Exists;
        public byte Reserved0;
        public byte Reserved1;
        public byte Reserved2;
        public byte Reserved3;
        public byte Reserved4;
        public byte Reserved5;
        public byte Reserved6;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_history_clamp_limit(int requested);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_history_retention_keep_count(
        int totalCount,
        int maxBatches);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_tweak_history_is_synthetic_item(
        [MarshalAs(UnmanagedType.LPWStr)] string section,
        [MarshalAs(UnmanagedType.LPWStr)] string id);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_history_effective_state(
        byte batchRestored,
        byte itemRestored,
        byte previous,
        byte applied);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_history_summarize_restore(
        ref byte verifiedFlags,
        nuint count,
        out TweakBatchRestoreSummaryNative outSummary);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_tweak_history_order_batches_desc(
        ref TweakBatchSortKeyNative keys,
        nuint count,
        int maxBatches,
        ref int outIndices,
        nuint outCap);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tweak_history_can_reuse_overview_cache(
        in OverviewCacheProbeNative probe);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_user_profile_has_verifiable_identity(
        in ProfileMetadataStampNative stamp);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_user_profile_has_verified_edit_snapshot(
        byte profileIsUntrusted,
        in ProfileMetadataStampNative before,
        in ProfileMetadataStampNative after,
        byte previouslySaved);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_user_profile_can_reuse_cache(
        byte hasCached,
        byte cachedIsUntrusted,
        in ProfileMetadataStampNative observed,
        in ProfileMetadataStampNative saved,
        byte stableInvalid);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_user_profile_byte_size_allowed(long byteLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_user_profile_validate_raw_utf8(
        ref byte bytes,
        nuint len,
        out nuint outBomOffset);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_user_profile_validate_key_utf16(
        [MarshalAs(UnmanagedType.LPWStr)] string? key);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_user_profile_keeps_key(
        byte isUntrusted,
        ref ushort featuresBuf,
        nuint featuresBufLen,
        ref int offsets,
        ref int lengths,
        nuint count,
        ref ushort key,
        nuint keyLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_user_profile_canonicalize_keys(
        ref ushort buf,
        nuint bufLen,
        ref int offsets,
        ref int lengths,
        nuint count,
        ref int outIndices,
        nuint outCap);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_user_profile_classify_read_failure(
        int failureKind,
        out byte outUseDefaults,
        out byte outIsUntrusted,
        out byte outStableInvalid);

    private static ProfileMetadataStampNative ToNativeStamp(FileMetadataStamp stamp) => new()
    {
        LastWriteUtcTicks = stamp.LastWriteUtc.Ticks,
        Length = stamp.Length,
        CreationUtcTicks = stamp.CreationUtc.Ticks,
        FileIdentity = stamp.FileIdentity,
        Exists = (byte)(stamp.Exists ? 1 : 0)
    };

    // --- TweakBatchHistoryService bridges ---

    internal static bool TryClampTweakHistoryLimit(int requested, out int clamped)
    {
        clamped = 1;
        if (!IsAvailable || Version < HistoryAndProfileAbi) return false;
        try
        {
            clamped = spanky_tweak_history_clamp_limit(requested);
            return clamped >= 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryGetTweakHistoryRetentionKeepCount(
        int totalCount,
        int maxBatches,
        out int keepCount)
    {
        keepCount = totalCount;
        if (!IsAvailable || Version < HistoryAndProfileAbi) return false;
        try
        {
            int rc = spanky_tweak_history_retention_keep_count(totalCount, maxBatches);
            if (rc < 0) return false;
            keepCount = rc;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryIsSyntheticTweakHistoryItem(
        string section,
        string id,
        out bool synthetic)
    {
        synthetic = false;
        if (section is null || id is null || !IsAvailable || Version < HistoryAndProfileAbi)
            return false;
        try
        {
            int rc = spanky_tweak_history_is_synthetic_item(section, id);
            if (rc < 0) return false;
            synthetic = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryGetTweakHistoryEffectiveState(
        bool batchRestored,
        bool itemRestored,
        bool previous,
        bool applied,
        out bool effective)
    {
        effective = false;
        if (!IsAvailable || Version < HistoryAndProfileAbi) return false;
        try
        {
            int rc = spanky_tweak_history_effective_state(
                (byte)(batchRestored ? 1 : 0),
                (byte)(itemRestored ? 1 : 0),
                (byte)(previous ? 1 : 0),
                (byte)(applied ? 1 : 0));
            if (rc < 0) return false;
            effective = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySummarizeTweakBatchRestore(
        IReadOnlyList<bool> verified,
        out TweakBatchRestoreSummaryNative summary)
    {
        summary = default;
        if (verified is null || !IsAvailable || Version < HistoryAndProfileAbi) return false;
        try
        {
            int count = verified.Count;
            if (count == 0)
            {
                byte dummy = 0;
                return spanky_tweak_history_summarize_restore(ref dummy, 0, out summary) == 1;
            }
            Span<byte> flags = count <= 128 ? stackalloc byte[count] : new byte[count];
            for (int i = 0; i < count; i++)
                flags[i] = (byte)(verified[i] ? 1 : 0);
            return spanky_tweak_history_summarize_restore(
                ref MemoryMarshal.GetReference(flags),
                (nuint)count,
                out summary) == 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }


    // --- UserFeatureProfileService bridges ---


}
