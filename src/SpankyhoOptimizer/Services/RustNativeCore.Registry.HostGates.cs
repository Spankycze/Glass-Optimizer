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
    private const uint PrivilegedArgumentGuardsAbi = 0x000D4100;

    internal static bool TryReadDeviceInstanceIdIsBusEnumeration(string? instanceId, out bool isBus)
        => ReadToolVerdict(
            PrivilegedArgumentGuardsAbi, instanceId,
            spanky_device_instance_id_is_bus_enumeration, out isBus);

    internal static bool TryReadGithubAssetManifestIsVerifiable(
        string? algorithm, string? signature, string? digest, out bool verifiable)
    {
        verifiable = false;
        if (!CanAskAbout(PrivilegedArgumentGuardsAbi, algorithm, signature, digest)) return false;
        try
        {
            int verdict = spanky_github_asset_manifest_is_verifiable(
                algorithm!, signature!, digest!);
            if (verdict < 0) return false;
            verifiable = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadLauncherStartupMatch(
        string? launcher, string? processNames, string? entryName, string? command,
        out bool matches)
    {
        matches = false;
        if (!CanAskAbout(PrivilegedArgumentGuardsAbi, launcher, processNames, entryName, command))
            return false;
        try
        {
            int verdict = spanky_launcher_startup_matches(
                launcher!, processNames!, entryName!, command!);
            if (verdict < 0) return false;
            matches = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadGpuSupportsExostenza(string? vendor, string? name, out bool supported)
    {
        supported = false;
        if (!CanAskAbout(PrivilegedArgumentGuardsAbi, vendor, name)) return false;
        try
        {
            int verdict = spanky_gpu_supports_exostenza(vendor!, name!);
            if (verdict < 0) return false;
            supported = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Three answers the power plan guard needs before it touches anything:
    // which registered Task Scheduler action is its own (the gate that lets a
    // task be replaced or deleted at all), which line of its own status log
    // proves a completed run, and whether a BCD value it was asked to delete is
    // still in the read-back. The host path, the flag text and the create
    // arguments stay managed - they are product, not a decision.
    private const uint PowerGuardGatesAbi = 0x000D4200;

    // The arity and types are unchanged from the CMD-era gate, so this keeps the
    // existing ABI bracket; only the meaning of the last two texts moved from
    // "system cmd.exe" plus "guard script" to "installed host" plus "mode flag".
    internal static bool TryReadGuardExecOwnership(
        string? command, string? trustedHost, string? arguments, string? flag,
        out bool owned, out string? guid)
    {
        owned = false;
        guid = null;
        if (!CanAskAbout(PowerGuardGatesAbi, command, trustedHost, arguments, flag)) return false;
        char[] buffer = new char[37];
        try
        {
            int verdict = spanky_guard_exec_owned_guid_utf16(
                command!, trustedHost!, arguments!, flag!, buffer, (uint)buffer.Length);
            if (verdict < 0) return false;
            if (verdict == 0) return true;
            owned = true;
            guid = new string(buffer, 0, 36);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // A new operation, so a new bracket: the retired proof is a different
    // structural rule (a shell switch run and a quoted script), not a new meaning
    // of the four texts the host proof already reads.
    private const uint GuardLegacyCmdAbi = 0x000D8300;

    // Answers whether a registered task is the guard as earlier releases created
    // it. This is the migration gate: without it the retired tasks on every
    // upgraded machine stay unreplaceable, because replacing and deleting both
    // require proof that the task is ours.
    internal static bool TryReadLegacyGuardExecOwnership(
        string? command, string? trustedCmd, string? arguments, string? legacyScript,
        out bool owned, out string? guid)
    {
        owned = false;
        guid = null;
        if (!CanAskAbout(GuardLegacyCmdAbi, command, trustedCmd, arguments, legacyScript))
            return false;
        char[] buffer = new char[37];
        try
        {
            int verdict = spanky_guard_legacy_cmd_owned_guid_utf16(
                command!, trustedCmd!, arguments!, legacyScript!, buffer, (uint)buffer.Length);
            if (verdict < 0) return false;
            if (verdict == 0) return true;
            owned = true;
            guid = new string(buffer, 0, 36);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadGuardStatusLineIsSuccessful(
        string? line, string? expectedGuid, bool complete, out bool successful)
    {
        successful = false;
        if (!CanAskAbout(PowerGuardGatesAbi, line, expectedGuid)) return false;
        try
        {
            int verdict = spanky_guard_status_line_is_successful(line!, expectedGuid!, complete ? 1 : 0);
            if (verdict < 0) return false;
            successful = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadBcdSettingLinePresent(
        string? output, string? name, out bool present)
    {
        present = false;
        if (!CanAskAbout(PowerGuardGatesAbi, output, name)) return false;
        try
        {
            int verdict = spanky_bcd_setting_line_present(output!, name!);
            if (verdict < 0) return false;
            present = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
