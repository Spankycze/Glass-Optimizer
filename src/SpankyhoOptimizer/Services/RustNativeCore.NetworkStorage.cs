// Network adapter, DNS, firewall and storage helpers.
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
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_get_directory_usage_utf8(
        string root, nint cancel, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_set_ntfs_compression(
        string root, int compress, nint cancel, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_sweep_temp_files_utf8(
        string root, int delete, long minAgeTicks, long maxVisited, long maxDirectories,
        nint cancel, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_flush_dns_cache();
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_try_dns_udp_query(
        string address, ushort port, [In] byte[] request, nuint requestLength,
        uint timeoutMs, [Out] byte[] response, nuint responseCapacity,
        out nuint responseLength, out ulong elapsedUs);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_get_tcp_global_state(out int rss, out int autoTuning, out int ecn);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_get_firewall_state(out int activeProfiles, out uint enabledMask);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_set_firewall_all_profiles(int enabled);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_fixed_volume_snapshot_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_fixed_volume_metadata_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_network_adapter_snapshot_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_get_nic_link_settings_utf8(string adapterName, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_get_nic_media_connect_state(string adapterName);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_get_nic_advanced_properties_utf8(string adapterName, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_read_nvml_temperature(out uint celsius);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_mtu_adapter_snapshot_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_get_interface_mtus(uint interfaceIndex, ushort family, out uint mtu);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_ipv4_df_echo(uint destinationAddress, ushort payloadBytes, uint timeoutMs);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_try_icmp_echo(string target, uint timeoutMs, out uint roundTripMs);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_set_interface_mtu(uint interfaceIndex, ushort family, uint mtu);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_parse_dns_upstream_utf8(
        nint buffer, nuint capacity, nint source, nuint sourceLength);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_git_commit_is_canonical(string commit);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_temp_cache_directory_is_protected(string name);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_ntfs_trim_state(out int enabled);
    internal static bool TrySampleFreshTemperature(long nowTicks, long updatedTicks,
        bool temperaturePresent, double temperature, out double value)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_sample_temperature(nowTicks, updatedTicks,
            (byte)(temperaturePresent ? 1 : 0), temperature, out value)) == 1;
    }
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_target_temperature_rpm(
        int currentRpm, double temperature, int targetC, double trendPerTick);
    internal static bool TryFanTargetTemperatureRpm(
        int currentRpm, double temperature, int targetC, double trendPerTick, out int rpm)
    {
        rpm = 0;
        if (!IsAvailable || Version < FanCurveAbi) return false;
        try
        {
            rpm = spanky_fan_target_temperature_rpm(
                currentRpm, temperature, targetC, trendPerTick);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
}
