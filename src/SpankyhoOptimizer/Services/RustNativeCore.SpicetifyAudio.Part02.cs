using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    internal static bool TrySpicetifyParseColorSchemes(byte[] iniUtf8, out string[] schemes)
    {
        schemes = Array.Empty<string>();
        if (iniUtf8 is null || !IsAvailable || Version < SpicetifyAudioRulesAbi)
            return false;
        try
        {
            byte[] buffer = new byte[1024];
            nint written = spanky_spicetify_parse_color_schemes_utf8(
                iniUtf8, (nuint)iniUtf8.Length, buffer, (nuint)buffer.Length);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 4 * 1024 * 1024)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_spicetify_parse_color_schemes_utf8(
                    iniUtf8, (nuint)iniUtf8.Length, buffer, (nuint)buffer.Length);
            }
            if (written < 0)
                return false;
            if (written == 0)
            {
                schemes = Array.Empty<string>();
                return true;
            }
            string formatted = Encoding.UTF8.GetString(buffer, 0, (int)written);
            schemes = formatted.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySpicetifyBuildThemeConfigArgs(string theme, string? scheme, out string args)
    {
        args = string.Empty;
        if (theme is null || !IsAvailable || Version < SpicetifyAudioRulesAbi)
            return false;
        try
        {
            byte[] buffer = new byte[512];
            nint written = spanky_spicetify_build_theme_config_args_utf8(
                theme, scheme, buffer, (nuint)buffer.Length);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 64 * 1024)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_spicetify_build_theme_config_args_utf8(
                    theme, scheme, buffer, (nuint)buffer.Length);
            }
            if (written < 0)
                return false;
            args = Encoding.UTF8.GetString(buffer, 0, (int)written);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySpicetifyBuildMarketplaceWrapper(
        string? exeDir,
        string sourcePath,
        out string wrapper)
    {
        wrapper = string.Empty;
        if (sourcePath is null || !IsAvailable || Version < SpicetifyAudioRulesAbi)
            return false;
        try
        {
            byte[] buffer = new byte[1024];
            nint written = spanky_spicetify_build_marketplace_wrapper_utf8(
                exeDir, sourcePath, buffer, (nuint)buffer.Length);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 64 * 1024)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_spicetify_build_marketplace_wrapper_utf8(
                    exeDir, sourcePath, buffer, (nuint)buffer.Length);
            }
            if (written < 0)
                return false;
            wrapper = Encoding.UTF8.GetString(buffer, 0, (int)written);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAudioIsTrustedEndpointPath(string? path, out bool isTrusted)
    {
        isTrusted = false;
        if (!IsAvailable || Version < SpicetifyAudioRulesAbi)
            return false;
        try
        {
            int result = spanky_audio_is_trusted_endpoint_path(path);
            if (result is not (0 or 1))
                return false;
            isTrusted = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAudioParseJournalBytes(
        byte[] input,
        bool allowUtf8Bom,
        out AudioJournalEntryRecord[]? entries,
        out int statusCode)
    {
        entries = null;
        statusCode = -1;
        if (input is null || !IsAvailable || Version < SpicetifyAudioRulesAbi)
            return false;
        try
        {
            byte bomFlag = (byte)(allowUtf8Bom ? 1 : 0);
            byte[] buffer = new byte[4096];
            nint written = spanky_audio_parse_journal_utf8(
                input, (nuint)input.Length, bomFlag, buffer, (nuint)buffer.Length, out int status);
            if (written < -1)
            {
                long required = -(long)written;
                if (required <= 0 || required > 2 * 1024 * 1024)
                    return false;
                buffer = new byte[(int)required];
                written = spanky_audio_parse_journal_utf8(
                    input, (nuint)input.Length, bomFlag, buffer, (nuint)buffer.Length, out status);
            }
            if (written < 0 || status < AudioJournalOk || status > AudioJournalErrUnsafeOrDuplicateEndpoint)
                return false;

            statusCode = status;
            if (status != AudioJournalOk)
                return true;

            string formatted = written == 0 ? string.Empty : Encoding.UTF8.GetString(buffer, 0, (int)written);
            string[] lines = formatted.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var parsed = new List<AudioJournalEntryRecord>(lines.Length);
            foreach (string line in lines)
            {
                string[] cols = line.Split('\t');
                if (cols.Length != 3 ||
                    cols[1] is not ("0" or "1") ||
                    !int.TryParse(cols[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                    return false;
                parsed.Add(new AudioJournalEntryRecord(cols[0], cols[1] == "1", value));
            }
            entries = parsed.ToArray();
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
