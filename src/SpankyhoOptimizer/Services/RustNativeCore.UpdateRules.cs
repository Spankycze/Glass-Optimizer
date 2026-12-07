using System;
using System.Runtime.InteropServices;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint UpdateRulesAbi = 0x000D9300;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_update_is_newer_version(
        string remotePtr,
        int remoteLen,
        string installedPtr,
        int installedLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_update_has_official_github_binding(
        string urlPtr,
        int urlLen,
        string sigPtr,
        int sigLen,
        string versionPtr,
        int versionLen,
        string installerNamePtr,
        int installerNameLen);

    internal static bool TryUpdateIsNewerVersion(
        string? remoteVersion,
        string? installedVersion,
        out bool isNewer)
    {
        isNewer = false;
        if (!IsAvailable || Version < UpdateRulesAbi)
            return false;
        if (remoteVersion is null || installedVersion is null)
        {
            isNewer = false;
            return true;
        }
        try
        {
            int verdict = spanky_update_is_newer_version(
                remoteVersion,
                remoteVersion.Length,
                installedVersion,
                installedVersion.Length);
            if (verdict < 0)
                return false;
            isNewer = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    internal static bool TryUpdateHasOfficialGithubBinding(
        string? url,
        string? signature,
        string? version,
        string? installerName,
        out bool isOfficial)
    {
        isOfficial = false;
        if (!IsAvailable || Version < UpdateRulesAbi)
            return false;
        if (url is null || signature is null || version is null || installerName is null)
        {
            isOfficial = false;
            return true;
        }
        try
        {
            int verdict = spanky_update_has_official_github_binding(
                url,
                url.Length,
                signature,
                signature.Length,
                version,
                version.Length,
                installerName,
                installerName.Length);
            if (verdict < 0)
                return false;
            isOfficial = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }
}
