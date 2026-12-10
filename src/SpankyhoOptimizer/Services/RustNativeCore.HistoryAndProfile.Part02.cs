using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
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


}
