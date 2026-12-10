using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint SpicetifyAudioRulesAbi = 0x000D8E00;

    internal readonly record struct AudioJournalEntryRecord(string Path, bool Existed, int Value);

    internal const int SpicetifyMarketplaceReady = 0;
    internal const int SpicetifyMarketplaceErrCliMissing = 1;
    internal const int SpicetifyMarketplaceErrDirMissing = 2;
    internal const int SpicetifyMarketplaceErrManifestMissing = 3;
    internal const int SpicetifyMarketplaceErrIndexMissing = 4;
    internal const int SpicetifyMarketplaceErrCustomAppsMissing = 5;
    internal const int SpicetifyMarketplaceErrCustomAppsNoMarketplace = 6;

    internal const int AudioJournalOk = 0;
    internal const int AudioJournalErrOversized = 1;
    internal const int AudioJournalErrInvalidUtf8 = 2;
    internal const int AudioJournalErrInvalidJson = 3;
    internal const int AudioJournalErrInvalidCount = 4;
    internal const int AudioJournalErrEntryNotObject = 5;
    internal const int AudioJournalErrDuplicateOrUnexpectedField = 6;
    internal const int AudioJournalErrMissingOrInvalidField = 7;
    internal const int AudioJournalErrInconsistentMissingOriginal = 8;
    internal const int AudioJournalErrUnsafeOrDuplicateEndpoint = 9;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_spicetify_is_valid_github_commit(
        [MarshalAs(UnmanagedType.LPWStr)] string? sha);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_spicetify_is_valid_marketplace_installer(
        [In] byte[] script,
        nuint scriptLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_spicetify_classify_marketplace(
        byte spicetifyInstalled,
        byte dirExists,
        byte manifestExists,
        byte indexExists,
        [MarshalAs(UnmanagedType.LPWStr)] string? customAppsRaw);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_spicetify_parse_color_schemes_utf8(
        [In] byte[] iniUtf8,
        nuint iniLen,
        [Out] byte[]? outBuf,
        nuint outCap);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_spicetify_build_theme_config_args_utf8(
        [MarshalAs(UnmanagedType.LPWStr)] string theme,
        [MarshalAs(UnmanagedType.LPWStr)] string? scheme,
        [Out] byte[]? outBuf,
        nuint outCap);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_spicetify_build_marketplace_wrapper_utf8(
        [MarshalAs(UnmanagedType.LPWStr)] string? exeDir,
        [MarshalAs(UnmanagedType.LPWStr)] string sourcePath,
        [Out] byte[]? outBuf,
        nuint outCap);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_audio_is_trusted_endpoint_path(
        [MarshalAs(UnmanagedType.LPWStr)] string? path);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_audio_parse_journal_utf8(
        [In] byte[] input,
        nuint inputLen,
        byte allowUtf8Bom,
        [Out] byte[]? outBuf,
        nuint outCap,
        out int outStatus);

    internal static bool TrySpicetifyIsValidGitHubCommit(string? sha, out bool isValid)
    {
        isValid = false;
        if (!IsAvailable || Version < SpicetifyAudioRulesAbi)
            return false;
        try
        {
            int result = spanky_spicetify_is_valid_github_commit(sha);
            if (result is not (0 or 1))
                return false;
            isValid = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySpicetifyIsValidMarketplaceInstaller(byte[] script, out bool isValid)
    {
        isValid = false;
        if (script is null || !IsAvailable || Version < SpicetifyAudioRulesAbi)
            return false;
        try
        {
            int result = spanky_spicetify_is_valid_marketplace_installer(script, (nuint)script.Length);
            if (result is not (0 or 1))
                return false;
            isValid = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySpicetifyClassifyMarketplace(
        bool spicetifyInstalled,
        bool dirExists,
        bool manifestExists,
        bool indexExists,
        string? customAppsRaw,
        out int statusCode)
    {
        statusCode = -1;
        if (!IsAvailable || Version < SpicetifyAudioRulesAbi)
            return false;
        try
        {
            int result = spanky_spicetify_classify_marketplace(
                (byte)(spicetifyInstalled ? 1 : 0),
                (byte)(dirExists ? 1 : 0),
                (byte)(manifestExists ? 1 : 0),
                (byte)(indexExists ? 1 : 0),
                customAppsRaw);
            if (result is < SpicetifyMarketplaceReady or > SpicetifyMarketplaceErrCustomAppsNoMarketplace)
                return false;
            statusCode = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }


}
