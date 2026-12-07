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

    internal static bool TryOrderTweakHistoryBatchesDesc(
        IReadOnlyList<TweakBatchRecord> all,
        int maxBatches,
        Span<int> outIndices,
        out int writtenCount)
    {
        writtenCount = 0;
        if (all is null || !IsAvailable || Version < HistoryAndProfileAbi) return false;
        int cap = Math.Max(1, maxBatches);
        int take = Math.Min(all.Count, cap);
        if (take == 0) return true;
        if (outIndices.Length < take) return false;
        try
        {
            Span<TweakBatchSortKeyNative> keys = take <= 128
                ? stackalloc TweakBatchSortKeyNative[take]
                : new TweakBatchSortKeyNative[take];
            for (int i = 0; i < take; i++)
            {
                keys[i] = new TweakBatchSortKeyNative
                {
                    OriginalIndex = i,
                    Reserved = 0,
                    UtcTicks = all[i].Time.UtcTicks
                };
            }
            nint rc = spanky_tweak_history_order_batches_desc(
                ref MemoryMarshal.GetReference(keys),
                (nuint)take,
                cap,
                ref MemoryMarshal.GetReference(outIndices),
                (nuint)outIndices.Length);
            if (rc < 0 || rc > outIndices.Length) return false;
            writtenCount = (int)rc;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryCanReuseTweakHistoryOverviewCache(
        in OverviewCacheProbeNative probe,
        out bool reusable)
    {
        reusable = false;
        if (!IsAvailable || Version < HistoryAndProfileAbi) return false;
        try
        {
            int rc = spanky_tweak_history_can_reuse_overview_cache(in probe);
            if (rc < 0) return false;
            reusable = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // --- UserFeatureProfileService bridges ---

    internal static bool TryHasVerifiableProfileIdentity(
        FileMetadataStamp stamp,
        out bool verifiable)
    {
        verifiable = false;
        if (!IsAvailable || Version < HistoryAndProfileAbi) return false;
        try
        {
            ProfileMetadataStampNative native = ToNativeStamp(stamp);
            int rc = spanky_user_profile_has_verifiable_identity(in native);
            if (rc < 0) return false;
            verifiable = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryHasVerifiedProfileEditSnapshot(
        bool profileIsUntrusted,
        FileMetadataStamp before,
        FileMetadataStamp after,
        bool previouslySaved,
        out bool verified)
    {
        verified = false;
        if (!IsAvailable || Version < HistoryAndProfileAbi) return false;
        try
        {
            ProfileMetadataStampNative b = ToNativeStamp(before);
            ProfileMetadataStampNative a = ToNativeStamp(after);
            int rc = spanky_user_profile_has_verified_edit_snapshot(
                (byte)(profileIsUntrusted ? 1 : 0),
                in b,
                in a,
                (byte)(previouslySaved ? 1 : 0));
            if (rc < 0) return false;
            verified = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryCanReuseUserProfileCache(
        bool hasCached,
        bool cachedIsUntrusted,
        FileMetadataStamp observed,
        FileMetadataStamp saved,
        bool stableInvalid,
        out bool reusable)
    {
        reusable = false;
        if (!IsAvailable || Version < HistoryAndProfileAbi) return false;
        try
        {
            ProfileMetadataStampNative obs = ToNativeStamp(observed);
            ProfileMetadataStampNative sav = ToNativeStamp(saved);
            int rc = spanky_user_profile_can_reuse_cache(
                (byte)(hasCached ? 1 : 0),
                (byte)(cachedIsUntrusted ? 1 : 0),
                in obs,
                in sav,
                (byte)(stableInvalid ? 1 : 0));
            if (rc < 0) return false;
            reusable = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryIsProfileByteSizeAllowed(long byteLen, out bool allowed)
    {
        allowed = false;
        if (!IsAvailable || Version < HistoryAndProfileAbi) return false;
        try
        {
            int rc = spanky_user_profile_byte_size_allowed(byteLen);
            if (rc < 0) return false;
            allowed = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryValidateRawProfileUtf8(
        ReadOnlySpan<byte> rawBytes,
        out int statusCode,
        out int bomOffset)
    {
        statusCode = -1;
        bomOffset = 0;
        if (!IsAvailable || Version < HistoryAndProfileAbi) return false;
        try
        {
            byte dummy = 0;
            ref byte dataRef = ref (rawBytes.IsEmpty
                ? ref dummy
                : ref MemoryMarshal.GetReference(rawBytes));
            int rc = spanky_user_profile_validate_raw_utf8(
                ref dataRef,
                (nuint)rawBytes.Length,
                out nuint bom);
            if (rc < 0) return false;
            statusCode = rc;
            bomOffset = (int)bom;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryValidateUserProfileKey(string? key, out bool valid)
    {
        valid = false;
        if (!IsAvailable || Version < HistoryAndProfileAbi) return false;
        try
        {
            int rc = spanky_user_profile_validate_key_utf16(key);
            if (rc < 0) return false;
            valid = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryUserProfileKeeps(
        bool isUntrusted,
        string[]? keepFeatures,
        string? key,
        out bool keeps)
    {
        keeps = false;
        if (!IsAvailable || Version < HistoryAndProfileAbi) return false;
        if (isUntrusted || keepFeatures is null || keepFeatures.Length == 0 || key is null)
        {
            keeps = false;
            return true;
        }
        try
        {
            int count = keepFeatures.Length;
            int totalChars = 0;
            for (int i = 0; i < count; i++)
            {
                string? item = keepFeatures[i];
                if (item is null) return false;
                totalChars += item.Length;
            }

            Span<ushort> buf = totalChars <= 512 ? stackalloc ushort[Math.Max(1, totalChars)] : new ushort[totalChars];
            Span<int> offsets = count <= 64 ? stackalloc int[count] : new int[count];
            Span<int> lengths = count <= 64 ? stackalloc int[count] : new int[count];

            int cursor = 0;
            for (int i = 0; i < count; i++)
            {
                string item = keepFeatures[i];
                offsets[i] = cursor;
                lengths[i] = item.Length;
                if (item.Length > 0)
                {
                    MemoryMarshal.Cast<char, ushort>(item.AsSpan()).CopyTo(buf.Slice(cursor, item.Length));
                    cursor += item.Length;
                }
            }

            ushort emptyKey = 0;
            ReadOnlySpan<ushort> keySpan = MemoryMarshal.Cast<char, ushort>(key.AsSpan());
            ref ushort keyRef = ref (keySpan.IsEmpty ? ref emptyKey : ref MemoryMarshal.GetReference(keySpan));

            int rc = spanky_user_profile_keeps_key(
                0,
                ref MemoryMarshal.GetReference(buf),
                (nuint)totalChars,
                ref MemoryMarshal.GetReference(offsets),
                ref MemoryMarshal.GetReference(lengths),
                (nuint)count,
                ref keyRef,
                (nuint)keySpan.Length);
            if (rc < 0) return false;
            keeps = rc == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryCanonicalizeUserProfileKeys(
        string[] input,
        out string[] canonical,
        out bool hasInvalidKey)
    {
        canonical = Array.Empty<string>();
        hasInvalidKey = false;
        if (input is null || !IsAvailable || Version < HistoryAndProfileAbi) return false;
        if (input.Length == 0) return true;
        try
        {
            int count = input.Length;
            int totalChars = 0;
            for (int i = 0; i < count; i++)
            {
                string? item = input[i];
                if (item is null)
                {
                    hasInvalidKey = true;
                    return true;
                }
                totalChars += item.Length;
            }

            Span<ushort> buf = totalChars <= 512 ? stackalloc ushort[Math.Max(1, totalChars)] : new ushort[totalChars];
            Span<int> offsets = count <= 64 ? stackalloc int[count] : new int[count];
            Span<int> lengths = count <= 64 ? stackalloc int[count] : new int[count];
            Span<int> outIndices = count <= 64 ? stackalloc int[count] : new int[count];

            int cursor = 0;
            for (int i = 0; i < count; i++)
            {
                string item = input[i];
                offsets[i] = cursor;
                lengths[i] = item.Length;
                if (item.Length > 0)
                {
                    MemoryMarshal.Cast<char, ushort>(item.AsSpan()).CopyTo(buf.Slice(cursor, item.Length));
                    cursor += item.Length;
                }
            }

            nint rc = spanky_user_profile_canonicalize_keys(
                ref MemoryMarshal.GetReference(buf),
                (nuint)totalChars,
                ref MemoryMarshal.GetReference(offsets),
                ref MemoryMarshal.GetReference(lengths),
                (nuint)count,
                ref MemoryMarshal.GetReference(outIndices),
                (nuint)outIndices.Length);

            if (rc == ProfileCanonInvalidKey)
            {
                hasInvalidKey = true;
                return true;
            }
            if (rc < 0 || rc > count)
                return false;

            int kept = (int)rc;
            var result = new string[kept];
            for (int i = 0; i < kept; i++)
                result[i] = input[outIndices[i]];
            canonical = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryClassifyProfileReadFailure(
        int failureKind,
        out bool useDefaults,
        out bool isUntrusted,
        out bool stableInvalid)
    {
        useDefaults = false;
        isUntrusted = true;
        stableInvalid = false;
        if (!IsAvailable || Version < HistoryAndProfileAbi) return false;
        try
        {
            if (spanky_user_profile_classify_read_failure(
                failureKind,
                out byte u,
                out byte t,
                out byte s) != 1)
                return false;
            useDefaults = u != 0;
            isUntrusted = t != 0;
            stableInvalid = s != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
