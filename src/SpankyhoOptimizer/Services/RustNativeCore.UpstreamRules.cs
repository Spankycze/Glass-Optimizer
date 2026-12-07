using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint UpstreamRulesAbi = 0x000D9100;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_upstream_is_valid_commit_sha(string ptr, int len);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_upstream_is_zip_entry_path_safe(string ptr, int len);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_upstream_should_probe(
        byte force,
        byte enabled,
        byte hasSnapshot,
        byte hasChecked,
        long checkedUtcTicks,
        long nowUtcTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_upstream_is_current_managed_install(
        string installedPtr,
        int installedLen,
        string remotePtr,
        int remoteLen,
        byte healthy);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_upstream_has_new_commit(
        string localPtr,
        int localLen,
        string remotePtr,
        int remoteLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_upstream_is_auto_update_due(
        byte enabled,
        byte updateAvailable,
        long lastAttemptTicks,
        long nowTicks);

    internal static bool TryUpstreamIsValidCommitSha(string? sha, out bool isValid)
    {
        isValid = false;
        if (!IsAvailable || Version < UpstreamRulesAbi)
            return false;
        if (sha is null)
        {
            isValid = false;
            return true;
        }
        try
        {
            int verdict = spanky_upstream_is_valid_commit_sha(sha, sha.Length);
            if (verdict < 0)
                return false;
            isValid = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    internal static bool TryUpstreamIsZipEntryPathSafe(string? fullName, out bool isSafe)
    {
        isSafe = false;
        if (!IsAvailable || Version < UpstreamRulesAbi || fullName is null)
            return false;
        try
        {
            int verdict = spanky_upstream_is_zip_entry_path_safe(fullName, fullName.Length);
            if (verdict < 0)
                return false;
            isSafe = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    internal static bool TryUpstreamShouldProbe(
        bool force,
        bool enabled,
        bool hasSnapshot,
        DateTime? checkedUtc,
        DateTime nowUtc,
        out bool shouldProbe)
    {
        shouldProbe = false;
        if (!IsAvailable || Version < UpstreamRulesAbi)
            return false;
        try
        {
            int verdict = spanky_upstream_should_probe(
                force ? (byte)1 : (byte)0,
                enabled ? (byte)1 : (byte)0,
                hasSnapshot ? (byte)1 : (byte)0,
                checkedUtc.HasValue ? (byte)1 : (byte)0,
                checkedUtc?.Ticks ?? 0L,
                nowUtc.Ticks);
            if (verdict < 0)
                return false;
            shouldProbe = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    internal static bool TryUpstreamIsCurrentManagedInstall(
        string? installedCommit,
        string? remoteCommit,
        bool healthy,
        out bool isCurrent)
    {
        isCurrent = false;
        if (!IsAvailable || Version < UpstreamRulesAbi)
            return false;
        if (!healthy || installedCommit is null || remoteCommit is null)
        {
            isCurrent = false;
            return true;
        }
        try
        {
            int verdict = spanky_upstream_is_current_managed_install(
                installedCommit,
                installedCommit.Length,
                remoteCommit,
                remoteCommit.Length,
                healthy ? (byte)1 : (byte)0);
            if (verdict < 0)
                return false;
            isCurrent = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    internal static bool TryUpstreamHasNewCommit(
        string? localCommit,
        string? remoteCommit,
        out bool hasNew)
    {
        hasNew = false;
        if (!IsAvailable || Version < UpstreamRulesAbi)
            return false;
        if (localCommit is null || remoteCommit is null)
        {
            hasNew = false;
            return true;
        }
        try
        {
            int verdict = spanky_upstream_has_new_commit(
                localCommit,
                localCommit.Length,
                remoteCommit,
                remoteCommit.Length);
            if (verdict < 0)
                return false;
            hasNew = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    internal static bool TryUpstreamIsAutoUpdateDue(
        bool enabled,
        bool updateAvailable,
        DateTime lastAttemptUtc,
        DateTime nowUtc,
        out bool isDue)
    {
        isDue = false;
        if (!IsAvailable || Version < UpstreamRulesAbi)
            return false;
        try
        {
            int verdict = spanky_upstream_is_auto_update_due(
                enabled ? (byte)1 : (byte)0,
                updateAvailable ? (byte)1 : (byte)0,
                lastAttemptUtc.Ticks,
                nowUtc.Ticks);
            if (verdict < 0)
                return false;
            isDue = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }
}
