using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    // it; text whose control characters or case model the two engines could
    // read differently is no verdict and the managed rules decide, as before.
    // NUL is something a C string cannot carry, and text the reader cannot take
    // in whole all keep the managed rule.

    /// Every text a multi-argument guard is asked about has to reach the core
    /// whole, because a refusal there is a partial answer and a partial answer
    /// is no verdict; `null` the managed rule would have taken as its own input
    /// stays with the managed rule too.
    private static bool CanAskAbout(uint requiredVersion, params string?[] texts)
    {
        if (!IsAvailable || Version < requiredVersion) return false;
        foreach (string? text in texts)
        {
            if (text is null || text.Contains('\0')) return false;
        }
        return true;
    }

    /// A tier number rather than a yes/no, where `-1` is the absence of a
    /// verdict and the caller's enum values are the answer.
    private static bool ReadToolTier(
        uint requiredVersion, string? text, Func<string, int> ask, out int level)
    {
        level = -1;
        if (!IsAvailable || Version < requiredVersion || text is null || text.Contains('\0'))
            return false;
        try
        {
            int answer = ask(text);
            if (answer < 0) return false;
            level = answer;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// One Google Drive file identifier per row, in the order the page links
    /// them - the order the download loop tries them in.
    internal static bool TryReadGoogleDriveFileIds(string? html, out IReadOnlyList<string> ids)
    {
        ids = Array.Empty<string>();
        if (!IsAvailable || Version < ToolOutputVerdictAbi || html is null || html.Contains('\0'))
            return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_read_google_drive_file_ids_utf8(
                        html, buffer, capacity),
                    ref _googleDriveIdsHint, 4 * 1024 * 1024, out byte[] bytes))
                return false;
            string payload = Encoding.UTF8.GetString(bytes);
            if (payload.Length == 0) return true;
            if (!payload.EndsWith('\n')) return false;
            var rows = new List<string>();
            foreach (string row in payload.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                if (row.Contains('\t')) return false;
                rows.Add(row);
            }
            ids = rows;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryDetectCpuArchitecture(
        string? cpu, string? vendor, out string architecture)
    {
        architecture = string.Empty;
        if (!IsAvailable || Version < ToolOutputVerdictAbi ||
            cpu is null || vendor is null || cpu.Contains('\0') || vendor.Contains('\0'))
            return false;
        try
        {
            if (TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_read_cpu_architecture_utf8(
                        cpu, vendor, buffer, capacity),
                    ref _cpuArchitectureHint, 256, out byte[] bytes))
                architecture = Encoding.UTF8.GetString(bytes);
            return !string.IsNullOrEmpty(architecture);
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Codecs over text the caller already holds: the CLIXML message a redirected
    // PowerShell run leaves behind, the character class of a driver cache name,
    // and the direct executable a Run entry names. Each rule is a constant of
    // this application, so the native
    // answer is either exactly what the managed pattern would have said or no
    // answer at all - which is what an embedded NUL, a unit the two case models
    // could read differently, or a numeric entity body the managed parse trims or
    // signs keeps back. The caller then runs its own pattern, unchanged.
    private const uint MessageCodecAbi = 0x000D3700;

    // Three exports new to this batch, so they gate on their own ABI: an older
    // embedded DLL leaves every one of these three answers to the managed pattern.
    private const uint GpuCodecAbi = 0x000D7F00;

    private static int _powershellMessageHint = 4 * 1024;
    private static int _cacheNameHint = 64;
    private static int _startupExecutableHint = 512;

    internal static bool TryCleanPowerShellMessage(string? text, out string message)
        => ReadNativeCodec(text, spanky_clean_powershell_message_utf8,
            ref _powershellMessageHint, MessageCodecAbi, out message);

    internal static bool TryNormalizeNvidiaVersion(string? raw, out string version)
        => ReadNativeCodec(raw, spanky_normalize_nvidia_version_utf8,
            ref _cacheNameHint, GpuCodecAbi, out version);

    internal static bool TryCompareGpuVersions(System.Version candidate, System.Version installed, out bool newer)
    {
        newer = false;
        if (!IsAvailable || Version < GpuCodecAbi) return false;
        try
        {
            newer = spanky_gpu_version_newer(candidate.Major, candidate.Minor, candidate.Build, candidate.Revision,
                installed.Major, installed.Minor, installed.Build, installed.Revision) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryMakeAbsoluteGuru3d(string? href, out string url)
        => ReadNativeCodec(href, spanky_make_absolute_guru3d_utf8,
            ref _cacheNameHint, GpuCodecAbi, out url);

    internal static bool TrySanitizeReleaseSource(string? source, out string safeName)
        => ReadNativeCodec(source, spanky_sanitize_release_source_utf8,
            ref _cacheNameHint, MessageCodecAbi, out safeName);

    // An empty answer is "this entry names no direct executable", the same verdict
    // the managed scan returns as null; no answer at all is an entry too large or
    // too strange for the two engines to agree on.
    internal static bool TryReadStartupExecutable(string? command, out string executable)
        => ReadNativeCodec(command, spanky_read_startup_executable_utf8,
            ref _startupExecutableHint, MessageCodecAbi, out executable);

    private const uint TaskCommandAbi = 0x000D6C00;
    private static int _taskCommandHint = 512;

    internal static bool TryReadTaskCommand(string? file, out string command)
        => ReadNativeCodec(file, spanky_read_task_command_utf8,
            ref _taskCommandHint, TaskCommandAbi, out command);

    // Captures over tool output and over the argument strings this application
    // wrote itself. Each answers with the text the managed capture group would
    // have held, so `int.TryParse` stays with the caller: a run it rejects is
    // unknown on both sides. An empty answer is the verdict
    // "no such capture in this text", which is what the managed match returns
    // when it does not succeed; only a text the two engines could read
    // differently, or one too large for the export, gives no answer at all.
    private const uint ToolTextCaptureAbi = 0x000D3800;
    private const uint CaptureTrimNotify = 1;
    private const uint CaptureLastAccess = 2;

    private static int _toolCaptureHint = 32;
    private static int _acValueFieldsHint = 512;

    internal static bool TryReadTrimNotifyDigit(string? output, out string digit)
        => ReadNativeCodec(output, (text, buffer, capacity) =>
            spanky_read_tool_text_capture_utf8(text, CaptureTrimNotify, buffer, capacity),
            ref _toolCaptureHint, ToolTextCaptureAbi, out digit);

    internal static bool TryReadLastAccessDigits(string? output, out string digits)
        => ReadNativeCodec(output, (text, buffer, capacity) =>
            spanky_read_tool_text_capture_utf8(text, CaptureLastAccess, buffer, capacity),
            ref _toolCaptureHint, ToolTextCaptureAbi, out digits);

    internal static bool TryReadSetAcValueFields(
        string? args, out string subgroup, out string setting, out string value)
    {
        subgroup = setting = value = string.Empty;
        if (!ReadNativeCodec(args, spanky_read_set_ac_value_args_utf8,
                ref _acValueFieldsHint, ToolTextCaptureAbi, out string row))
            return false;
        if (row.Length == 0) return true;
        // A field is `\S+`, so neither tab nor newline can appear inside one and
        // the row of three is what it claims to be.
        string[] fields = row.TrimEnd('\n').Split('\t');
        if (fields.Length != 3) return false;
        subgroup = fields[0];
        setting = fields[1];
        value = fields[2];
        return true;
    }

    private static bool ReadNativeCodec(
        string? text, Func<string, nint, nuint, nint> ask,
        ref int hintBytes, uint requiredAbi, out string value)
    {
        value = string.Empty;
        if (!IsAvailable || Version < requiredAbi || text is null || text.Contains('\0'))
            return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => ask(text, buffer, capacity),
                    ref hintBytes, 4 * 1024 * 1024, out byte[] bytes))
                return false;
            value = Encoding.UTF8.GetString(bytes);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
