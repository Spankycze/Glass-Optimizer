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
    private const uint RuntimePolicyAbi = 0x000D1900;
    private const uint FirewallAbi = 0x000D6800;
    private const uint TcpGlobalAbi = 0x000D6D00;
    private const uint ServiceStatusBatchAbi = 0x000D6900;
    private const uint ShellHandlerRowsAbi = 0x000D6A00;
    private const uint AutoServiceRowsAbi = 0x000D6B00;
    private const uint ServiceCatalogAbi = 0x000D6700;
    private const uint InstalledAppInventoryAbi = 0x000D7100;
    private const uint RegistryValuesAbi = 0x000D7500;
    private const uint LogTailAbi = 0x000D7600;
    private const uint JournalTailAbi = 0x000D7700;
    private const uint TrayIconsAbi = 0x000D7800;
    private const uint AudioEndpointsAbi = 0x000D7900;
    private const uint ContextMenuHandlersAbi = 0x000D7A00;
    private const uint PowerShellModulesAbi = 0x000D7B00;
    private const uint NetworkEchoAbi = 0x000D7C00;
    private const uint DnsUdpAbi = 0x000D7D00;
    private const string DllName = "Spanky.NativeCore.dll";
    private static bool? _available;
    private static uint? _version;
    private static readonly SearchValues<char> SystemIdentitySeparators = SearchValues.Create("\0\r\n\t");

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern long spanky_ai_smart_learning_interval(uint query, int workload);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_smart_learning_due(uint query, byte dirty, long last,
        int lastWorkload, int workload, long now);

    internal static TimeSpan SmartLearningInterval(uint query, AiWorkloadClass workload)
    {
        RequireRuntimePolicy();
        return TimeSpan.FromTicks(spanky_ai_smart_learning_interval(query, (int)workload));
    }

    internal static bool SmartLearningDue(uint query, bool dirty, DateTime last,
        AiWorkloadClass lastWorkload, AiWorkloadClass workload, DateTime now)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try
        {
            return spanky_ai_smart_learning_due(query, (byte)(dirty ? 1 : 0), last.Ticks,
                (int)lastWorkload, (int)workload, now.Ticks) == 1;
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_status_fresh(byte present, long updated, byte updatedKind,
        long now, byte nowKind, long maximumAge);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_status_write_due(byte changed, long last, long now);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_status_reuse(byte known, byte mutated,
        [MarshalAs(UnmanagedType.LPWStr)] string? status, uint statusLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? preflight, uint preflightLength);

    internal static bool PowerStatusFresh(AdaptivePowerRuntimeStatus? status, DateTime now, TimeSpan? maximumAge)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try
        {
            DateTime updated = status?.UpdatedUtc ?? DateTime.MinValue;
            int result = spanky_ai_power_status_fresh((byte)(status is null ? 0 : 1), updated.Ticks, (byte)updated.Kind,
                now.Ticks, (byte)now.Kind, (maximumAge ?? TimeSpan.FromSeconds(20)).Ticks);
            if (result == -3) throw new ArgumentOutOfRangeException(nameof(now), "The status freshness deadline exceeds DateTime.MaxValue.");
            return result == 1;
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool PowerStatusWriteDue(bool changed, DateTime last, DateTime now)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return true;
        try { return spanky_ai_power_status_write_due((byte)(changed ? 1 : 0), last.Ticks, now.Ticks) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return true; }
        catch (DllNotFoundException) { _available = false; return true; }
        catch (BadImageFormatException) { _available = false; return true; }
    }

    internal static bool PowerStatusReuse(bool known, bool mutated, string? status, string? preflight)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_power_status_reuse((byte)(known ? 1 : 0), (byte)(mutated ? 1 : 0),
            status, (uint)(status?.Length ?? 0), preflight, (uint)(preflight?.Length ?? 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PowerModeInput
    {
        public double Load;
        public double RawLoad;
        public double PackagePower;
        public double Clock;
        public double PredictedTemperature;
        public double Confidence;
        public double Anomaly;
        public long LastIdleExitTicks;
        public long LastTransitionTicks;
        public long NowTicks;
        public int Workload;
        public int Mode;
        public byte GameActive;
        public byte RealIdle;
        public byte UserInputIdle;
        public byte SmartEnabled;
        public byte PreferIdle;
        public byte PackagePowerPresent;
        public byte LastIdleExitKind;
        public byte LastTransitionKind;
        public byte NowKind;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PowerModeState
    {
        public int PerformanceVotes;
        public int IdleVotes;
        public int ExitVotes;
        public int ThermalVotes;
        public int DeferredTransitions;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_choose_mode([In] ref PowerModeInput input, ref PowerModeState state);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_mode_values(int mode);

    internal static int ChoosePowerMode(PowerModeInput input, ref PowerModeState state)
    {
        RequireRuntimePolicy();
        PowerModeState next = state;
        int mode = RuntimePolicyResult(spanky_ai_power_choose_mode(ref input, ref next));
        if (mode is < 1 or > 3)
            throw new InvalidOperationException("NativeCore returned an invalid power mode; state preserved.");
        state = next;
        return mode;
    }

    internal static (int Epp, int Boost) PowerModeValues(int mode)
    {
        RequireRuntimePolicy();
        int values = RuntimePolicyResult(spanky_ai_power_mode_values(mode));
        return (values & 255, values >> 8);
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_ownership_original(byte managed, int applied, int original, int current, byte autonomousEpp);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_observed_mode_commit(byte changed, byte confirmed, byte samePlan);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_mutation_due(byte eppKnown, int currentEpp, int desiredEpp, byte eppEnabled,
        byte boostKnown, int currentBoost, int desiredBoost, byte boostSuppressed);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_refresh_due(long previous, long now, long frequency, long intervalTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_wall_clock_due(long now, long previous, long intervalTicks, byte force);

    internal static int PowerOwnershipOriginal(bool managed, int applied, int original, int current, bool autonomousEpp)
    {
        RequireRuntimePolicy();
        return spanky_ai_power_ownership_original((byte)(managed ? 1 : 0), applied, original, current, (byte)(autonomousEpp ? 1 : 0));
    }

    internal static bool PowerObservedModeCommit(bool changed, bool confirmed, bool samePlan)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_power_observed_mode_commit((byte)(changed ? 1 : 0), (byte)(confirmed ? 1 : 0), (byte)(samePlan ? 1 : 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool PowerMutationDue(bool eppKnown, int currentEpp, int desiredEpp, bool eppEnabled,
        bool boostKnown, int currentBoost, int desiredBoost, bool boostSuppressed)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_power_mutation_due((byte)(eppKnown ? 1 : 0), currentEpp, desiredEpp, (byte)(eppEnabled ? 1 : 0),
            (byte)(boostKnown ? 1 : 0), currentBoost, desiredBoost, (byte)(boostSuppressed ? 1 : 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool PowerRefreshDue(long previous, long now, long frequency, TimeSpan interval)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return true;
        try { return spanky_ai_power_refresh_due(previous, now, frequency, interval.Ticks) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return true; }
        catch (DllNotFoundException) { _available = false; return true; }
        catch (BadImageFormatException) { _available = false; return true; }
    }

    internal static bool PowerWallClockDue(DateTime now, DateTime previous, TimeSpan interval, bool force = false)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return true;
        try { return spanky_ai_power_wall_clock_due(now.Ticks, previous.Ticks, interval.Ticks, (byte)(force ? 1 : 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return true; }
        catch (DllNotFoundException) { _available = false; return true; }
        catch (BadImageFormatException) { _available = false; return true; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern uint spanky_native_version();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_classify_workload(
        byte gameActive, byte realIdle,
        [MarshalAs(UnmanagedType.LPWStr)] string? foreground,
        [MarshalAs(UnmanagedType.LPWStr)] string? topCpuProcess,
        double topCpuPercent, double totalLoadPercent);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_workload_flags(int workload);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_allows_measured_trial(
        int phase, byte allowBackgroundMutation, int confidence,
        byte realIdle, byte gameActive, int workload);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_quiet_sample_admissible(
        byte gameActive, byte realIdle, double loadPercent, int workload);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_quiet_window_stable(
        [In] long[] ticks, [In] byte[] kinds, [In] double[] loads, uint count);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_quiet_window_median(
        [In] double[] loads, uint count, out double median);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_quiet_append_decision(
        [In] long[] ticks, [In] byte[] kinds, [In] double[] loads, uint count,
        byte comparable, long newTicks, byte newKind, double newLoad);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_quiet_sample_and_next_epoch(
        byte prevPresent, long prevTicks, byte prevKind,
        [In] long[] ticks, [In] byte[] kinds, [In] double[] loads, uint count,
        byte comparable, long nowTicks, byte nowKind, double newLoad,
        out int action, out byte epochPresent, out long epochTicks, out byte epochKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_published_eligible(
        int workload, int confidence, byte realIdle, byte gameActive,
        double loadPercent, double selfPressure);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_trusted_overhead(
        byte healthPresent, byte enabled, long healthTicks, long nowTicks,
        double processCpuPercent, double workingSetMb, double managedMemoryMb,
        double pressureScore, int threads, int handles, int maintenanceIntervalSeconds,
        [MarshalAs(UnmanagedType.LPWStr)] string? state);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_decision_compute(
        int workload, byte realIdle, byte gameActive, double loadPercent,
        long nowTicks, byte nowKind, byte healthPresent, long healthTicks, byte healthKind,
        double healthPressure, int healthInterval, byte requireFreshSelfHealth, byte trustedOverhead,
        out int confidence, out int interval, out byte allow,
        out double roundedLoad, out double roundedPressure, out byte reason);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_engine2_evaluate(
        byte contextPresent, long contextTicks, byte contextKind, int workload,
        byte realIdle, byte gameActive, double loadPercent, double selfPressure,
        int maintenanceIntervalSeconds, int confidence, byte allowBackgroundMutation,
        long nowTicks, byte nowKind, byte experimentActive,
        out int phase, out int confidenceOut, out int intervalOut, out byte reason);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_get_active_power_scheme(out Guid guid);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_active_power_scheme_name_utf8(nint buffer, nuint capacity);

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
    private static extern nint spanky_get_task_inventory_utf8(
        int enrich, nint cancel, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_set_active_power_scheme(ref Guid guid);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_read_ac_power_value_index(
        ref Guid scheme, ref Guid subgroup, ref Guid setting, out uint value);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_write_ac_power_value_index(
        ref Guid scheme, ref Guid subgroup, ref Guid setting, uint value);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_duplicate_power_scheme(ref Guid source, out Guid created);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_delete_power_scheme(ref Guid guid);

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

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_register_task_from_xml(string name, string xml);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_delete_task(string name);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_get_task_state(string name);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_set_task_enabled(string name, int enabled);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_get_task_runtime_list(
        nint names, int units, int count, nint rows, int capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_get_task_xml_utf16(
        string name, nint buffer, nuint capacity, nint status);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_get_task_xml_batch_utf16(
        nint list, int units, int count, nint outBuffer, int capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_set_task_enabled_checked(
        nint list, int units, int count, nint wanted, nint cancel, nint rows, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_query_service_start_type(string name, out uint startType, out int error);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_query_service_config(
        string name, out uint serviceType, out uint startType, out int error);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_set_intel_bluetooth_device_state(string instanceId, uint enable);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_present_devices_utf8(nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_usb_hid_device_candidates_utf8(nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_get_usb_hid_power_counts(out uint total, out uint enabled);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_disconnected_usb_hid_utf8(nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_event_log_channels_utf8(nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_windows_update_errors_utf8(nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_power_alias_rows_utf8(nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_bcd_current_rows_utf8(nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_clear_event_log(string channel);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_get_disconnected_devices_utf8(
        string? deviceClass, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_remove_disconnected_usb_hid_device(string instanceId);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_driver_inventory_utf8(
        nint cancel, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_get_device_inventory_utf8(string deviceClass, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_classify_installed_app(
        [MarshalAs(UnmanagedType.LPWStr)] string packageName);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_get_installed_app_rows_utf8(
        int includeDetails, nint cancel, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_find_installed_package_utf8(
        string fullName, int allUsers, int includeDetails, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_resolve_installed_app_logo_utf8(
        string root, string relative, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_read_service_registry_utf8(string service, uint fields, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_service_catalog_utf8(nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_auto_service_rows_utf8(nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_read_registry_key_values_utf8(
        int hive, uint view, string subkey, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_read_registry_value_utf8(
        int hive, uint view, string subkey, string name, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_read_registry_values_utf8(
        int hive, uint view, string subkey, string names, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_resolve_indirect_string_utf8(string source, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_get_version_info_utf8(string path, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_format_power_value_utf8(
        string id, int value, int hasValue, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_format_interrupt_policy_utf8(
        int policy, int hasValue, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_classify_interrupt_device_utf8(
        string? deviceClass, string? friendlyName, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_read_bcd_hypervisor_off(string text);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_read_bcd_timer_override(string text);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_read_ipv6_transition_disabled(string text);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_read_google_drive_file_ids_utf8(
        string html, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_read_cpu_architecture_utf8(
        string cpu, string vendor, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_clean_powershell_message_utf8(
        string text, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_sanitize_release_source_utf8(
        string source, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_read_startup_executable_utf8(
        string command, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_read_task_command_utf8(
        string path, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_read_tool_text_capture_utf8(
        string text, uint rule, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_read_set_ac_value_args_utf8(
        string args, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_power_scheme_snapshot_utf8(nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_pnp_coverage_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_inventory_health_counts_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_service_status_snapshot_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_query_service_statuses_utf8(
        nint list, int units, int count, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_shell_handler_rows_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_context_menu_handlers_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_resolve_powershell_modules_utf8(
        nint names, int nameUnits, int nameCount, nint roots, int rootUnits, int rootCount,
        nint cancel, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_get_service_dependents_status_utf8(
        [MarshalAs(UnmanagedType.LPWStr)] string serviceName, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_driver_status_snapshot_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_fixed_volume_snapshot_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_fixed_volume_metadata_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_physical_disk_snapshot_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_smbios_memory_inventory_utf8(nint buffer, uint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_network_adapter_snapshot_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_net_adapter_cim_utf8(string description, string name, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_system_restore_records_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_optional_feature_states_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_get_memory_compression_state();
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_is_cim_namespace_available(string namespacePath);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_disabled_bindings_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_get_nic_link_settings_utf8(string adapterName, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_get_nic_media_connect_state(string adapterName);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_get_nic_advanced_properties_utf8(string adapterName, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_find_hid_controller_path_utf8(ushort vendorId, ushort productId, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_lianli_read_fan_rpms(nint handle, [Out] int[] rpms, out uint detailA, out uint detailB);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_read_nvml_utilization(out uint gpuPercent);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_read_nvml_temperature(out uint celsius);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_shutdown_nvml();
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_wmi_events_start(string scope, string query, nint indication);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_wmi_events_stop();
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_wmi_events_last_status();
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_authenticode_verify(
        string path, [Out] byte[] signer, nuint signerCapacity, out int status);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_authenticode_signer_utf8(
        string path, ref byte signer, nuint signerCapacity, out int status);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_probe_file_signed(string path);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_get_file_metadata(
        string path, out long length, out ulong creation100ns, out ulong lastWrite100ns,
        out ulong identity, out uint status);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_read_log_tail(
        [MarshalAs(UnmanagedType.LPWStr)] string path, int maxBytes, int maxLines,
        nint cancel, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_read_journal_tail(
        [MarshalAs(UnmanagedType.LPWStr)] string path, int maxLines, int maxBytes,
        nint cancel, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_tray_icons_all_promoted(nint cancel);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_audio_endpoint_ids_utf8(
        nint cancel, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_mtu_adapter_snapshot_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_modernizer_service_state_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_get_interface_mtus(uint interfaceIndex, ushort family, out uint mtu);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_ipv4_df_echo(uint destinationAddress, ushort payloadBytes, uint timeoutMs);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_try_icmp_echo(string target, uint timeoutMs, out uint roundTripMs);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_set_interface_mtu(uint interfaceIndex, ushort family, uint mtu);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_process_snapshot_utf8(nint buffer, nuint capacity, int includeCounters);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_named_process_aggregate_utf8(
        nint buffer, nuint capacity, nint names, nuint nameCapacity, int includeCounters);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_named_process_ids_utf8(
        nint buffer, nuint capacity, nint names, nuint nameCapacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_parse_dns_upstream_utf8(
        nint buffer, nuint capacity, nint source, nuint sourceLength);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_privileged_executable_allowed(string file);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_privileged_arguments_allowed(
        string executable, string arguments);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_default_guard_expected_kind(string name);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_default_guard_restores_by_removing(string name);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_default_guard_needs_administrator(string group);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_default_guard_should_restore(
        string name, int kind, string? value);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_worker_action_requires_elevation(string action);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_worker_action_is_handled(string action);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_ai_service_is_critical(string name);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_validate_extracted_archive_tree(string root);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_archive_entry_parts_are_safe(string entry);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_archive_listing_types_are_plain(string listing);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_service_start_name_is_valid(string name);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_task_path_is_valid(string path);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_release_installer_url_is_official(string url);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_git_commit_is_canonical(string commit);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_temp_cache_directory_is_protected(string name);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_service_component_is_retired(string name);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_legacy_root_name_is_recognized(string name);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_task_path_safety_level(string path);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_service_name_safety_level(string name);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_ai_tweak_section_is_manual(string section, string group);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_ai_tweak_id_is_owned(string id);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_device_instance_id_is_bus_enumeration(string instanceId);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_github_asset_manifest_is_verifiable(
        string algorithm, string signature, string digest);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_launcher_startup_matches(
        string launcher, string processNames, string entryName, string command);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_gpu_supports_exostenza(string vendor, string name);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_guard_exec_owned_guid_utf16(
        string command, string trustedCmd, string arguments, string script,
        [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2, SizeParamIndex = 5)] char[] output,
        uint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_guard_status_line_is_successful(
        string line, string expectedGuid, int complete);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_bcd_setting_line_present(string output, string name);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_local_printer_usage(out int localQueues, out int pendingJobs);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_try_read_service_registry_string(SafeRegistryHandle key, string valueName, [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2, SizeParamIndex = 3)] char[] output, uint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_try_read_driver_registry_dword(SafeRegistryHandle key, string valueName, out int value);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_current_process_cpu_ticks(out long ticks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_current_process_handle_count(out int count);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_current_process_working_set(out long bytes);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_physical_memory(out ulong total, out ulong available);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_memory_status(
        out ulong total, out ulong available, out uint loadPercent);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_ntfs_trim_state(out int enabled);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_last_access_mode(out int mode);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_get_system_identity_utf8(nint buffer, uint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_memory_state(
        out int largeSystemCache, out int prioritySeparation, out int automaticPagefile,
        out int hasAutomaticPagefile, out ulong total, out ulong available);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_try_read_pagefile_usage(
        [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2)] char[] output,
        uint capacity, out uint length);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_automatic_managed_pagefile(out int value);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_system_power_status(out byte batteryFlag);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_system_times(out ulong idle, out ulong kernel, out ulong user);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_foreground_window_identity(out nint window, out uint processId);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_last_input_tick(out uint tick);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_cpu_set_counts(out int count, out int groups, out int efficiencies);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_create_high_resolution_waitable_timer(out nint timer);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_set_waitable_timer(nint timer, ref long dueTime);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_wait_waitable_timer(nint timer, uint timeoutMs);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_close_waitable_timer(nint timer);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nuint spanky_try_read_logical_cpu_peak(ref byte name, nuint capacity, out double percent);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_disk_pdh(out double busyPercent, out double latencySeconds);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_dispose_disk_pdh();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_gpu_pdh(out double percent);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_dispose_gpu_pdh();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_dispose_logical_cpu_pdh();

    internal static bool TryReadCpuSetCounts(out int count, out int groups, out int efficiencies)
    {
        count = groups = efficiencies = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_cpu_set_counts(out count, out groups, out efficiencies) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadLogicalCpuPeak(out double percent, out string logicalProcessor)
    {
        percent = 0;
        logicalProcessor = string.Empty;
        if (!IsAvailable) return false;
        try
        {
            Span<byte> buffer = stackalloc byte[64];
            nuint required = spanky_try_read_logical_cpu_peak(ref MemoryMarshal.GetReference(buffer),
                (nuint)buffer.Length, out double value);
            if (required is < 2 or > 64 || buffer[(int)required - 1] != 0 ||
                !double.IsFinite(value) || value is < 0 or > 100) return false;
            logicalProcessor = Encoding.UTF8.GetString(buffer[..((int)required - 1)]);
            percent = value;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadLocalPrinterUsage(out int localQueues, out int pendingJobs)
    {
        localQueues = pendingJobs = 0;
        if (!IsAvailable) return false;
        try
        {
            return spanky_try_read_local_printer_usage(out localQueues, out pendingJobs) != 0 &&
                localQueues >= 0 && pendingJobs >= 0;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadDiskPdh(out double busyPercent, out double? latencySeconds)
    {
        busyPercent = 0;
        latencySeconds = null;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_disk_pdh(out double busy, out double latency) == 0 ||
                !double.IsFinite(busy))
                return false;
            busyPercent = busy;
            if (double.IsFinite(latency) && latency >= 0)
                latencySeconds = latency;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static void DisposeDiskPdh()
    {
        if (!IsAvailable) return;
        try { spanky_dispose_disk_pdh(); }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { _available = false; }
        catch (BadImageFormatException) { _available = false; }
    }

    internal static bool TryReadGpuPdh(out double percent)
    {
        percent = 0;
        if (!IsAvailable) return false;
        try
        {
            return spanky_try_read_gpu_pdh(out percent) != 0 &&
                double.IsFinite(percent) && percent is >= 0 and <= 100;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static void DisposeGpuPdh()
    {
        if (!IsAvailable) return;
        try { spanky_dispose_gpu_pdh(); }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { _available = false; }
        catch (BadImageFormatException) { _available = false; }
    }

    internal static void DisposeLogicalCpuPdh()
    {
        if (!IsAvailable) return;
        try { spanky_dispose_logical_cpu_pdh(); }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { _available = false; }
        catch (BadImageFormatException) { _available = false; }
    }

    internal static bool TryCreateHighResolutionWaitableTimer(out nint timer)
    {
        timer = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_create_high_resolution_waitable_timer(out timer) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }
    internal static bool TrySetWaitableTimer(nint timer, ref long dueTime) =>
        IsAvailable && spanky_try_set_waitable_timer(timer, ref dueTime) != 0;
    internal static bool TryWaitWaitableTimer(nint timer, uint timeoutMs) =>
        IsAvailable && spanky_wait_waitable_timer(timer, timeoutMs) != 0;
    internal static bool TryCloseWaitableTimer(nint timer) =>
        IsAvailable && spanky_close_waitable_timer(timer) != 0;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_sample_cpu(byte warmed, ulong idle, ulong previousIdle,
        ulong total, ulong previousTotal);

    internal static double SampleCpu(bool warmed, ulong idle, ulong previousIdle, ulong total, ulong previousTotal)
    {
        RequireRuntimePolicy();
        return spanky_ai_sample_cpu((byte)(warmed ? 1 : 0), idle, previousIdle, total, previousTotal);
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_process_cpu(long deltaTicks, long elapsedTicks, int processors);

    internal static double ProcessCpu(long deltaTicks, long elapsedTicks, int processors)
    {
        RequireRuntimePolicy();
        return spanky_ai_process_cpu(deltaTicks, elapsedTicks, processors);
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_sample_coverage(byte warmed, byte cpuReadable, byte memoryReadable,
        byte memoryValid, byte accumulatorValid, double cpu, double total);

    internal static int SampleCoverage(bool warmed, bool cpuReadable, bool memoryReadable,
        bool memoryValid, bool accumulatorValid, double cpu, double total)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_sample_coverage((byte)(warmed ? 1 : 0),
            (byte)(cpuReadable ? 1 : 0), (byte)(memoryReadable ? 1 : 0),
            (byte)(memoryValid ? 1 : 0), (byte)(accumulatorValid ? 1 : 0), cpu, total));
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_sample_cpu_comparable(byte previousReadable,
        long previousTicks, long nowTicks, ulong previousTotal, ulong total, ulong previousIdle, ulong idle);

    internal static bool SampleCpuComparable(bool previousReadable, long previousTicks, long nowTicks,
        ulong previousTotal, ulong total, ulong previousIdle, ulong idle)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_sample_cpu_comparable((byte)(previousReadable ? 1 : 0),
            previousTicks, nowTicks, previousTotal, total, previousIdle, idle)) == 1;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_sample_used_memory_mb(ulong totalBytes, ulong availableBytes,
        out double usedMemoryMb);

    internal static bool TrySampleUsedMemoryMb(ulong totalBytes, ulong availableBytes, out double usedMemoryMb)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_sample_used_memory_mb(totalBytes, availableBytes,
            out usedMemoryMb)) == 1;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_sample_temperature(long nowTicks, long updatedTicks,
        byte temperaturePresent, double temperature, out double value);

    internal static bool TrySampleFreshTemperature(long nowTicks, long updatedTicks,
        bool temperaturePresent, double temperature, out double value)
    {
        RequireRuntimePolicy();
        return RuntimePolicyResult(spanky_ai_sample_temperature(nowTicks, updatedTicks,
            (byte)(temperaturePresent ? 1 : 0), temperature, out value)) == 1;
    }

    internal const uint ReasonTableCandidateDeferral = 0;
    internal const uint ReasonTablePerformance = 1;
    internal const uint ReasonTableCoverage = 2;
    private const uint ReasonMaxText = 1_048_576;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_reason_text(uint table, int code,
        [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2, SizeParamIndex = 3)] char[]? output,
        uint capacity, out uint length);

    // The code decides the wording; an unavailable core is reported by the
    // caller's own fail-closed literal, never by an empty reason.
    internal static bool TryAiReasonText(uint table, int code, out string text)
    {
        text = string.Empty;
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try
        {
            if (spanky_ai_reason_text(table, code, null, 0, out uint length) != 1 ||
                length > ReasonMaxText)
                return false;
            if (length == 0) return true;
            var buffer = new char[(int)length];
            if (spanky_ai_reason_text(table, code, buffer, length, out uint written) != 1 ||
                written != length)
                return false;
            text = new string(buffer);
            return true;
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_fixed_work(out uint output);

    internal static void RunFixedWork()
    {
        RequireRuntimePolicy();
        if (spanky_ai_fixed_work(out _) != 1)
            throw new InvalidOperationException("NativeCore fixed-work measurement unavailable.");
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_evidence(uint query,
        [MarshalAs(UnmanagedType.LPWStr)] string? value, int length);

    internal static int EppEvidence(uint query, string? value)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return query == 2 ? 86400 : 0;
        try { return RuntimePolicyResult(spanky_ai_epp_evidence(query, value, value?.Length ?? -1)); }
        catch (EntryPointNotFoundException) { _available = false; return query == 2 ? 86400 : 0; }
        catch (DllNotFoundException) { _available = false; return query == 2 ? 86400 : 0; }
        catch (BadImageFormatException) { _available = false; return query == 2 ? 86400 : 0; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_timing(uint query, long previous, long now, long frequency);

    internal static bool EppTiming(uint query, long previous, long now, long frequency)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return query == 0;
        try { return RuntimePolicyResult(spanky_ai_epp_timing(query, previous, now, frequency)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return query == 0; }
        catch (DllNotFoundException) { _available = false; return query == 0; }
        catch (BadImageFormatException) { _available = false; return query == 0; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_activate(byte statistical, byte thermal, byte persisted);

    internal static bool EppActivate(bool statistical, bool thermal, bool persisted)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_epp_activate((byte)(statistical ? 1 : 0),
            (byte)(thermal ? 1 : 0), (byte)(persisted ? 1 : 0)) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_thermal(double baseline, double candidate, double reference);

    internal static bool EppThermal(double baseline, double candidate, double reference)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_epp_thermal(baseline, candidate, reference) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_time(uint query, long checkedTicks, long nowTicks,
        [MarshalAs(UnmanagedType.LPWStr)] string? evidence, int evidenceLength);

    private static bool EppTimeResult(int result) => result == -3
        ? throw new ArgumentOutOfRangeException("nowUtc", "The evidence deadline exceeds DateTime.MaxValue.")
        : RuntimePolicyResult(result) == 1;

    internal static bool EppTime(uint query, DateTime checkedUtc, DateTime nowUtc, string? evidence = null)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return query == 1;
        try { return EppTimeResult(spanky_ai_epp_time(query, checkedUtc.Ticks, nowUtc.Ticks,
            evidence, evidence?.Length ?? -1)); }
        catch (EntryPointNotFoundException) { _available = false; return query == 1; }
        catch (DllNotFoundException) { _available = false; return query == 1; }
        catch (BadImageFormatException) { _available = false; return query == 1; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_early_abort(
        [MarshalAs(UnmanagedType.LPWStr)] string phase, int phaseLength,
        int baseline, int candidate, int reference,
        [MarshalAs(UnmanagedType.LPWStr)] string reason, int reasonLength);

    internal static bool EppEarlyAbort(string phase, int baseline, int candidate, int reference, string reason)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_epp_early_abort(phase, phase.Length,
            baseline, candidate, reference, reason, reason.Length) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EppApproval
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string? Plan;
        [MarshalAs(UnmanagedType.LPWStr)] public string? CurrentPlan;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Cpu;
        public int PlanLength, CurrentPlanLength, CpuLength, Epp, Build, CurrentBuild;
        public long CheckedTicks, NowTicks;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_approval(ref EppApproval state);

    internal static bool EppApprovalPrerequisites(string? plan, string? currentPlan, string? cpu,
        int epp, int build, int currentBuild, DateTime checkedUtc, DateTime nowUtc)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        var state = new EppApproval
        {
            Plan = plan, PlanLength = plan?.Length ?? -1,
            CurrentPlan = currentPlan, CurrentPlanLength = currentPlan?.Length ?? -1,
            Cpu = cpu, CpuLength = cpu?.Length ?? -1, Epp = epp, Build = build, CurrentBuild = currentBuild,
            CheckedTicks = checkedUtc.Ticks, NowTicks = nowUtc.Ticks
        };
        try { return EppTimeResult(spanky_ai_epp_approval(ref state)); }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_identity(
        [MarshalAs(UnmanagedType.LPWStr)] string? cpu, int cpuLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? current, int currentLength,
        [MarshalAs(UnmanagedType.LPWStr)] string? evidence, int evidenceLength);

    internal static bool EppIdentityVerified(string? cpu, string? current, string? evidence)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_epp_identity(cpu, cpu?.Length ?? -1,
            current, current?.Length ?? -1, evidence, evidence?.Length ?? -1) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_preflight(in AiPerformanceEvidence first, byte firstKind,
        in AiPerformanceEvidence second, byte secondKind, byte monotonic);

    internal static bool EppPreflight(AiSystemPerformanceSample first, AiSystemPerformanceSample second, bool monotonic)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try
        {
            var a = PerformanceEvidence(first);
            var b = PerformanceEvidence(second);
            return EppTimeResult(spanky_ai_epp_preflight(in a, (byte)first.Utc.Kind,
                in b, (byte)second.Utc.Kind, (byte)(monotonic ? 1 : 0)));
        }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_opportunity_timing(uint query, long first, long now, long frequency,
        byte desired, byte actual, byte firstKind, byte nowKind);

    internal static bool EppOpportunityTiming(uint query, long first, long now, long frequency,
        bool desired = true, bool actual = true, byte firstKind = 0, byte nowKind = 0)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return false;
        try { return spanky_ai_epp_opportunity_timing(query, first, now, frequency,
            (byte)(desired ? 1 : 0), (byte)(actual ? 1 : 0), firstKind, nowKind) == 1; }
        catch (EntryPointNotFoundException) { _available = false; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern long spanky_ai_epp_preflight_deadline(long current, long frequency, long delayTicks);

    internal static long EppPreflightDeadline(long current, long frequency, TimeSpan delay)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return long.MaxValue;
        try { return spanky_ai_epp_preflight_deadline(current, frequency, delay.Ticks); }
        catch (EntryPointNotFoundException) { _available = false; return long.MaxValue; }
        catch (DllNotFoundException) { _available = false; return long.MaxValue; }
        catch (BadImageFormatException) { _available = false; return long.MaxValue; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_preflight_delay(byte valid, double cpu,
        [MarshalAs(UnmanagedType.LPWStr)] string reason, int reasonLength);

    internal static int EppPreflightRetryDelay(AiSystemPerformanceSample sample)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return 60;
        try
        {
            int result = spanky_ai_epp_preflight_delay((byte)(sample.Valid ? 1 : 0), sample.CpuPercent,
                sample.Reason, sample.Reason?.Length ?? -1);
            return result == 5 ? 5 : 60;
        }
        catch (EntryPointNotFoundException) { _available = false; return 60; }
        catch (DllNotFoundException) { _available = false; return 60; }
        catch (BadImageFormatException) { _available = false; return 60; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_opportunity(uint query, uint flags, double cpu, double temperature);

    internal static int EppOpportunity(uint query, bool enabled, bool balanced, bool gameActive, bool realIdle,
        double cpu, double? temperature, bool scheme, bool stable, bool cooldown, bool trial)
    {
        if (!IsAvailable || Version < RuntimePolicyAbi) return -1;
        uint flags = (enabled ? 1u : 0) | (balanced ? 2u : 0) | (gameActive ? 4u : 0) | (realIdle ? 8u : 0) |
            (scheme ? 16u : 0) | (stable ? 32u : 0) | (cooldown ? 64u : 0) | (trial ? 128u : 0) | (temperature.HasValue ? 256u : 0);
        try { return spanky_ai_epp_opportunity(query, flags, cpu, temperature ?? 0); }
        catch (EntryPointNotFoundException) { _available = false; return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    private const uint PerformanceAbi = 0x000D0C00;
    private const int PerformanceMaxSamples = 4096;

    [StructLayout(LayoutKind.Sequential)]
    private struct AiPerformanceEvidence
    {
        public long Ticks;
        public double Cpu;
        public double Memory;
        public double Delay;
        public double FixedWork;
        public double Foreground;
        public double Temperature;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Workload;
        public uint WorkloadLength;
        public byte Valid;
        public byte TemperaturePresent;
    }

    private static AiPerformanceEvidence PerformanceEvidence(AiSystemPerformanceSample sample) => new()
    {
        Ticks = sample.Utc.Ticks,
        Cpu = sample.CpuPercent,
        Memory = sample.UsedMemoryMb,
        Delay = sample.SchedulerDelayMs,
        FixedWork = sample.FixedWorkMs,
        Foreground = sample.WorkloadCpuPercent,
        Temperature = sample.TemperatureC ?? 0,
        Workload = sample.WorkloadKey,
        WorkloadLength = (uint)(sample.WorkloadKey?.Length ?? 0),
        Valid = (byte)(sample.Valid ? 1 : 0),
        TemperaturePresent = (byte)(sample.TemperatureC.HasValue ? 1 : 0)
    };

    private static AiPerformanceEvidence[] PerformanceEvidence(IReadOnlyList<AiSystemPerformanceSample> samples)
    {
        var evidence = new AiPerformanceEvidence[samples.Count];
        for (int i = 0; i < evidence.Length; i++)
            evidence[i] = PerformanceEvidence(samples[i]);
        return evidence;
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_performance_sample_blocker(in AiPerformanceEvidence sample);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_performance_window_blocker([In] AiPerformanceEvidence[] window, uint count);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_performance_window_noisy([In] AiPerformanceEvidence[] window, uint count);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_performance_window_median(
        [In] AiPerformanceEvidence[] window, uint count, uint metric, out double median);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_performance_median([In] double[] values, uint count, out double median);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_performance_compare(
        [In] AiPerformanceEvidence[] baseline, uint baselineCount,
        [In] AiPerformanceEvidence[] candidate, uint candidateCount,
        [In] AiPerformanceEvidence[] reference, uint referenceCount, out double improvement);

    internal static bool TryAiPerformanceSampleBlocker(AiSystemPerformanceSample sample, out int reason)
    {
        reason = -1;
        if (!IsAvailable || Version < PerformanceAbi) return false;
        try
        {
            var evidence = PerformanceEvidence(sample);
            reason = spanky_ai_performance_sample_blocker(in evidence);
            return reason is >= 0 and <= 6;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPerformanceWindowBlocker(IReadOnlyList<AiSystemPerformanceSample> window, out int reason)
    {
        reason = -1;
        if (!IsAvailable || Version < PerformanceAbi || window.Count > PerformanceMaxSamples) return false;
        try
        {
            reason = spanky_ai_performance_window_blocker(PerformanceEvidence(window), (uint)window.Count);
            return reason == 0 || reason is >= 10 and <= 14;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPerformanceWindowNoisy(IReadOnlyList<AiSystemPerformanceSample> window, out bool noisy)
    {
        noisy = true;
        if (!IsAvailable || Version < PerformanceAbi || window.Count > PerformanceMaxSamples) return false;
        try
        {
            int result = spanky_ai_performance_window_noisy(PerformanceEvidence(window), (uint)window.Count);
            if (result is not (0 or 1)) return false;
            noisy = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPerformanceWindowMedian(
        IReadOnlyList<AiSystemPerformanceSample> window, AiSystemPerformancePolicy.WindowMetric metric, out double median)
    {
        median = double.NaN;
        if (!IsAvailable || Version < PerformanceAbi || window.Count > PerformanceMaxSamples) return false;
        try
        {
            return spanky_ai_performance_window_median(
                PerformanceEvidence(window), (uint)window.Count, (uint)metric, out median) == 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPerformanceMedian(double[] values, out double median)
    {
        median = double.NaN;
        if (!IsAvailable || Version < PerformanceAbi || values.Length > PerformanceMaxSamples) return false;
        try { return spanky_ai_performance_median(values, (uint)values.Length, out median) == 1; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPerformanceCompare(
        IReadOnlyList<AiSystemPerformanceSample> baseline, IReadOnlyList<AiSystemPerformanceSample> candidate,
        IReadOnlyList<AiSystemPerformanceSample> reference, out int reason, out double improvement)
    {
        reason = -1;
        improvement = 0;
        if (!IsAvailable || Version < PerformanceAbi || baseline.Count > PerformanceMaxSamples ||
            candidate.Count > PerformanceMaxSamples || reference.Count > PerformanceMaxSamples) return false;
        try
        {
            reason = spanky_ai_performance_compare(
                PerformanceEvidence(baseline), (uint)baseline.Count,
                PerformanceEvidence(candidate), (uint)candidate.Count,
                PerformanceEvidence(reference), (uint)reference.Count, out improvement);
            return reason == 0 || reason is >= 10 and <= 16 or >= 21 and <= 30;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Batch 1 AI decision core (ABI 0x000D0900). NativeCore-only: every wrapper
    // fails closed so facades never fall back to managed decision logic.
    private const uint AiDecisionAbi = 0x000D0900;

    internal static bool TryAiClassifyWorkload(
        bool gameActive, bool realIdle, string? foreground, string? topCpuProcess,
        double topCpuPercent, double totalLoadPercent, out int workload)
    {
        workload = 0;
        if (!IsAvailable || Version < AiDecisionAbi) return false;
        try
        {
            int result = spanky_ai_classify_workload(
                (byte)(gameActive ? 1 : 0), (byte)(realIdle ? 1 : 0),
                foreground, topCpuProcess, topCpuPercent, totalLoadPercent);
            if (result is < 0 or > 4) return false;
            workload = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiWorkloadFlags(int workload, out int flags)
    {
        flags = 0;
        if (!IsAvailable || Version < AiDecisionAbi) return false;
        try
        {
            int result = spanky_ai_workload_flags(workload);
            if (result is < 0 or > 7) return false;
            flags = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiAllowsMeasuredTrial(
        int phase, bool allowBackgroundMutation, int confidence,
        bool realIdle, bool gameActive, int workload, out bool allowed)
    {
        allowed = false;
        if (!IsAvailable || Version < AiDecisionAbi) return false;
        try
        {
            int result = spanky_ai_allows_measured_trial(
                phase, (byte)(allowBackgroundMutation ? 1 : 0), confidence,
                (byte)(realIdle ? 1 : 0), (byte)(gameActive ? 1 : 0), workload);
            if (result is < 0 or > 1) return false;
            allowed = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiQuietSampleAdmissible(
        bool gameActive, bool realIdle, double loadPercent, int workload, out bool admissible)
    {
        admissible = false;
        if (!IsAvailable || Version < AiDecisionAbi) return false;
        try
        {
            int result = spanky_ai_quiet_sample_admissible(
                (byte)(gameActive ? 1 : 0), (byte)(realIdle ? 1 : 0), loadPercent, workload);
            if (result is < 0 or > 1) return false;
            admissible = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiQuietWindowStable(
        long[] ticks, byte[] kinds, double[] loads, int count, out bool stable)
    {
        stable = false;
        if (count is < 0 or > 4096 || ticks.Length < count ||
            kinds.Length < count || loads.Length < count ||
            !IsAvailable || Version < AiDecisionAbi)
            return false;
        try
        {
            int result = spanky_ai_quiet_window_stable(ticks, kinds, loads, (uint)count);
            if (result is < 0 or > 1) return false;
            stable = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiQuietWindowMedian(double[] loads, int count, out double median)
    {
        median = double.NaN;
        if (count is < 0 or > 4096 || loads.Length < count ||
            !IsAvailable || Version < AiDecisionAbi)
            return false;
        try
        {
            if (spanky_ai_quiet_window_median(loads, (uint)count, out double value) != 0)
                return false;
            median = value;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiQuietAppendDecision(
        long[] ticks, byte[] kinds, double[] loads, int count,
        bool comparable, long newTicks, byte newKind, double newLoad, out int action)
    {
        action = 0;
        if (count is < 0 or > 4096 || ticks.Length < count ||
            kinds.Length < count || loads.Length < count ||
            !IsAvailable || Version < AiDecisionAbi)
            return false;
        try
        {
            int result = spanky_ai_quiet_append_decision(
                ticks, kinds, loads, (uint)count, (byte)(comparable ? 1 : 0),
                newTicks, newKind, newLoad);
            if (result is < 0 or > 3) return false;
            action = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiQuietSampleAndNextEpoch(
        DateTime? previousStartUtc, long[] ticks, byte[] kinds, double[] loads, int count,
        bool comparable, long nowTicks, byte nowKind, double newLoad,
        out int action, out DateTime? start)
    {
        const uint quietSampleAbi = 0x000D6E00;
        action = 0;
        start = null;
        if (count is < 0 or > 4 || ticks.Length < count ||
            kinds.Length < count || loads.Length < count ||
            !IsAvailable || Version < quietSampleAbi)
            return false;
        EncodeDateTime(previousStartUtc, out long prevTicks, out byte prevKind);
        try
        {
            int result = spanky_ai_quiet_sample_and_next_epoch(
                (byte)(previousStartUtc.HasValue ? 1 : 0), prevTicks, prevKind,
                ticks, kinds, loads, (uint)count, (byte)(comparable ? 1 : 0),
                nowTicks, nowKind, newLoad, out int value, out byte present,
                out long epochTicks, out byte epochKind);
            if (result != 0 || value is < 0 or > 3 || present > 1) return false;
            if (present != 0 && epochKind > 2) return false;
            action = value;
            start = present != 0 ? new DateTime(epochTicks, (DateTimeKind)epochKind) : null;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPublishedEligible(
        int workload, int confidence, bool realIdle, bool gameActive,
        double loadPercent, double selfPressure, out bool eligible)
    {
        eligible = false;
        if (!IsAvailable || Version < AiDecisionAbi) return false;
        try
        {
            int result = spanky_ai_published_eligible(
                workload, confidence, (byte)(realIdle ? 1 : 0), (byte)(gameActive ? 1 : 0),
                loadPercent, selfPressure);
            if (result is < 0 or > 1) return false;
            eligible = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiTrustedOverhead(
        bool healthPresent, bool enabled, long healthTicks, long nowTicks,
        double processCpuPercent, double workingSetMb, double managedMemoryMb,
        double pressureScore, int threads, int handles, int maintenanceIntervalSeconds,
        string? state, out bool trusted)
    {
        trusted = false;
        if (!IsAvailable || Version < AiDecisionAbi) return false;
        try
        {
            int result = spanky_ai_trusted_overhead(
                (byte)(healthPresent ? 1 : 0), (byte)(enabled ? 1 : 0),
                healthTicks, nowTicks, processCpuPercent, workingSetMb, managedMemoryMb,
                pressureScore, threads, handles, maintenanceIntervalSeconds, state);
            if (result is < 0 or > 1) return false;
            trusted = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiDecisionCompute(
        int workload, bool realIdle, bool gameActive, double loadPercent,
        long nowTicks, byte nowKind, bool healthPresent, long healthTicks, byte healthKind,
        double healthPressure, int healthInterval, bool requireFreshSelfHealth, bool trustedOverhead,
        out int confidence, out int interval, out bool allow,
        out double roundedLoad, out double roundedPressure, out int reason)
    {
        confidence = 0; interval = 60; allow = false;
        roundedLoad = -1; roundedPressure = 0; reason = 20;
        if (!IsAvailable || Version < AiDecisionAbi) return false;
        try
        {
            if (spanky_ai_decision_compute(
                    workload, (byte)(realIdle ? 1 : 0), (byte)(gameActive ? 1 : 0), loadPercent,
                    nowTicks, nowKind, (byte)(healthPresent ? 1 : 0), healthTicks, healthKind,
                    healthPressure, healthInterval, (byte)(requireFreshSelfHealth ? 1 : 0),
                    (byte)(trustedOverhead ? 1 : 0),
                    out int conf, out int intv, out byte allowByte,
                    out double load, out double pressure, out byte reasonCode) != 0)
                return false;
            if (conf is < 0 or > 100 || intv is < 45 or > 240 || reasonCode > 20)
                return false;
            confidence = conf; interval = intv; allow = allowByte != 0;
            roundedLoad = load; roundedPressure = pressure; reason = reasonCode;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiEngine2Evaluate(
        bool contextPresent, long contextTicks, byte contextKind, int workload,
        bool realIdle, bool gameActive, double loadPercent, double selfPressure,
        int maintenanceIntervalSeconds, int confidence, bool allowBackgroundMutation,
        long nowTicks, byte nowKind, bool experimentActive,
        out int phase, out int decisionConfidence, out int nextObservationSeconds, out int reason)
    {
        phase = 0; decisionConfidence = 0; nextObservationSeconds = 60; reason = 20;
        if (!IsAvailable || Version < AiDecisionAbi) return false;
        try
        {
            if (spanky_ai_engine2_evaluate(
                    (byte)(contextPresent ? 1 : 0), contextTicks, contextKind, workload,
                    (byte)(realIdle ? 1 : 0), (byte)(gameActive ? 1 : 0), loadPercent, selfPressure,
                    maintenanceIntervalSeconds, confidence, (byte)(allowBackgroundMutation ? 1 : 0),
                    nowTicks, nowKind, (byte)(experimentActive ? 1 : 0),
                    out int phaseOut, out int confOut, out int intOut, out byte reasonCode) != 0)
                return false;
            if (phaseOut is < 0 or > 2 || confOut is < 0 or > 100 ||
                intOut is < 45 or > 240 || (reasonCode > 20 && reasonCode != 255))
                return false;
            phase = phaseOut; decisionConfidence = confOut;
            nextObservationSeconds = intOut; reason = reasonCode;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Stable reason codes shared with native ai_decision.rs. Code 255 means the
    // consumer passes through its own producer reason (Engine 2 fallback only).
    internal static string AiDecisionReasonText(int code) => code switch
    {
        0 => "stable",
        1 => "interactive workload",
        2 => "game active",
        3 => "user activity",
        4 => "high load",
        5 => "self pressure",
        6 => "unknown workload",
        7 => "invalid load telemetry",
        8 => "invalid decision timestamp",
        9 => "current AI self telemetry unavailable",
        10 => "stable background window",
        11 => "rounded telemetry admission boundary",
        12 => "stale decision context",
        13 => "invalid decision metadata",
        14 => "invalid system telemetry",
        15 => "system pressure protected",
        16 => "user activity protected",
        17 => "foreground workload protected",
        18 => "another experiment active",
        19 => "stable measured trial window",
        _ => "native decision core unavailable",
    };

    // Batch 3 AI decision core (ABI 0x000D0B00): fan/thermal + CPU load selection
    // + AI Power Engine (telemetry evidence, idle admission, demand, transition
    // votes, anti-oscillation hysteresis).
    // NativeCore-only: every wrapper fails closed so facades never fall back to
    // managed logic.
    private const uint Batch3Abi = 0x000D0B00;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_fan_bias_compute(
        double temp, double predictedTemp10s, double power, double load,
        double trend, double anomaly,
        [MarshalAs(UnmanagedType.LPWStr)] string? gamePhase, double confidence, int workload);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_fan_target_stabilize(
        int currentAppliedRpm, int requestedRpm, double tempC,
        double predictedTemp10s, double anomalyScore, double confidence, int workload);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_fan_rpm_try_average_active(
        [In] int[]? rpms, uint count, out double average);

    internal static bool TryAiFanBiasCompute(
        double temp, double predictedTemp10s, double power, double load,
        double trend, double anomaly, string? gamePhase, double confidence,
        AiWorkloadClass workload, out int bias)
    {
        bias = 0;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            bias = spanky_ai_fan_bias_compute(
                temp, predictedTemp10s, power, load, trend, anomaly,
                gamePhase, confidence, (int)workload);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiFanTargetStabilize(
        int currentAppliedRpm, int requestedRpm, double? temperatureC,
        double predictedTemp10s, double anomalyScore, double confidence,
        AiWorkloadClass workload, out int stabilized)
    {
        stabilized = 0;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            stabilized = spanky_ai_fan_target_stabilize(
                currentAppliedRpm, requestedRpm, temperatureC ?? double.NaN,
                predictedTemp10s, anomalyScore, confidence, (int)workload);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryFanRpmAverageActive(int[]? rpms, out double average)
    {
        average = 0;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            uint count = (uint)(rpms?.Length ?? 0);
            if (spanky_ai_fan_rpm_try_average_active(rpms, count, out average) == 1)
                return true;
            average = 0;
            return false;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    private const uint FanCurveAbi = 0x000D4400;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_curve_interpolate(
        double temperature, int t1, int r1, int t2, int r2,
        int t3, int r3, int t4, int r4, int fallback);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_fan_target_temperature_rpm(
        int currentRpm, double temperature, int targetC, double trendPerTick);

    internal static bool TryFanCurveInterpolate(
        double temperature, int t1, int r1, int t2, int r2,
        int t3, int r3, int t4, int r4, int fallback, out int rpm)
    {
        rpm = 0;
        if (!IsAvailable || Version < FanCurveAbi) return false;
        try
        {
            rpm = spanky_fan_curve_interpolate(
                temperature, t1, r1, t2, r2, t3, r3, t4, r4, fallback);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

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

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_cpu_load_select(double hardwarePercent, double processPercent);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_cpu_load_try_select(
        double hardwarePercent, double processPercent, byte representativeCoverage,
        out double selectedPercent, out byte source);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern double spanky_ai_cpu_load_smooth(
        double previousLoad, double rawLoad, byte previouslyInitialized,
        byte previousSource, byte currentSource);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_cpu_load_is_valid(double value);

    internal static bool TryAiCpuLoadSelect(double? hardwarePercent, double processPercent, out double selected)
    {
        selected = 0;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            selected = spanky_ai_cpu_load_select(hardwarePercent ?? double.NaN, processPercent);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiCpuLoadTrySelect(
        double? hardwarePercent, double processPercent, bool representativeNativeCoverage,
        out double selectedPercent, out AiCpuLoadSource source)
    {
        selectedPercent = 0;
        source = AiCpuLoadSource.Unknown;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            int ok = spanky_ai_cpu_load_try_select(
                hardwarePercent ?? double.NaN, processPercent,
                (byte)(representativeNativeCoverage ? 1 : 0), out double sel, out byte src);
            selectedPercent = sel;
            source = (AiCpuLoadSource)src;
            return ok == 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiCpuLoadSmooth(
        double previousLoad, double rawLoad, bool previouslyInitialized,
        AiCpuLoadSource previousSource, AiCpuLoadSource currentSource, out double smoothed)
    {
        smoothed = 0;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            smoothed = spanky_ai_cpu_load_smooth(
                previousLoad, rawLoad, (byte)(previouslyInitialized ? 1 : 0),
                (byte)previousSource, (byte)currentSource);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiCpuLoadIsValid(double value, out bool valid)
    {
        valid = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            valid = spanky_ai_cpu_load_is_valid(value) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_usable_power(double watts);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_usable_clock(double mhz);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_usable_confidence(double value);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_usable_anomaly(double value);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_usable_predicted_temperature(double value);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_usable_cpu_temperature(double value);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_adaptive_idle_is_real(double cpuPercent, byte userInputIdle);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_has_performance_demand(
        byte gameActive, double loadPercent, double packagePowerW, double clockMhz,
        double anomalyScore, int workload, double confidence);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_should_thermal_guard(
        byte gameActive, double predictedTemp10s, double loadPercent, double confidence);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_fallback_interactive_vote_gain(int workload, double cpuLoadPercent);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_power_performance_vote_gain(
        byte performanceSignal, int workload, double confidence, double loadPercent, double packagePowerW);

    internal static bool TryAiPowerUsablePower(double? watts, out bool usable)
    {
        usable = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try { usable = spanky_ai_power_usable_power(watts ?? double.NaN) == 1; return true; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPowerUsableClock(double? mhz, out bool usable)
    {
        usable = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try { usable = spanky_ai_power_usable_clock(mhz ?? double.NaN) == 1; return true; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPowerUsableConfidence(double value, out bool usable)
    {
        usable = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try { usable = spanky_ai_power_usable_confidence(value) == 1; return true; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPowerUsableAnomaly(double value, out bool usable)
    {
        usable = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try { usable = spanky_ai_power_usable_anomaly(value) == 1; return true; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPowerUsablePredictedTemperature(double value, out bool usable)
    {
        usable = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try { usable = spanky_ai_power_usable_predicted_temperature(value) == 1; return true; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPowerUsableCpuTemperature(double? value, out bool usable)
    {
        usable = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try { usable = spanky_ai_power_usable_cpu_temperature(value ?? double.NaN) == 1; return true; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiAdaptiveIdleIsReal(double cpuPercent, bool userInputIdle, out bool realIdle)
    {
        realIdle = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            realIdle = spanky_ai_adaptive_idle_is_real(cpuPercent, (byte)(userInputIdle ? 1 : 0)) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPowerHasPerformanceDemand(
        bool gameActive, double loadPercent, double? packagePowerW, double? clockMHz,
        double anomalyScore, AiWorkloadClass workload, double confidence, out bool demand)
    {
        demand = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            demand = spanky_ai_power_has_performance_demand(
                (byte)(gameActive ? 1 : 0), loadPercent, packagePowerW ?? double.NaN,
                clockMHz ?? double.NaN, anomalyScore, (int)workload, confidence) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPowerShouldThermalGuard(
        bool gameActive, double predictedTemp10s, double loadPercent, double confidence, out bool guard)
    {
        guard = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            guard = spanky_ai_power_should_thermal_guard(
                (byte)(gameActive ? 1 : 0), predictedTemp10s, loadPercent, confidence) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPowerFallbackInteractiveVoteGain(
        AiWorkloadClass workload, double cpuLoadPercent, out int gain)
    {
        gain = 0;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            gain = spanky_ai_power_fallback_interactive_vote_gain((int)workload, cpuLoadPercent);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPowerPerformanceVoteGain(
        bool performanceSignal, AiWorkloadClass workload, double confidence,
        double loadPercent, double? packagePowerW, out int gain)
    {
        gain = 0;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            gain = spanky_ai_power_performance_vote_gain(
                (byte)(performanceSignal ? 1 : 0), (int)workload, confidence,
                loadPercent, packagePowerW ?? double.NaN);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Batch 3 evidence gates (same ABI 0x000D0B00): input idle, EPP foreground
    // comparability, managed-task restore. NativeCore-only, fail closed.
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_input_idle_is_confirmed(uint nowTick, uint lastInputTick, double thresholdMs);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_foreground_is_comparable(
        long beforeHandle, int beforePid, long afterHandle, int afterPid,
        byte nativeProcessFound, [MarshalAs(UnmanagedType.LPWStr)] string? processName, double cpuPercent);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_managed_task_requires_restore(
        [MarshalAs(UnmanagedType.LPWStr)] string kind, byte managed, byte sleeping,
        byte originalTaskEnabledTrue, byte taskEnabled, byte taskRunning);

    internal static bool TryAiInputIdleIsConfirmed(uint nowTick, uint lastInputTick, TimeSpan threshold, out bool confirmed)
    {
        confirmed = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            confirmed = spanky_ai_input_idle_is_confirmed(nowTick, lastInputTick, threshold.TotalMilliseconds) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiEppForegroundIsComparable(
        long beforeHandle, int beforePid, long afterHandle, int afterPid,
        bool nativeProcessFound, string? processName, double cpuPercent, out bool comparable)
    {
        comparable = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            comparable = spanky_ai_epp_foreground_is_comparable(
                beforeHandle, beforePid, afterHandle, afterPid,
                (byte)(nativeProcessFound ? 1 : 0), processName, cpuPercent) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiManagedTaskRequiresRestore(
        string kind, bool managed, bool sleeping, bool originalTaskEnabledTrue,
        bool taskEnabled, bool taskRunning, out bool restore)
    {
        restore = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            restore = spanky_ai_managed_task_requires_restore(
                kind, (byte)(managed ? 1 : 0), (byte)(sleeping ? 1 : 0),
                (byte)(originalTaskEnabledTrue ? 1 : 0), (byte)(taskEnabled ? 1 : 0),
                (byte)(taskRunning ? 1 : 0)) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Batch 5 admission/cadence gates (same ABI 0x000D0B00): EPP window retry,
    // monotonic tweak timing, logical-core pressure streak. NativeCore-only,
    // fail closed (no retry, no elapsed admission, no queue, no streak).
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_epp_window_can_retry(
        [MarshalAs(UnmanagedType.LPWStr)] string? windowBlocker,
        int previousPhaseRetries, int previousTrialRetries);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_tweak_has_elapsed(long since, long now, long frequency, double requiredSeconds);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_tweak_may_queue(long last, long now, long frequency);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_logical_core_can_retry_provider(long failedTicks, long nowTicks);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_logical_core_next_streak(int previous, double peakPercent, double overallCpuPercent);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_logical_core_is_sustained(int streak);

    internal static bool TryAiEppWindowCanRetry(
        string? windowBlocker, int previousPhaseRetries, int previousTrialRetries, out bool canRetry)
    {
        canRetry = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            canRetry = spanky_ai_epp_window_can_retry(windowBlocker, previousPhaseRetries, previousTrialRetries) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiTweakHasElapsed(long since, long now, long frequency, TimeSpan required, out bool elapsed)
    {
        elapsed = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            elapsed = spanky_ai_tweak_has_elapsed(since, now, frequency, required.TotalSeconds) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiTweakMayQueue(long last, long now, long frequency, out bool mayQueue)
    {
        mayQueue = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            mayQueue = spanky_ai_tweak_may_queue(last, now, frequency) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiLogicalCoreCanRetryProvider(DateTime failedUtc, DateTime nowUtc, out bool canRetry)
    {
        canRetry = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            canRetry = spanky_ai_logical_core_can_retry_provider(failedUtc.Ticks, nowUtc.Ticks) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiLogicalCoreNextStreak(int previous, double? peakPercent, double overallCpuPercent, out int streak)
    {
        streak = 0;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            streak = spanky_ai_logical_core_next_streak(previous, peakPercent ?? double.NaN, overallCpuPercent);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiLogicalCoreIsSustained(int streak, out bool sustained)
    {
        sustained = false;
        if (!IsAvailable || Version < Batch3Abi) return false;
        try
        {
            sustained = spanky_ai_logical_core_is_sustained(streak) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Batch 2 AI maintenance/opportunity core (ABI 0x000D0A00). NativeCore-only:
    // every wrapper fails closed so facades never fall back to managed logic.
    private const uint AiMaintenanceAbi = 0x000D0A00;
    private const byte DtKindNull = 255;

    // Mirrors native AiItemEvidence (repr(C), 128 bytes). Null text fields mean
    // an absent journal string; DateTime kind 255 means null; NaN RamMiB means
    // no observed RAM benefit. Present=0 marks a missing dictionary entry.
    [StructLayout(LayoutKind.Sequential)]
    internal struct AiItemEvidence
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string? Kind;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Id;
        [MarshalAs(UnmanagedType.LPWStr)] public string? BlockedReason;
        [MarshalAs(UnmanagedType.LPWStr)] public string? LastAction;
        [MarshalAs(UnmanagedType.LPWStr)] public string? PendingMutation;
        public double BenefitAbs;
        public double BenefitPercent;
        public double RamMiB;
        public long ProofTicks;
        public long CooldownTicks;
        public long FeatUseTicks;
        public long FeatObsTicks;
        public byte ProofKind;
        public byte CooldownKind;
        public byte FeatUseKind;
        public byte FeatObsKind;
        public byte Managed;
        public byte Sleeping;
        public byte PerformanceVerified;
        public byte Present;
        public int FeatureUsage;
        public int Rollbacks;
        public int FailedTrials;
        public int VerificationSamples;
        public int FeatureObservationSamples;
    }

    internal static AiItemEvidence ToEvidence(AiSystemRuntimeItemState state)
    {
        EncodeDateTime(state.LastBenefitVerifiedUtc, out long proofTicks, out byte proofKind);
        EncodeDateTime(state.CooldownUntilUtc, out long cooldownTicks, out byte cooldownKind);
        EncodeDateTime(state.FeatureLastConfirmedUseUtc, out long useTicks, out byte useKind);
        EncodeDateTime(state.FeatureLastObservedUtc, out long obsTicks, out byte obsKind);
        return new AiItemEvidence
        {
            Kind = state.Kind,
            Id = state.Id,
            BlockedReason = state.BlockedReason,
            LastAction = state.LastAction,
            PendingMutation = state.PendingMutation,
            BenefitAbs = state.LastVerifiedBenefitAbsolute,
            BenefitPercent = state.LastVerifiedBenefitPercent,
            RamMiB = state.LastVerifiedAvailableRamBenefitMiB ?? double.NaN,
            ProofTicks = proofTicks,
            CooldownTicks = cooldownTicks,
            FeatUseTicks = useTicks,
            FeatObsTicks = obsTicks,
            ProofKind = proofKind,
            CooldownKind = cooldownKind,
            FeatUseKind = useKind,
            FeatObsKind = obsKind,
            Managed = (byte)(state.Managed ? 1 : 0),
            Sleeping = (byte)(state.Sleeping ? 1 : 0),
            PerformanceVerified = (byte)(state.PerformanceVerified ? 1 : 0),
            Present = 1,
            FeatureUsage = (int)state.FeatureObservedUsage,
            Rollbacks = state.Rollbacks,
            FailedTrials = state.FailedBenefitTrials,
            VerificationSamples = state.VerificationSamples,
            FeatureObservationSamples = state.FeatureObservationSamples,
        };
    }

    internal static void EncodeDateTime(DateTime? value, out long ticks, out byte kind)
    {
        if (value is DateTime dt)
        {
            ticks = dt.Ticks;
            kind = (byte)dt.Kind;
        }
        else
        {
            ticks = 0;
            kind = DtKindNull;
        }
    }

    internal static DateTime? DecodeDateTime(byte present, long ticks, byte kind) =>
        present != 0 && kind <= 2 ? new DateTime(ticks, (DateTimeKind)kind) : null;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_observation_seconds(
        int configured, [MarshalAs(UnmanagedType.LPWStr)] string? kind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_candidate_observation_seconds(
        int configured, [MarshalAs(UnmanagedType.LPWStr)] string? kind,
        ref AiItemEvidence evidence, long nowTicks, byte nowKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern long spanky_ai_discovery_interval_ticks(
        [MarshalAs(UnmanagedType.LPWStr)] string? kind, double lastScanMs);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_window_status(
        byte enabled, byte backgroundWorkload, byte quietCpuComparable,
        byte smoothnessAllowed, byte decisionAllowed, byte pendingAba,
        byte stablePressure, byte telemetryFresh, byte recoveryPending, byte realIdle,
        [MarshalAs(UnmanagedType.LPWStr)] string? engineReason);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_next_quiet_epoch_start(
        byte prevPresent, long prevTicks, byte prevKind,
        [In] long[] ticks, [In] byte[] kinds, [In] double[] loads, uint count,
        byte comparable, long nowTicks, byte nowKind, out long outTicks, out byte outKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_candidate_observation_start(
        long nowTicks, byte nowKind, long epochTicks, byte epochKind,
        byte prevPresent, long prevTicks, byte prevKind,
        int configured, [MarshalAs(UnmanagedType.LPWStr)] string? kind,
        ref AiItemEvidence evidence, out long outTicks, out byte outKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_has_recent_proven_benefit(
        ref AiItemEvidence evidence, long nowTicks, byte nowKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ordered_indices(
        [MarshalAs(UnmanagedType.LPWStr)] string? kind,
        [In, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] string?[] ids,
        uint count, int rotationCursor, [In] AiItemEvidence[] evidence,
        long nowTicks, byte nowKind, [Out] int[] outOrder);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_index_at(int cursor, int offset, int count);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_next_cursor(int cursor, int count);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_next_failure_count(int current);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern long spanky_ai_retry_cooldown_ticks(int failureCount);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_rollbacks_after_restore(int previous, byte externallyNeeded);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern long spanky_ai_restore_cooldown_ticks(int rollbackCount, byte externallyNeeded);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_should_defer_for_cooldown(
        ref AiItemEvidence evidence, long nowTicks, byte nowKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_is_measured_no_benefit(
        byte ready, byte accepted, [MarshalAs(UnmanagedType.LPWStr)] string? reason);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_after_restore_evidence(
        byte externallyNeeded, double abs, double percent,
        byte ramPresent, double ram, byte proofPresent, long proofTicks, byte proofKind,
        out double outAbs, out double outPercent, out byte outRamPresent, out double outRam,
        out byte outProofPresent, out long outProofTicks, out byte outProofKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_blocked_classify(
        [MarshalAs(UnmanagedType.LPWStr)] string? reason);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_requires_manual_recovery(
        [MarshalAs(UnmanagedType.LPWStr)] string? reason);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_is_passive_observation([In] ref AiItemEvidence evidence);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_counts_as_blocked([In] ref AiItemEvidence evidence);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_blocked_count(
        [In] AiItemEvidence[] evidence, uint count,
        out int protectedItems, out int unavailable, out int other,
        out int observed, out int recentlyUsed, out int candidates, out int unreadable);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_has_recent_demand(
        ref AiItemEvidence evidence, long nowTicks, byte nowKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_last_confirmed_use(
        byte priorPresent, long priorTicks, byte priorKind, int currentUsage,
        long nowTicks, byte nowKind, out byte outPresent, out long outTicks, out byte outKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_effective_usage(
        int currentUsage, byte lastPresent, long lastTicks, byte lastKind,
        long nowTicks, byte nowKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_observation_was_recently_activated(
        byte prevPresent, long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, byte wasRunning, byte running, long nowTicks, byte nowKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_observation_was_recently_started(
        byte prevPresent, long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, byte wasRunning, int liveStatus, long nowTicks, byte nowKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_observation_next(
        byte prevPresent, long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, byte wasRunning, long nowTicks, byte nowKind, byte running,
        out long outFirstTicks, out byte outFirstKind, out long outLastTicks, out byte outLastKind,
        out int outSamples, out byte outWasRunning);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_has_long_stopped_observation(
        long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, byte wasRunning, long nowTicks);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_probe_due(
        byte lastPresent, long lastTicks, byte lastKind, long nowTicks, byte nowKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_probe_must_refresh(
        byte deviceProbeDue, byte prevPresent, long prevFirstTicks, long prevLastTicks,
        int prevSamples, byte prevWasRunning,
        long nextFirstTicks, long nextLastTicks, int nextSamples, byte nextWasRunning);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_credible_ram_benefit(byte present, double value);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_sample_mean_consistent(
        double mean, int count, double minimum, double maximum);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_passive_ram_evaluate(
        byte baselinePresent, double baseline,
        int candCount, double candTotal, byte candMinPresent, double candMin,
        byte candMaxPresent, double candMax,
        int refCount, double refTotal, byte refMinPresent, double refMin,
        byte refMaxPresent, double refMax,
        out byte confirmed, out double benefit, out int reason);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_passive_ram_regression(
        byte baselinePresent, double baseline,
        int candCount, double candTotal, byte candMinPresent, double candMin,
        byte candMaxPresent, double candMax,
        int refCount, double refTotal, byte refMinPresent, double refMin,
        byte refMaxPresent, double refMax,
        out byte confirmed, out double lost, out int reason);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_ram_outweighs_cpu(
        byte ready, byte accepted, byte regressionConfirmed);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_dangerous_after_applying(
        byte present, long updatedTicks, byte updatedKind,
        double cpu, double usedRam, double freeRam,
        [MarshalAs(UnmanagedType.LPWStr)] string? state,
        byte diskBusyPresent, double diskBusy, byte diskLatencyPresent, double diskLatency,
        int coreSamples, byte peakPresent, double peak, long nowTicks, byte nowKind);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_fresh_available_mib(
        byte present, long updatedTicks, byte updatedKind,
        double cpu, double usedRam, double freeRam,
        [MarshalAs(UnmanagedType.LPWStr)] string? state, byte gameActive,
        byte diskBusyPresent, double diskBusy, byte diskLatencyPresent, double diskLatency,
        int coreSamples, byte peakPresent, double peak,
        byte prevPresent, long prevTicks, byte prevKind,
        byte phasePresent, long phaseTicks, byte phaseKind,
        long nowTicks, byte nowKind, out double mib);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_credible_cpu_proof(double abs, double percent);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_measured_evaluate(
        [In] AiItemEvidence[] evidence, uint count, long nowTicks, byte nowKind,
        byte includeCounts, [MarshalAs(UnmanagedType.LPWStr)] string? previousTarget,
        out int active, out int recent, out double pp, out double percent,
        out byte targetReuse, [Out] byte[] targetBuffer, uint targetCap, out uint targetLen,
        out byte datePresent, out long dateTicks, out byte dateKind,
        out byte ramPresent, out double ram,
        out int managed, out int sleeping, out int blocked,
        out int managedServices, out int managedTasks, out int managedDrivers);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_ai_workload_resolve(
        byte statusPresent, long updatedTicks, byte updatedKind, byte gameActive,
        [MarshalAs(UnmanagedType.LPWStr)] string? workload, byte statusRealIdle,
        int foregroundPid, long foregroundHwnd,
        [MarshalAs(UnmanagedType.LPWStr)] string? foregroundProcess,
        double topCpuPercent, long cpuObservedTicks, byte cpuObservedKind,
        byte realIdle, double loadPercent, long nowTicks, byte nowKind, out int workloadOut);

    internal static bool TryAiObservationSeconds(int configured, string? kind, out int seconds)
    {
        seconds = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_observation_seconds(configured, kind);
            if (result <= 0) return false;
            seconds = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiCandidateObservationSeconds(
        int configured, string? kind, AiItemEvidence evidence,
        long nowTicks, byte nowKind, out int seconds)
    {
        seconds = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_candidate_observation_seconds(
                configured, kind, ref evidence, nowTicks, nowKind);
            if (result <= 0) return false;
            seconds = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiDiscoveryIntervalTicks(string? kind, double lastScanMs, out long ticks)
    {
        ticks = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            long result = spanky_ai_discovery_interval_ticks(kind, lastScanMs);
            if (result <= 0) return false;
            ticks = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiWindowStatus(
        bool enabled, bool backgroundWorkload, bool quietCpuComparable,
        bool smoothnessAllowed, bool decisionAllowed, bool pendingAba,
        bool stablePressure, bool telemetryFresh, bool recoveryPending, bool realIdle,
        string? engineReason, out int code)
    {
        code = 11;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_window_status(
                (byte)(enabled ? 1 : 0), (byte)(backgroundWorkload ? 1 : 0),
                (byte)(quietCpuComparable ? 1 : 0), (byte)(smoothnessAllowed ? 1 : 0),
                (byte)(decisionAllowed ? 1 : 0), (byte)(pendingAba ? 1 : 0),
                (byte)(stablePressure ? 1 : 0), (byte)(telemetryFresh ? 1 : 0),
                (byte)(recoveryPending ? 1 : 0), (byte)(realIdle ? 1 : 0), engineReason);
            if (result is < 0 or > 13) return false;
            code = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiNextQuietEpochStart(
        DateTime? previousStartUtc, long[] ticks, byte[] kinds, double[] loads, int count,
        bool comparable, long nowTicks, byte nowKind, out DateTime? start)
    {
        start = null;
        if (count is < 0 or > 4096 || ticks.Length != count ||
            kinds.Length != count || loads.Length != count ||
            !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        EncodeDateTime(previousStartUtc, out long prevTicks, out byte prevKind);
        try
        {
            int result = spanky_ai_next_quiet_epoch_start(
                (byte)(previousStartUtc.HasValue ? 1 : 0), prevTicks, prevKind,
                ticks, kinds, loads, (uint)count, (byte)(comparable ? 1 : 0),
                nowTicks, nowKind, out long outTicks, out byte outKind);
            if (result is < 0 or > 2) return false;
            if (result == 0) return true;
            if (outKind > 2) return false;
            start = new DateTime(outTicks, (DateTimeKind)outKind);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiCandidateObservationStart(
        long nowTicks, byte nowKind, long epochTicks, byte epochKind,
        DateTime? previousStartUtc, int configured, string? kind, AiItemEvidence evidence,
        out long outTicks, out byte outKind)
    {
        outTicks = nowTicks; outKind = nowKind;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        EncodeDateTime(previousStartUtc, out long prevTicks, out byte prevKind);
        try
        {
            if (spanky_ai_candidate_observation_start(
                    nowTicks, nowKind, epochTicks, epochKind,
                    (byte)(previousStartUtc.HasValue ? 1 : 0), prevTicks, prevKind,
                    configured, kind, ref evidence, out long ticks, out byte kindOut) != 0)
                return false;
            if (kindOut > 2) return false;
            outTicks = ticks; outKind = kindOut;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiHasRecentProvenBenefit(
        AiItemEvidence evidence, long nowTicks, byte nowKind, out bool proven)
    {
        proven = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_has_recent_proven_benefit(ref evidence, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            proven = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiOrderedIndices(
        string? kind, string?[] ids, int count, int rotationCursor,
        AiItemEvidence[] evidence, long nowTicks, byte nowKind, int[] order)
    {
        if (count is < 0 or > 4096 || ids.Length != count ||
            evidence.Length != count || order.Length != count ||
            !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        try
        {
            // Empty managed arrays may marshal as NULL; native skips them at
            // count 0 but a valid pointer keeps the slice contract explicit.
            string?[] nativeIds = count == 0 ? new string?[1] : ids;
            AiItemEvidence[] nativeEvs = count == 0 ? new AiItemEvidence[1] : evidence;
            if (spanky_ai_ordered_indices(
                    kind, nativeIds, (uint)count, rotationCursor, nativeEvs,
                    nowTicks, nowKind, order) != 0)
                return false;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiIndexAt(int cursor, int offset, int count, out int index)
    {
        index = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            index = spanky_ai_index_at(cursor, offset, count);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiNextCursor(int cursor, int count, out int next)
    {
        next = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            next = spanky_ai_next_cursor(cursor, count);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiNextFailureCount(int current, out int next)
    {
        next = current >= 3 ? 3 : Math.Max(0, current);
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            next = spanky_ai_next_failure_count(current);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiRetryCooldownTicks(int failureCount, out long ticks)
    {
        ticks = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            long result = spanky_ai_retry_cooldown_ticks(failureCount);
            if (result <= 0) return false;
            ticks = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiRollbacksAfterRestore(int previous, bool externallyNeeded, out int rollbacks)
    {
        rollbacks = Math.Max(0, previous);
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_rollbacks_after_restore(previous, (byte)(externallyNeeded ? 1 : 0));
            if (result < 0) return false;
            rollbacks = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiRestoreCooldownTicks(int rollbackCount, bool externallyNeeded, out long ticks)
    {
        ticks = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            long result = spanky_ai_restore_cooldown_ticks(rollbackCount, (byte)(externallyNeeded ? 1 : 0));
            if (result <= 0) return false;
            ticks = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiShouldDeferForCooldown(
        AiItemEvidence evidence, long nowTicks, byte nowKind, out bool defer)
    {
        defer = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_should_defer_for_cooldown(ref evidence, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            defer = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiIsMeasuredNoBenefit(
        bool ready, bool accepted, string? reason, out bool noBenefit)
    {
        noBenefit = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_is_measured_no_benefit(
                (byte)(ready ? 1 : 0), (byte)(accepted ? 1 : 0), reason);
            if (result is < 0 or > 1) return false;
            noBenefit = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiAfterRestoreEvidence(
        bool externallyNeeded, double abs, double percent,
        double? ramMiB, DateTime? proofUtc,
        out double outAbs, out double outPercent, out double? outRam, out DateTime? outProof)
    {
        outAbs = abs; outPercent = percent; outRam = ramMiB; outProof = proofUtc;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        EncodeDateTime(proofUtc, out long proofTicks, out byte proofKind);
        try
        {
            if (spanky_ai_after_restore_evidence(
                    (byte)(externallyNeeded ? 1 : 0), abs, percent,
                    (byte)(ramMiB.HasValue ? 1 : 0), ramMiB ?? 0,
                    (byte)(proofUtc.HasValue ? 1 : 0), proofTicks, proofKind,
                    out double newAbs, out double newPercent, out byte newRamPresent,
                    out double newRam, out byte newProofPresent, out long newProofTicks,
                    out byte newProofKind) != 0)
                return false;
            outAbs = newAbs; outPercent = newPercent;
            outRam = newRamPresent != 0 ? newRam : null;
            outProof = DecodeDateTime(newProofPresent, newProofTicks, newProofKind);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiBlockedClassify(string? reason, out int category)
    {
        category = 4;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_blocked_classify(reason);
            if (result is < 0 or > 4) return false;
            category = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiRequiresManualRecovery(string? reason, out bool required)
    {
        required = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_requires_manual_recovery(reason);
            if (result is < 0 or > 1) return false;
            required = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiIsPassiveObservation(AiItemEvidence evidence, out bool passive)
    {
        passive = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_is_passive_observation(ref evidence);
            if (result is < 0 or > 1) return false;
            passive = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiCountsAsBlocked(AiItemEvidence evidence, out bool blocked)
    {
        blocked = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_counts_as_blocked(ref evidence);
            if (result is < 0 or > 1) return false;
            blocked = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiBlockedCount(
        AiItemEvidence[] evidence, int count,
        out int protectedItems, out int unavailable, out int other,
        out int observed, out int recentlyUsed, out int candidates, out int unreadable)
    {
        protectedItems = 0; unavailable = 0; other = 0;
        observed = 0; recentlyUsed = 0; candidates = 0; unreadable = 0;
        if (count is < 0 or > 4096 || evidence.Length != count ||
            !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        try
        {
            AiItemEvidence[] nativeEvs = count == 0 ? new AiItemEvidence[1] : evidence;
            if (spanky_ai_blocked_count(
                    nativeEvs, (uint)count, out int prot, out int unav, out int oth,
                    out int obs, out int recent, out int cand, out int unread) != 0)
                return false;
            protectedItems = prot; unavailable = unav; other = oth;
            observed = obs; recentlyUsed = recent; candidates = cand; unreadable = unread;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiHasRecentDemand(
        AiItemEvidence evidence, long nowTicks, byte nowKind, out bool demand)
    {
        demand = true;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_has_recent_demand(ref evidence, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            demand = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiLastConfirmedUse(
        DateTime? priorUtc, int currentUsage, long nowTicks, byte nowKind, out DateTime? use)
    {
        use = priorUtc;
        if (currentUsage is < 0 or > 2 || !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        EncodeDateTime(priorUtc, out long priorTicks, out byte priorKind);
        try
        {
            if (spanky_ai_last_confirmed_use(
                    (byte)(priorUtc.HasValue ? 1 : 0), priorTicks, priorKind, currentUsage,
                    nowTicks, nowKind, out byte present, out long ticks, out byte kind) != 0)
                return false;
            use = DecodeDateTime(present, ticks, kind);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiEffectiveUsage(
        int currentUsage, DateTime? lastUsedUtc, long nowTicks, byte nowKind, out int usage)
    {
        usage = currentUsage;
        if (currentUsage is < 0 or > 2 || !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        EncodeDateTime(lastUsedUtc, out long lastTicks, out byte lastKind);
        try
        {
            int result = spanky_ai_effective_usage(
                currentUsage, (byte)(lastUsedUtc.HasValue ? 1 : 0), lastTicks, lastKind,
                nowTicks, nowKind);
            if (result is < 0 or > 2) return false;
            usage = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiObservationWasRecentlyActivated(
        bool prevPresent, long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, bool wasRunning, bool running, long nowTicks, byte nowKind, out bool activated)
    {
        activated = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_observation_was_recently_activated(
                (byte)(prevPresent ? 1 : 0), firstTicks, firstKind, lastTicks, lastKind,
                samples, (byte)(wasRunning ? 1 : 0), (byte)(running ? 1 : 0), nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            activated = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiObservationWasRecentlyStarted(
        bool prevPresent, long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, bool wasRunning, int liveStatus, long nowTicks, byte nowKind, out bool started)
    {
        started = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_observation_was_recently_started(
                (byte)(prevPresent ? 1 : 0), firstTicks, firstKind, lastTicks, lastKind,
                samples, (byte)(wasRunning ? 1 : 0), liveStatus, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            started = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiObservationNext(
        bool prevPresent, long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, bool wasRunning, long nowTicks, byte nowKind, bool running,
        out long outFirstTicks, out byte outFirstKind, out long outLastTicks, out byte outLastKind,
        out int outSamples, out bool outWasRunning)
    {
        outFirstTicks = nowTicks; outFirstKind = nowKind;
        outLastTicks = nowTicks; outLastKind = nowKind;
        outSamples = 1; outWasRunning = running;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            if (spanky_ai_observation_next(
                    (byte)(prevPresent ? 1 : 0), firstTicks, firstKind, lastTicks, lastKind,
                    samples, (byte)(wasRunning ? 1 : 0), nowTicks, nowKind, (byte)(running ? 1 : 0),
                    out long first, out byte firstKindOut, out long last, out byte lastKindOut,
                    out int samplesOut, out byte wasRunningOut) != 0)
                return false;
            if (firstKindOut > 2 || lastKindOut > 2) return false;
            outFirstTicks = first; outFirstKind = firstKindOut;
            outLastTicks = last; outLastKind = lastKindOut;
            outSamples = samplesOut; outWasRunning = wasRunningOut != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiHasLongStoppedObservation(
        long firstTicks, byte firstKind, long lastTicks, byte lastKind,
        int samples, bool wasRunning, long nowTicks, out bool longStopped)
    {
        longStopped = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_has_long_stopped_observation(
                firstTicks, firstKind, lastTicks, lastKind, samples,
                (byte)(wasRunning ? 1 : 0), nowTicks);
            if (result is < 0 or > 1) return false;
            longStopped = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiProbeDue(
        DateTime? lastProbeUtc, long nowTicks, byte nowKind, out bool due)
    {
        due = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        EncodeDateTime(lastProbeUtc, out long lastTicks, out byte lastKind);
        try
        {
            int result = spanky_ai_probe_due(
                (byte)(lastProbeUtc.HasValue ? 1 : 0), lastTicks, lastKind, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            due = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiProbeMustRefresh(
        bool deviceProbeDue, bool prevPresent, long prevFirstTicks, long prevLastTicks,
        int prevSamples, bool prevWasRunning,
        long nextFirstTicks, long nextLastTicks, int nextSamples, bool nextWasRunning,
        out bool refresh)
    {
        refresh = true;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_probe_must_refresh(
                (byte)(deviceProbeDue ? 1 : 0), (byte)(prevPresent ? 1 : 0),
                prevFirstTicks, prevLastTicks, prevSamples, (byte)(prevWasRunning ? 1 : 0),
                nextFirstTicks, nextLastTicks, nextSamples, (byte)(nextWasRunning ? 1 : 0));
            if (result is < 0 or > 1) return false;
            refresh = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiCredibleRamBenefit(double? value, out bool credible)
    {
        credible = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_credible_ram_benefit(
                (byte)(value.HasValue ? 1 : 0), value ?? 0);
            if (result is < 0 or > 1) return false;
            credible = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiSampleMeanConsistent(
        double mean, int count, double minimum, double maximum, out bool consistent)
    {
        consistent = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_sample_mean_consistent(mean, count, minimum, maximum);
            if (result is < 0 or > 1) return false;
            consistent = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPassiveRamEvaluate(
        double? baselineMiB,
        int candidateCount, double candidateTotalMiB, double? candidateMinMiB, double? candidateMaxMiB,
        int referenceCount, double referenceTotalMiB, double? referenceMinMiB, double? referenceMaxMiB,
        out bool confirmed, out double benefitMiB, out int reason)
    {
        confirmed = false; benefitMiB = 0; reason = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            if (spanky_ai_passive_ram_evaluate(
                    (byte)(baselineMiB.HasValue ? 1 : 0), baselineMiB ?? 0,
                    candidateCount, candidateTotalMiB,
                    (byte)(candidateMinMiB.HasValue ? 1 : 0), candidateMinMiB ?? 0,
                    (byte)(candidateMaxMiB.HasValue ? 1 : 0), candidateMaxMiB ?? 0,
                    referenceCount, referenceTotalMiB,
                    (byte)(referenceMinMiB.HasValue ? 1 : 0), referenceMinMiB ?? 0,
                    (byte)(referenceMaxMiB.HasValue ? 1 : 0), referenceMaxMiB ?? 0,
                    out byte confirmedOut, out double benefit, out int reasonOut) != 0)
                return false;
            if (reasonOut is < 0 or > 5) return false;
            confirmed = confirmedOut != 0; benefitMiB = benefit; reason = reasonOut;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiPassiveRamRegression(
        double? baselineMiB,
        int candidateCount, double candidateTotalMiB, double? candidateMinMiB, double? candidateMaxMiB,
        int referenceCount, double referenceTotalMiB, double? referenceMinMiB, double? referenceMaxMiB,
        out bool confirmed, out double lostMiB, out int reason)
    {
        confirmed = false; lostMiB = 0; reason = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            if (spanky_ai_passive_ram_regression(
                    (byte)(baselineMiB.HasValue ? 1 : 0), baselineMiB ?? 0,
                    candidateCount, candidateTotalMiB,
                    (byte)(candidateMinMiB.HasValue ? 1 : 0), candidateMinMiB ?? 0,
                    (byte)(candidateMaxMiB.HasValue ? 1 : 0), candidateMaxMiB ?? 0,
                    referenceCount, referenceTotalMiB,
                    (byte)(referenceMinMiB.HasValue ? 1 : 0), referenceMinMiB ?? 0,
                    (byte)(referenceMaxMiB.HasValue ? 1 : 0), referenceMaxMiB ?? 0,
                    out byte confirmedOut, out double lost, out int reasonOut) != 0)
                return false;
            if (reasonOut is < 0 or > 3) return false;
            confirmed = confirmedOut != 0; lostMiB = lost; reason = reasonOut;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiRamOutweighsCpu(
        bool ready, bool accepted, bool regressionConfirmed, out bool outweighs)
    {
        outweighs = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_ram_outweighs_cpu(
                (byte)(ready ? 1 : 0), (byte)(accepted ? 1 : 0), (byte)(regressionConfirmed ? 1 : 0));
            if (result is < 0 or > 1) return false;
            outweighs = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiDangerousAfterApplying(
        bool present, long updatedTicks, byte updatedKind,
        double cpu, double usedRam, double freeRam, string? state,
        bool diskBusyPresent, double diskBusy, bool diskLatencyPresent, double diskLatency,
        int coreSamples, bool peakPresent, double peak, long nowTicks, byte nowKind,
        out bool dangerous)
    {
        dangerous = true;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_dangerous_after_applying(
                (byte)(present ? 1 : 0), updatedTicks, updatedKind, cpu, usedRam, freeRam, state,
                (byte)(diskBusyPresent ? 1 : 0), diskBusy,
                (byte)(diskLatencyPresent ? 1 : 0), diskLatency,
                coreSamples, (byte)(peakPresent ? 1 : 0), peak, nowTicks, nowKind);
            if (result is < 0 or > 1) return false;
            dangerous = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiFreshAvailableMiB(
        bool present, long updatedTicks, byte updatedKind,
        double cpu, double usedRam, double freeRam, string? state, bool gameActive,
        bool diskBusyPresent, double diskBusy, bool diskLatencyPresent, double diskLatency,
        int coreSamples, bool peakPresent, double peak,
        DateTime? previousSampleUtc, DateTime? phaseStartedUtc,
        long nowTicks, byte nowKind, out double? mib)
    {
        mib = null;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        EncodeDateTime(previousSampleUtc, out long prevTicks, out byte prevKind);
        EncodeDateTime(phaseStartedUtc, out long phaseTicks, out byte phaseKind);
        try
        {
            int result = spanky_ai_fresh_available_mib(
                (byte)(present ? 1 : 0), updatedTicks, updatedKind, cpu, usedRam, freeRam,
                state, (byte)(gameActive ? 1 : 0),
                (byte)(diskBusyPresent ? 1 : 0), diskBusy,
                (byte)(diskLatencyPresent ? 1 : 0), diskLatency,
                coreSamples, (byte)(peakPresent ? 1 : 0), peak,
                (byte)(previousSampleUtc.HasValue ? 1 : 0), prevTicks, prevKind,
                (byte)(phaseStartedUtc.HasValue ? 1 : 0), phaseTicks, phaseKind,
                nowTicks, nowKind, out double value);
            if (result is < 0 or > 1) return false;
            if (result == 1) mib = value;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiCredibleCpuProof(double abs, double percent, out bool credible)
    {
        credible = false;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            int result = spanky_ai_credible_cpu_proof(abs, percent);
            if (result is < 0 or > 1) return false;
            credible = result == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal readonly record struct AiMeasuredResult(
        int Active, int Recent, double Pp, double Percent,
        string Target, bool TargetReuse, DateTime? VerifiedUtc, double? RamMiB,
        int Managed, int Sleeping, int Blocked,
        int ManagedServices, int ManagedTasks, int ManagedDrivers);

    internal static bool TryAiMeasuredEvaluate(
        AiItemEvidence[] evidence, int count, long nowTicks, byte nowKind,
        bool includeCounts, string? previousTarget, out AiMeasuredResult result)
    {
        result = default;
        if (count is < 0 or > 4096 || evidence.Length != count ||
            !IsAvailable || Version < AiMaintenanceAbi)
            return false;
        try
        {
            AiItemEvidence[] nativeEvs = count == 0 ? new AiItemEvidence[1] : evidence;
            byte[] targetBuffer = new byte[16384];
            if (spanky_ai_measured_evaluate(
                    nativeEvs, (uint)count, nowTicks, nowKind, (byte)(includeCounts ? 1 : 0),
                    previousTarget, out int active, out int recent, out double pp, out double percent,
                    out byte reuse, targetBuffer, (uint)(targetBuffer.Length / 2), out uint targetLen,
                    out byte datePresent, out long dateTicks, out byte dateKind,
                    out byte ramPresent, out double ram,
                    out int managed, out int sleeping, out int blocked,
                    out int managedServices, out int managedTasks, out int managedDrivers) != 0)
                return false;
            string target = reuse != 0
                ? previousTarget ?? string.Empty
                : Encoding.Unicode.GetString(targetBuffer, 0, (int)targetLen * 2);
            result = new AiMeasuredResult(
                active, recent, pp, percent, target, reuse != 0,
                DecodeDateTime(datePresent, dateTicks, dateKind),
                ramPresent != 0 ? ram : null,
                managed, sleeping, blocked, managedServices, managedTasks, managedDrivers);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryAiWorkloadResolve(
        bool statusPresent, long updatedTicks, byte updatedKind, bool gameActive,
        string? workload, bool statusRealIdle, int foregroundPid, long foregroundHwnd,
        string? foregroundProcess, double topCpuPercent, long cpuObservedTicks, byte cpuObservedKind,
        bool realIdle, double loadPercent, long nowTicks, byte nowKind, out int resolved)
    {
        resolved = 0;
        if (!IsAvailable || Version < AiMaintenanceAbi) return false;
        try
        {
            if (spanky_ai_workload_resolve(
                    (byte)(statusPresent ? 1 : 0), updatedTicks, updatedKind,
                    (byte)(gameActive ? 1 : 0), workload, (byte)(statusRealIdle ? 1 : 0),
                    foregroundPid, foregroundHwnd, foregroundProcess, topCpuPercent,
                    cpuObservedTicks, cpuObservedKind, (byte)(realIdle ? 1 : 0), loadPercent,
                    nowTicks, nowKind, out int workloadOut) != 0)
                return false;
            resolved = workloadOut;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Display texts shared with native ai_maintenance.rs window-status codes.
    internal static string AiWindowStatusText(int code) => code switch
    {
        0 => "OFF: AI disabled",
        1 => "RECOVER: interrupted AI changes",
        2 => "VERIFY: current A/B/A trial",
        3 => "WAIT: fresh CPU/workload telemetry",
        4 => "ACTIVE: foreground monitoring; changes protected",
        5 => "WAIT: quiet CPU evidence",
        6 => "WAIT: memory/CPU/disk recovery",
        7 => "ACTIVE: background monitoring; changes protected",
        8 => "WAIT: another performance experiment",
        9 => "WAIT: fresh trustworthy AI decision",
        10 => "WAIT: AI self-health telemetry",
        12 => "WAIT: stable 2-minute baseline",
        13 => "READY: safe measurable background candidate scan",
        _ => "WAIT: workload confidence",
    };

    internal static string AiRamEvaluateReasonText(int code) => code switch
    {
        1 => "invalid or arithmetically impossible memory-sample mean",
        2 => "physical-memory samples vary too much",
        3 => "restored reference RAM did not recover",
        4 => "physical-memory difference is not conclusive",
        5 => "observed available physical RAM in this A/B/A trial (not permanently freed RAM)",
        _ => "missing, duplicate or invalid physical-memory snapshots",
    };

    internal static string AiRamRegressionReasonText(int code) => code switch
    {
        1 => "unstable or non-restored RAM evidence",
        2 => "no confirmed material RAM regression",
        3 => "candidate has substantially less available physical RAM than restored reference",
        _ => "incomplete RAM evidence",
    };

    public static bool IsAvailable
    {
        get
        {
            if (_available.HasValue) return _available.Value;
            try { _available = spanky_native_version() >= 0x000D0700; }
            catch (DllNotFoundException) { _available = false; }
            catch (EntryPointNotFoundException) { _available = false; }
            catch (BadImageFormatException) { _available = false; }
            return _available.Value;
        }
    }

    // The loaded native module cannot change ABI during this process.
    public static uint Version => IsAvailable ? _version ??= spanky_native_version() : 0;

    public static bool TryGetActivePowerScheme(out Guid guid)
    {
        guid = default;
        if (!IsAvailable) return false;
        try { return spanky_get_active_power_scheme(out guid) == 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    private static int _activeSchemeNameHint = 4 * 1024;

    public static bool TryGetActivePowerSchemeName(out string name)
    {
        name = string.Empty;
        if (!IsAvailable) return false;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_active_power_scheme_name_utf8,
                    ref _activeSchemeNameHint, 64 * 1024, out byte[] bytes))
                return false;
            string text = Encoding.UTF8.GetString(bytes).TrimEnd('\0');
            if (text.Length == 0 || text.Contains('\t') || text.Contains('\n')) return false;
            name = text;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TrySetActivePowerScheme(Guid guid)
    {
        if (!IsAvailable) return false;
        try { return spanky_set_active_power_scheme(ref guid) == 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TryReadAcPowerValueIndex(
        Guid scheme, Guid subgroup, Guid setting, out uint value)
    {
        value = 0;
        if (!IsAvailable) return false;
        try { return spanky_read_ac_power_value_index(ref scheme, ref subgroup, ref setting, out value) == 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // The mutating entry points arrived together in ABI 0x000D2600. An older core
    // simply keeps the tool path it always used, so no call site needs a version
    // test of its own.
    private const uint MutationAbi = 0x000D2600;

    /// Writes the AC value index of one setting of one scheme, the API behind
    /// `powercfg /setacvalueindex`. `code` is the HRESULT; the caller still reads
    /// the value back, exactly as it did after the tool ran.
    public static bool TryWriteAcPowerValueIndex(
        Guid scheme, Guid subgroup, Guid setting, uint value, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_write_ac_power_value_index(ref scheme, ref subgroup, ref setting, value);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Writes against the active scheme, which is the only thing the alias
    /// `SCHEME_CURRENT` selects.
    public static bool TryWriteActiveSchemeAcValueIndex(
        Guid subgroup, Guid setting, uint value, out int code)
    {
        code = 0;
        if (!TryGetActivePowerScheme(out Guid scheme)) return false;
        return TryWriteAcPowerValueIndex(scheme, subgroup, setting, value, out code);
    }

    /// Creates a copy of a power scheme and reports its new GUID, the API behind
    /// `powercfg /duplicatescheme`.
    public static bool TryDuplicatePowerScheme(Guid source, out Guid created, out int code)
    {
        created = Guid.Empty;
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_duplicate_power_scheme(ref source, out created);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Removes a power scheme, the API behind `powercfg /delete`. Windows refuses
    /// the active scheme, so the caller activates its replacement first.
    public static bool TryDeletePowerScheme(Guid guid, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_delete_power_scheme(ref guid);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Empties the DNS resolver cache, the whole of what `ipconfig /flushdns`
    /// does, without a process and without a localized message to parse.
    public static bool TryFlushDnsCache(out int code)
    {
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_flush_dns_cache();
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryGetTcpGlobalState(out int rss, out int autoTuning, out int ecn)
    {
        rss = -1;
        autoTuning = -1;
        ecn = -1;
        if (!IsAvailable || Version < TcpGlobalAbi) return false;
        try
        {
            int result = spanky_get_tcp_global_state(out rss, out autoTuning, out ecn);
            return result == 0 && rss is >= 0 and <= 1 &&
                   autoTuning is >= 0 and <= 4 && ecn is >= 0 and <= 1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TryGetFirewallState(out int activeProfiles, out int enabledMask)
    {
        activeProfiles = 0;
        enabledMask = 0;
        if (!IsAvailable || Version < FirewallAbi) return false;
        try
        {
            uint nativeMask;
            int result = spanky_get_firewall_state(out activeProfiles, out nativeMask);
            if (result != 0 || (activeProfiles & ~7) != 0 || nativeMask > 7) return false;
            enabledMask = (int)nativeMask;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TrySetFirewallAllProfiles(bool enabled, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < FirewallAbi) return false;
        try
        {
            code = spanky_set_firewall_all_profiles(enabled ? 1 : 0);
            return code == 0;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Registers or replaces a task from an XML definition, the call behind
    /// `schtasks /Create /F /TN <name> /XML <file>`. A parent folder that needs
    /// elevation answers with an HRESULT and the caller runs the tool instead.
    public static bool TryRegisterTaskFromXml(string name, string xml, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_register_task_from_xml(name, xml);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Removes a task, the call behind `schtasks /Delete /TN <name> /F`. The code
    /// is returned so a caller can tell an absent task from a refused read.
    public static bool TryDeleteTask(string name, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < MutationAbi) return false;
        try
        {
            code = spanky_delete_task(name);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// Reads whether a task is registered and whether it is enabled without a COM
    /// apartment or a scheduler session. False means no verdict, so the caller
    /// keeps its own path; a registered task with `enabled == false` is an answer.
    public static bool TryGetTaskState(string name, out bool registered, out bool enabled)
    {
        registered = false;
        enabled = false;
        if (!IsAvailable || Version < MutationAbi || string.IsNullOrWhiteSpace(name)) return false;
        int flags;
        try
        {
            flags = spanky_get_task_state(name);
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        if (flags < 0) return false;
        registered = (flags & 1) != 0;
        enabled = (flags & 2) != 0;
        return true;
    }

    // Arrived alone, after the rest of the mutating set, so it carries its own
    // floor instead of raising MutationAbi and disabling those older calls
    // against the library that shipped with them.
    private const uint TaskEnableAbi = 0x000D2700;

    /// Enables or disables one scheduled task through the same scheduler property
    /// `schtasks /Change /Enable` writes. `code` is the HRESULT, with
    /// `SCHED_E_NOT_FOUND` reported as a refusal rather than success.
    public static bool TrySetTaskEnabled(string name, bool enabled, out int code)
    {
        code = 0;
        if (!IsAvailable || Version < TaskEnableAbi || string.IsNullOrWhiteSpace(name)) return false;
        try
        {
            code = spanky_set_task_enabled(name, enabled ? 1 : 0);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // The batched runtime read arrived after the enabling write, so it carries its
    // own floor instead of raising TaskEnableAbi above the core that shipped with it.
    private const uint TaskRuntimeAbi = 0x000D2800;
    private const int TaskRuntimeRowBytes = 24;

    /// <summary>
    /// Reads Enabled, the running state and both scheduler run times for a batch of
    /// task paths through one `Schedule.Service` connection, caching each folder the
    /// first time it is addressed. `status` is zero for a task that answered and the
    /// raw HRESULT for one that did not, so the caller keeps its own
    /// absent-versus-refused predicate; `nextDate` and `lastDate` are the OLE `DATE`
    /// values unchanged, which is what the COM binder handed the managed reader.
    /// A null answer means no verdict at all: an older core, an unusable batch or a
    /// scheduler the native reader could not reach.
    /// </summary>
    public static IReadOnlyList<(int Status, bool Enabled, bool Running, double NextDate, double LastDate)>?
        TryGetTaskRuntimeBatch(IReadOnlyList<string> paths)
    {
        if (!IsAvailable || Version < TaskRuntimeAbi || paths is not { Count: > 0 } ||
            paths.Count > 4096)
            return null;

        var encoded = new List<byte>();
        foreach (string path in paths)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 260) return null;
            encoded.AddRange(Encoding.Unicode.GetBytes(path + "\0"));
        }
        if (encoded.Count > 4096 * 261 * 2) return null;

        nint names = Marshal.AllocHGlobal(encoded.Count);
        nint rows = Marshal.AllocHGlobal(paths.Count * TaskRuntimeRowBytes);
        try
        {
            Marshal.Copy(encoded.ToArray(), 0, names, encoded.Count);
            if (spanky_get_task_runtime_list(
                    names, encoded.Count / 2, paths.Count, rows,
                    paths.Count * TaskRuntimeRowBytes) != 0)
                return null;
            var result = new List<(int, bool, bool, double, double)>(paths.Count);
            for (int index = 0; index < paths.Count; index++)
            {
                nint row = rows + index * TaskRuntimeRowBytes;
                int flags = Marshal.ReadInt32(row, 4);
                result.Add((
                    Marshal.ReadInt32(row, 0),
                    (flags & 1) != 0,
                    (flags & 2) != 0,
                    BitConverter.Int64BitsToDouble(Marshal.ReadInt64(row, 8)),
                    BitConverter.Int64BitsToDouble(Marshal.ReadInt64(row, 16))));
            }
            return result;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        finally
        {
            Marshal.FreeHGlobal(names);
            Marshal.FreeHGlobal(rows);
        }
    }

    // The XML read shipped with the same batch as the runtime rows, so it needs a
    // floor of its own for a core that answers one and not the other.
    private const uint TaskXmlAbi = 0x000D2900;
    private const int MaxTaskXmlBytes = 1024 * 1024;
    private static int _taskXmlHint = 16 * 1024;

    /// <summary>
    /// Reads one task definition through the typed `IRegisteredTask::Xml` slot, so a
    /// guard or restore comparison no longer needs a `schtasks` process or a COM
    /// binder lookup. The definition travels as UTF-16 and is handed back unchanged.
    /// A true result is an answer: `xml` set, or `hresult` carrying the scheduler's
    /// own refusal, which the caller classifies with its existing
    /// absent-versus-unreadable predicate. False means no verdict, so the caller must
    /// still run its managed COM path instead of reading an empty result as absence.
    /// </summary>
    public static bool TryGetTaskXml(string path, out int hresult, out string? xml)
    {
        hresult = 0;
        xml = null;
        if (!IsAvailable || Version < TaskXmlAbi ||
            string.IsNullOrEmpty(path) || path.Length > 260)
            return false;

        nint status = Marshal.AllocHGlobal(4);
        nint buffer = 0;
        long required = 0;
        try
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                long capacity = attempt == 0 ? _taskXmlHint : required;
                if (capacity <= 0 || capacity > MaxTaskXmlBytes) return false;
                buffer = Marshal.AllocHGlobal((int)capacity);
                Marshal.WriteInt32(status, -1);
                nint written = spanky_get_task_xml_utf16(
                    path, buffer, (nuint)capacity, status);
                int code = Marshal.ReadInt32(status);
                if (code != 0)
                {
                    hresult = code;
                    return true;
                }
                if (written < -1)
                {
                    required = -written;
                    if (required > _taskXmlHint) _taskXmlHint = (int)required;
                    Marshal.FreeHGlobal(buffer);
                    buffer = 0;
                    continue;
                }
                if (written < 0 || (written & 1) != 0) return false;
                // `written` counts bytes; the definition itself never holds a NUL,
                // so the whole length is the string the scheduler returned.
                xml = Marshal.PtrToStringUni(buffer, (int)(written / 2));
                return true;
            }
            return false;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        finally
        {
            if (buffer != 0) Marshal.FreeHGlobal(buffer);
            Marshal.FreeHGlobal(status);
        }
    }

    // The batched definition read shipped after the single-name one, so it carries
    // its own floor instead of raising TaskXmlAbi above a core that answers only one.
    private const uint TaskXmlBatchAbi = 0x000D2A00;
    private const int TaskXmlRowHeaderBytes = 8;
    private const int MaxTaskXmlBatchBytes = 16 * 1024 * 1024;
    // Not a scheduler HRESULT: the native reader marks a name it will not judge.
    private const int TaskXmlRowNoVerdict = 0x4000_0001;
    private static int _taskXmlBatchHint = 64 * 1024;

    /// <summary>
    /// Reads a batch of task definitions over one `Schedule.Service` connection,
    /// caching each folder the first time it is addressed. The guard reads a Logon
    /// and a Boot definition back to back and re-checks both before every
    /// destructive step, so each pair used to pay two full scheduler handshakes.
    /// `hresult` is the scheduler's own refusal for a name it would not read and
    /// `noVerdict` marks a name this reader will not judge, which the caller reads
    /// on its own; a null answer means the whole batch has no verdict.
    /// </summary>
    public static IReadOnlyList<(int Hresult, string? Xml, bool NoVerdict)>? TryGetTaskXmlBatch(
        IReadOnlyList<string> paths)
    {
        if (!IsAvailable || Version < TaskXmlBatchAbi || paths is not { Count: > 0 } ||
            paths.Count > 4096)
            return null;

        var encoded = new List<byte>();
        foreach (string path in paths)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 260) return null;
            encoded.AddRange(Encoding.Unicode.GetBytes(path + "\0"));
        }
        if (encoded.Count > 4096 * 261 * 2) return null;

        nint names = Marshal.AllocHGlobal(encoded.Count);
        nint rows = 0;
        long required = 0;
        try
        {
            Marshal.Copy(encoded.ToArray(), 0, names, encoded.Count);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                int capacity = attempt == 0 ? _taskXmlBatchHint : (int)required;
                if (capacity <= 0 || capacity > MaxTaskXmlBatchBytes) return null;
                rows = Marshal.AllocHGlobal(capacity);
                int code = spanky_get_task_xml_batch_utf16(
                    names, encoded.Count / 2, paths.Count, rows, capacity);
                if (code < -1)
                {
                    required = -code;
                    if (required > _taskXmlBatchHint) _taskXmlBatchHint = (int)required;
                    Marshal.FreeHGlobal(rows);
                    rows = 0;
                    continue;
                }
                if (code != 0) return null;

                var result = new (int, string?, bool)[paths.Count];
                int at = 0;
                for (int index = 0; index < paths.Count; index++)
                {
                    if (at + TaskXmlRowHeaderBytes > capacity) return null;
                    int status = Marshal.ReadInt32(rows, at);
                    int length = Marshal.ReadInt32(rows, at + 4);
                    if (length < 0 || (length & 1) != 0 || length > MaxTaskXmlBytes ||
                        at + TaskXmlRowHeaderBytes + length > capacity)
                        return null;
                    at += TaskXmlRowHeaderBytes;
                    if (status == 0)
                    {
                        result[index] = (0, Marshal.PtrToStringUni(rows + at, length / 2), false);
                    }
                    else
                    {
                        result[index] = (status, null, status == TaskXmlRowNoVerdict);
                    }
                    at += length;
                }
                return result;
            }
            return null;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        finally
        {
            if (rows != 0) Marshal.FreeHGlobal(rows);
            Marshal.FreeHGlobal(names);
        }
    }

    // The checked enable batch is the first native call that both writes a task
    // state and reverses one it applied, so it carries its own floor.
    private const uint TaskEnableBatchAbi = 0x000D2C00;
    private const int TaskEnableRowBytes = 12;

    /// <summary>
    /// Applies a batch of <c>Enabled</c> changes through one scheduler connection and
    /// answers what the managed enable loop does with each item: applied, already in
    /// the requested state and therefore never written, absent, refused with its
    /// HRESULT, written but not confirmed, cancelled at that item, or a change the
    /// rollback could not re-open. Rows stop where the batch stopped and rollback
    /// rows follow in the order the managed rollback loop reports them, so the caller
    /// rebuilds its error list unchanged. A null answer is no verdict at all — an
    /// older core, an unusable batch or a scheduler the native reader could not
    /// reach — which leaves the managed COM path to raise its own exception.
    /// </summary>
    internal static IReadOnlyList<(int Index, int Verdict, int Code)>? TrySetTaskEnabledBatchChecked(
        IReadOnlyList<(string Path, bool Enabled)> changes,
        CancellationToken token)
    {
        if (!IsAvailable || Version < TaskEnableBatchAbi || changes is not { Count: > 0 } ||
            changes.Count > 4096)
            return null;

        var encoded = new List<byte>();
        var wanted = new int[changes.Count];
        for (int index = 0; index < changes.Count; index++)
        {
            (string path, bool enabled) = changes[index];
            if (string.IsNullOrEmpty(path) || path.Length > 260) return null;
            encoded.AddRange(Encoding.Unicode.GetBytes(path + "\0"));
            wanted[index] = enabled ? 1 : 0;
        }
        if (encoded.Count > 4096 * 261 * 2) return null;

        byte[] names = encoded.ToArray();
        var cancelBox = new int[1];
        GCHandle namesHandle = GCHandle.Alloc(names, GCHandleType.Pinned);
        GCHandle wantedHandle = GCHandle.Alloc(wanted, GCHandleType.Pinned);
        GCHandle cancelHandle = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
        int capacity = changes.Count * TaskEnableRowBytes * 2;
        nint rows = Marshal.AllocHGlobal(capacity);
        CancellationTokenRegistration registration = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            int written = spanky_set_task_enabled_checked(
                namesHandle.AddrOfPinnedObject(), names.Length / 2, changes.Count,
                wantedHandle.AddrOfPinnedObject(), cancelHandle.AddrOfPinnedObject(),
                rows, (nuint)capacity);
            // Zero rows cannot describe a batch, and a negative answer is either an
            // argument the native side will not judge or an unreachable scheduler.
            if (written <= 0) return null;
            var verdicts = new List<(int, int, int)>(written);
            for (int row = 0; row < written; row++)
            {
                nint at = rows + row * TaskEnableRowBytes;
                verdicts.Add((
                    Marshal.ReadInt32(at, 0),
                    Marshal.ReadInt32(at, 4),
                    Marshal.ReadInt32(at, 8)));
            }
            return verdicts;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        finally
        {
            registration.Dispose();
            if (namesHandle.IsAllocated) namesHandle.Free();
            if (wantedHandle.IsAllocated) wantedHandle.Free();
            if (cancelHandle.IsAllocated) cancelHandle.Free();
            Marshal.FreeHGlobal(rows);
        }
    }

    /// Reads a native UTF-8 snapshot in a single pass. A zero-capacity query
    /// builds the whole snapshot and throws it away, so the size remembered from
    /// an earlier read is offered first; only a too-small guess costs a rerun.
    private static bool TryReadUtf8Snapshot(
        Func<nint, nuint, nint> read, ref int hintBytes, int maxBytes, out byte[] payload)
    {
        payload = Array.Empty<byte>();
        nint capacity = hintBytes;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (capacity <= 0 || capacity > maxBytes) return false;
            nint buffer = Marshal.AllocHGlobal((int)capacity);
            try
            {
                // A negative answer is always the exact size required, never a
                // partial copy, so a too-small guess can be retried once.
                nint written = read(buffer, (nuint)capacity);
                // `-1` is the exports' own "no verdict" code; `0` is a valid
                // empty payload and must not be mistaken for a failed read.
                if (written < -1)
                {
                    long needed = -written;
                    if (needed > maxBytes) return false;
                    // Only ever grow the guess: shrinking it would make a second
                    // consumer of the same export pay for another rerun.
                    if (needed > hintBytes) hintBytes = (int)needed;
                    capacity = (nint)needed;
                    continue;
                }
                if (written < 0) return false;
                payload = new byte[(int)written];
                if (payload.Length != 0) Marshal.Copy(buffer, payload, 0, payload.Length);
                return true;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        return false;
    }

    // Initial buffer guesses for the snapshot reads above; a read that outgrows
    // its guess remembers the exact size instead of probing for it.
    private static int _powerSchemeSnapshotHint = 4 * 1024;
    private static int _serviceStatusSnapshotHint = 64 * 1024;
    private static int _serviceStatusQueryHint = 1024;
    private static int _shellHandlerRowsHint = 4 * 1024;
    private static int _contextMenuHandlersHint = 4 * 1024;
    private static int _powerShellModuleVersionsHint = 1024;
    private static int _autoServiceRowsHint = 4 * 1024;
    private static int _driverStatusSnapshotHint = 32 * 1024;
    private static int _fixedVolumeSnapshotHint = 4 * 1024;
    private static int _fixedVolumeMetadataHint = 4 * 1024;
    private static int _physicalDiskSnapshotHint = 8 * 1024;
    private static int _smbiosMemoryInventoryHint = 4 * 1024;
    private static int _networkAdapterSnapshotHint = 8 * 1024;
    private static int _systemRestoreRecordsHint = 4 * 1024;
    private static int _optionalFeatureStatesHint = 32 * 1024;
    private static int _mtuAdapterSnapshotHint = 16 * 1024;
    private static int _presentDevicesHint = 64 * 1024;
    private static int _usbHidDeviceCandidatesHint = 16 * 1024;
    private static int _disconnectedUsbHidHint = 8 * 1024;
    private static int _eventLogChannelsHint = 64 * 1024;
    private static int _windowsUpdateErrorsHint = 4 * 1024;
    private static int _powerAliasRowsHint = 4 * 1024;
    // The live upstream document carries a few hundred resolvers, so the rows
    // it produces are well past a megabyte only if something is wrong.
    private static int _dnsUpstreamRowsHint = 32 * 1024;
    private static int _disconnectedDevicesHint = 64 * 1024;
    private static int _driverInventoryHint = 128 * 1024;
    private static int _deviceInventoryHint = 8 * 1024;
    private static int _serviceRegistryHint = 4 * 1024;
    private static int _serviceCatalogHint = 64 * 1024;
    private static int _directoryUsageHint = 4 * 1024;
    private const int NtfsCompressionRowBytes = 256;
    private static int _taskInventoryHint = 128 * 1024;
    private static int _registryKeyValuesHint = 16 * 1024;
    private static int _registryValueHint = 4 * 1024;
    private static int _registryValuesHint = 1024;
    private static int _audioEndpointIdsHint = 4 * 1024;
    private static int _installedAppRowsHint = 256 * 1024;
    private static int _installedPackageHint = 4 * 1024;
    private static int _installedAppLogoHint = 4 * 1024;
    private static int _indirectStringHint = 1024;
    private static int _powerLabelHint = 64;
    private static int _interruptPolicyLabelHint = 64;
    private static int _interruptDeviceGroupHint = 64;
    private static int _versionInfoHint = 4 * 1024;
    private static int _pnpCoverageHint = 128 * 1024;
    private static int _inventoryHealthCountsHint = 256;
    private static int _netAdapterCimHint = 4 * 1024;
    private static int _serviceDependentsHint = 4 * 1024;
    // Process snapshots differ per column mode, so each keeps its own size.
    private static int _processSnapshotHint = 64 * 1024;
    private static int _processCpuSnapshotHint = 64 * 1024;
    private static int _processUsageSnapshotHint = 64 * 1024;
    private static int _topWorkingSetSnapshotHint = 64 * 1024;
    private static int _namedProcessAggregateHint = 64 * 1024;
    private static int _namedProcessIdsHint = 64 * 1024;

    internal static IReadOnlyList<(Guid Guid, bool Active, string Name)>? TryGetPowerSchemeSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(
                    spanky_get_power_scheme_snapshot_utf8, ref _powerSchemeSnapshotHint,
                    4 * 1024 * 1024, out byte[] bytes))
                return null;
            string text = Encoding.UTF8.GetString(bytes);
            if (!text.EndsWith('\n')) return null;
            var result = new List<(Guid, bool, string)>();
            var seen = new HashSet<Guid>();
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] fields = line.TrimEnd('\r').Split('\t');
                if (fields.Length != 3 || !Guid.TryParseExact(fields[0], "D", out Guid guid) ||
                    (fields[1] != "0" && fields[1] != "1") || guid == Guid.Empty ||
                    fields[2].Contains('\r') || fields[2].Contains('\n') || !seen.Add(guid))
                    return null;
                result.Add((guid, fields[1] == "1", fields[2]));
            }
            if (result.Count == 0 || result.Count(static x => x.Item2) != 1) return null;
            return result;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static bool TryReadServiceRegistryString(RegistryKey key, string valueName, out string value)
    {
        value = string.Empty;
        if (!IsAvailable || key is null) return false;
        try
        {
            var buffer = new char[32768];
            if (spanky_try_read_service_registry_string(key.Handle, valueName, buffer, (uint)buffer.Length) == 0) return false;
            int end = Array.IndexOf(buffer, '\0');
            if (end < 0) return false;
            value = new string(buffer, 0, end);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadDriverRegistryType(RegistryKey key, out int type) =>
        TryReadDriverRegistryDword(key, "Type", out type);

    internal static bool TryReadDriverRegistryDword(RegistryKey key, string valueName, out int value)
    {
        value = 0;
        if (!IsAvailable || key is null) return false;
        try { return spanky_try_read_driver_registry_dword(key.Handle, valueName, out value) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static (string Product, string Build, string Display, string Ubr, string Cpu)? TryGetSystemIdentity()
    {
        if (!IsAvailable) return null;
        try
        {
            int sizeResult = spanky_get_system_identity_utf8(0, 0);
            if (sizeResult >= 0 || sizeResult == int.MinValue || sizeResult < -64 * 1024) return null;
            int required = -sizeResult;
            nint buffer = Marshal.AllocHGlobal(required);
            try
            {
                int written = spanky_get_system_identity_utf8(buffer, (uint)required);
                if (written < 0 || written >= required) return null;
                byte[] bytes = new byte[written];
                Marshal.Copy(buffer, bytes, 0, bytes.Length);
                string? text = new UTF8Encoding(false, true).GetString(bytes);
                string[] fields = text.Split('\t');
                if (fields.Length != 5 || fields.Any(string.IsNullOrWhiteSpace) ||
                    fields.Any(field => field.AsSpan().IndexOfAny(SystemIdentitySeparators) >= 0)) return null;
                return (fields[0], fields[1], fields[2], fields[3], fields[4]);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static bool TryReadCurrentProcessCpuTime(out TimeSpan cpu)
    {
        cpu = default;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_current_process_cpu_ticks(out long ticks) == 0) return false;
            cpu = TimeSpan.FromTicks(ticks);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadCurrentProcessHandleCount(out int count)
    {
        count = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_current_process_handle_count(out count) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadCurrentProcessWorkingSet(out long bytes)
    {
        bytes = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_current_process_working_set(out bytes) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadPhysicalMemory(out ulong total, out ulong available)
    {
        total = 0;
        available = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_physical_memory(out total, out available) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadMemoryStatus(
        out ulong total, out ulong available, out uint loadPercent)
    {
        total = available = 0;
        loadPercent = 0;
        if (!IsAvailable) return false;
        try
        {
            return spanky_try_read_memory_status(out total, out available, out loadPercent) != 0 &&
                total > 0 && available <= total && loadPercent <= 100;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadNtfsTrimState(out bool enabled)
    {
        enabled = false;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_ntfs_trim_state(out int value) == 0 || (value != 0 && value != 1))
                return false;
            enabled = value == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    /// <summary>
    /// Reads the last-access update mode exactly as <c>fsutil behavior query
    /// disablelastaccess</c> prints it: the native side already drops bit 31, so a
    /// machine-managed store returns 0-3 instead of 2147483649. No verdict means the
    /// caller has to keep reading the tool.
    /// </summary>
    internal static bool TryReadLastAccessMode(out int mode)
    {
        mode = 0;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_last_access_mode(out int value) == 0 || value < 0 || value > 3)
                return false;
            mode = value;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadMemoryState(out int largeSystemCache, out int prioritySeparation,
        out bool? automaticPagefile, out ulong total, out ulong available)
    {
        largeSystemCache = prioritySeparation = 0;
        automaticPagefile = null;
        total = available = 0;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_memory_state(out largeSystemCache, out prioritySeparation,
                out int automatic, out int hasAutomatic, out total, out available) == 0 ||
                total == 0 || available > total || (hasAutomatic != 0 && automatic is not (0 or 1)))
                return false;
            if (hasAutomatic != 0) automaticPagefile = automatic != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadPagefileUsage(out string summary)
    {
        summary = string.Empty;
        if (!IsAvailable) return false;
        try
        {
            var buffer = new char[4096];
            if (spanky_try_read_pagefile_usage(buffer, (uint)buffer.Length, out uint length) == 0 ||
                length >= buffer.Length)
                return false;
            summary = new string(buffer, 0, (int)length);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadAutomaticManagedPagefile(out bool value)
    {
        value = false;
        if (!IsAvailable) return false;
        try
        {
            if (spanky_try_read_automatic_managed_pagefile(out int raw) == 0 || raw is not (0 or 1))
                return false;
            value = raw != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadSystemPowerStatus(out byte batteryFlag)
    {
        batteryFlag = 255;
        if (!IsAvailable) return false;
        try { return spanky_try_read_system_power_status(out batteryFlag) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadSystemTimes(out ulong idle, out ulong kernel, out ulong user)
    {
        idle = kernel = user = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_system_times(out idle, out kernel, out user) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadForegroundWindowIdentity(out nint window, out uint processId)
    {
        window = 0;
        processId = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_foreground_window_identity(out window, out processId) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadLastInputTick(out uint tick)
    {
        tick = 0;
        if (!IsAvailable) return false;
        try { return spanky_try_read_last_input_tick(out tick) != 0 && tick != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    public static bool TryQueryServiceStartType(string name, out uint startType, out int error)
    {
        startType = 0; error = 0;
        if (!IsAvailable) return false;
        try { return spanky_query_service_start_type(name, out startType, out error) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryQueryServiceConfig(string name, out uint serviceType, out uint startType, out int error)
    {
        serviceType = 0; startType = 0; error = 0;
        if (!IsAvailable) return false;
        try { return spanky_query_service_config(name, out serviceType, out startType, out error) != 0; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TrySetIntelBluetoothDeviceState(string instanceId, bool enable, out int error)
    {
        error = 0;
        if (!IsAllowedIntelBluetoothInstanceId(instanceId) || !IsAvailable) return false;
        try
        {
            int result = spanky_set_intel_bluetooth_device_state(instanceId, enable ? 1u : 0u);
            if (result == 1) return true;
            error = result;
            return false;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    private static bool IsAllowedIntelBluetoothInstanceId(string? instanceId)
    {
        const string prefix = @"USB\VID_8087&PID_";
        if (instanceId is not { Length: > 27 and < 256 } ||
            !instanceId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            instanceId.Any(char.IsControl) || instanceId.Contains('"')) return false;
        int pidStart = prefix.Length;
        if (instanceId.Length <= pidStart + 5 || instanceId[pidStart + 4] != '\\') return false;
        for (int i = pidStart; i < pidStart + 4; i++)
            if (!Uri.IsHexDigit(instanceId[i])) return false;
        return true;
    }

    internal static IReadOnlyDictionary<string, ServiceControllerStatus>? TryGetServiceStatuses(
        IReadOnlyList<string> names)
    {
        if (!IsAvailable || Version < ServiceStatusBatchAbi || names == null) return null;
        string[] requested = names.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (requested.Length == 0)
            return new Dictionary<string, ServiceControllerStatus>(StringComparer.OrdinalIgnoreCase);
        if (requested.Length > 256) return null;

        int units = 0;
        foreach (string name in requested)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 256 ||
                name.IndexOfAny(['\0', '\r', '\n', '\t']) >= 0)
                return null;
            units += name.Length + 1;
        }
        if (units > 1024 * 1024) return null;

        var packed = new char[units];
        int offset = 0;
        foreach (string name in requested)
        {
            name.CopyTo(0, packed, offset, name.Length);
            offset += name.Length + 1;
        }

        GCHandle listHandle = GCHandle.Alloc(packed, GCHandleType.Pinned);
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_query_service_statuses_utf8(
                        listHandle.AddrOfPinnedObject(), units, requested.Length, buffer, capacity),
                    ref _serviceStatusQueryHint, 1024 * 1024, out byte[] bytes))
                return null;

            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.Length == 0 || !text.EndsWith('\n')) return null;
            var remaining = new HashSet<string>(requested, StringComparer.OrdinalIgnoreCase);
            var result = new Dictionary<string, ServiceControllerStatus>(
                requested.Length, StringComparer.OrdinalIgnoreCase);
            string[] lines = text.Split('\n');
            for (int index = 0; index < lines.Length; index++)
            {
                string line = lines[index];
                if (line.Length == 0)
                {
                    if (index != lines.Length - 1) return null;
                    continue;
                }
                int separator = line.LastIndexOf('\t');
                if (separator <= 0 || !uint.TryParse(line.AsSpan(separator + 1), out uint state) ||
                    state > 7 || line.AsSpan(0, separator).IndexOfAny('\r', '\n', '\t') >= 0)
                    return null;
                string name = line[..separator];
                if (!remaining.Remove(name)) return null;
                if (state != 0)
                    result.Add(name, (ServiceControllerStatus)state);
            }
            return remaining.Count == 0 ? result : null;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (Exception) { return null; }
        finally { listHandle.Free(); }
    }

    internal readonly record struct ShellHandlerRow(string Clsid, string? Path);

    internal static IReadOnlyList<ShellHandlerRow>? TryGetShellHandlerRows()
    {
        if (!IsAvailable || Version < ShellHandlerRowsAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot(
                    spanky_get_shell_handler_rows_utf8,
                    ref _shellHandlerRowsHint, 2 * 1024 * 1024, out byte[] bytes))
                return null;

            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.Length != 0 && !text.EndsWith('\n')) return null;
            string[] lines = text.Split('\n');
            var rows = new List<ShellHandlerRow>(lines.Length);
            for (int index = 0; index < lines.Length; index++)
            {
                string line = lines[index];
                if (line.Length == 0)
                {
                    if (index != lines.Length - 1) return null;
                    continue;
                }
                string[] cells = line.Split('\t');
                if (cells.Length != 2) return null;
                string? clsid = DecodeCell(cells[0]);
                string? path = DecodeCell(cells[1]);
                if (string.IsNullOrWhiteSpace(clsid)) return null;
                rows.Add(new ShellHandlerRow(clsid, path));
                if (rows.Count > 4096) return null;
            }
            return rows;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (Exception) { return null; }
    }

    internal readonly record struct ContextMenuHandlerRow(
        string Name, string Clsid, int Location, bool Enabled);

    internal static IReadOnlyList<ContextMenuHandlerRow>? TryGetContextMenuHandlers()
    {
        if (!IsAvailable || Version < ContextMenuHandlersAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot(
                    spanky_get_context_menu_handlers_utf8,
                    ref _contextMenuHandlersHint, 2 * 1024 * 1024, out byte[] bytes))
                return null;

            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.Length == 0) return Array.Empty<ContextMenuHandlerRow>();
            if (!text.EndsWith('\n')) return null;
            string[] lines = text[..^1].Split('\n');
            if (lines.Length > 4096) return null;
            var rows = new List<ContextMenuHandlerRow>(lines.Length);
            foreach (string line in lines)
            {
                string[] cells = line.Split('\t');
                if (cells.Length != 4 ||
                    !int.TryParse(cells[2], System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out int location) ||
                    location is < 0 or > 2 || cells[3] is not ("0" or "1"))
                    return null;
                string? name = DecodeCell(cells[0]);
                string? clsid = DecodeCell(cells[1]);
                if (string.IsNullOrEmpty(name) || name.Length > 16_384 ||
                    name.Contains('\\') || name.Contains('\0') ||
                    string.IsNullOrEmpty(clsid) || !clsid.StartsWith('{'))
                    return null;
                rows.Add(new ContextMenuHandlerRow(name, clsid, location, cells[3] == "0"));
            }
            return rows;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (System.Text.DecoderFallbackException) { return null; }
    }

    internal static IReadOnlyDictionary<string, string>? TryReadPowerShellModuleVersions(
        IReadOnlyList<string> names, IReadOnlyList<string> roots, CancellationToken token)
    {
        if (!IsAvailable || Version < PowerShellModulesAbi || names == null || roots == null ||
            names.Count == 0 || names.Count > 64 || roots.Count == 0 || roots.Count > 64)
            return null;

        token.ThrowIfCancellationRequested();
        string[] requested = names.ToArray();
        string[] rootList = roots.ToArray();

        static char[]? Pack(IReadOnlyList<string> values, int maxItemUnits)
        {
            int units = 0;
            foreach (string value in values)
            {
                if (string.IsNullOrEmpty(value) || value.Length > maxItemUnits)
                    return null;
                units += value.Length + 1;
            }
            if (units > 2 * 1024 * 1024) return null;

            var packed = new char[units];
            int offset = 0;
            foreach (string value in values)
            {
                value.CopyTo(0, packed, offset, value.Length);
                offset += value.Length + 1;
            }
            return packed;
        }

        try
        {
            char[]? packedNames = Pack(requested, 256);
            char[]? packedRoots = Pack(rootList, 32_767);
            if (packedNames == null || packedRoots == null) return null;
            var cancelBox = new int[1];
            CancellationTokenRegistration registration = default;
            GCHandle namesHandle = default;
            GCHandle rootsHandle = default;
            GCHandle cancelHandle = default;
            try
            {
                if (token.CanBeCanceled)
                    registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
                namesHandle = GCHandle.Alloc(packedNames, GCHandleType.Pinned);
                rootsHandle = GCHandle.Alloc(packedRoots, GCHandleType.Pinned);
                cancelHandle = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);

                if (!TryReadUtf8Snapshot(
                        (buffer, capacity) => spanky_resolve_powershell_modules_utf8(
                            namesHandle.AddrOfPinnedObject(), packedNames.Length, requested.Length,
                            rootsHandle.AddrOfPinnedObject(), packedRoots.Length, rootList.Length,
                            cancelHandle.AddrOfPinnedObject(), buffer, capacity),
                        ref _powerShellModuleVersionsHint, 1024 * 1024, out byte[] bytes))
                    return null;

                token.ThrowIfCancellationRequested();
                string text = new UTF8Encoding(false, true).GetString(bytes);
                if (text.Length == 0 || !text.EndsWith('\n')) return null;
                string[] lines = text[..^1].Split('\n');
                if (lines.Length != requested.Length) return null;

                var remaining = new HashSet<string>(requested, StringComparer.Ordinal);
                if (remaining.Count != requested.Length) return null;
                var result = new Dictionary<string, string>(requested.Length, StringComparer.Ordinal);
                foreach (string line in lines)
                {
                    string[] cells = line.Split('\t');
                    if (cells.Length != 2) return null;
                    string? name = DecodeCell(cells[0]);
                    if (string.IsNullOrEmpty(name) || !remaining.Remove(name)) return null;
                    string version = cells[1] == "-" ? "Missing" : cells[1];
                    if (version != "Missing" &&
                        (!System.Version.TryParse(version, out System.Version? parsed) ||
                         parsed.ToString() != version))
                        return null;
                    if (!result.TryAdd(name, version)) return null;
                }
                return result.Count == requested.Length ? result : null;
            }
            finally
            {
                if (cancelHandle.IsAllocated) cancelHandle.Free();
                if (rootsHandle.IsAllocated) rootsHandle.Free();
                if (namesHandle.IsAllocated) namesHandle.Free();
                registration.Dispose();
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (System.Text.DecoderFallbackException) { return null; }
    }

    internal static IReadOnlyDictionary<string, ServiceControllerStatus>? TryGetServiceStatusSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_service_status_snapshot_utf8,
                    ref _serviceStatusSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new Dictionary<string, ServiceControllerStatus>(bytes.Length / 24, StringComparer.OrdinalIgnoreCase);
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    int separator = line.LastIndexOf('	');
                    if (separator <= 0 || !uint.TryParse(line.AsSpan(separator + 1), out uint state) || state is < 1 or > 7 || line.AsSpan(0, separator).IndexOfAny('\r', '\n', '\t') >= 0)
                        return null;
                    if (!result.TryAdd(line[..separator], (ServiceControllerStatus)state)) return null;
                }
                return result.Count == 0 ? null : result;
            }
        }
        // Only a missing or unreadable binary retires the native core; a bad
        // payload from one call is a no-verdict for that call alone.
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (Exception) { return null; }
    }

    internal static IReadOnlyList<ServiceControllerStatus>? TryGetServiceDependentsStatus(string serviceName)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(serviceName) ||
            serviceName.Length > 256 || serviceName.IndexOfAny(['\0', '\r', '\n', '\t']) >= 0)
            return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_service_dependents_status_utf8(serviceName,buffer, capacity),
                    ref _serviceDependentsHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                string text = new UTF8Encoding(false, true).GetString(bytes);
                if (text.Length == 0) return Array.Empty<ServiceControllerStatus>();
                if (!text.EndsWith('\n')) return null;

                var result = new List<ServiceControllerStatus>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string[] lines = text.Split('\n');
                for (int index = 0; index < lines.Length; index++)
                {
                    string line = lines[index];
                    if (line.Length == 0 && index == lines.Length - 1) continue; // final newline
                    int separator = line.LastIndexOf('\t');
                    if (separator <= 0 || separator == line.Length - 1 ||
                        string.IsNullOrWhiteSpace(line[..separator]) ||
                        line.AsSpan(0, separator).IndexOfAny('\r', '\n', '\t') >= 0 ||
                        !seen.Add(line[..separator]) ||
                        !uint.TryParse(line.AsSpan(separator + 1), out uint state) || state is < 1 or > 7)
                        return null;
                    result.Add((ServiceControllerStatus)state);
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (DecoderFallbackException) { return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyDictionary<string, ServiceControllerStatus>? TryGetDriverStatusSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_driver_status_snapshot_utf8,
                    ref _driverStatusSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new Dictionary<string, ServiceControllerStatus>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    int separator = line.LastIndexOf('\t');
                    if (separator <= 0 || !uint.TryParse(line.AsSpan(separator + 1), out uint state) || state is < 1 or > 7 ||
                        line.AsSpan(0, separator).IndexOfAny('\r', '\n', '\t') >= 0 || !result.TryAdd(line[..separator], (ServiceControllerStatus)state))
                        return null;
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal readonly record struct InventoryHealthCounts(
        int ServicesObserved,
        int ServicesStopped,
        int DriversObserved,
        int DriversStopped,
        int PnpDevicesObserved,
        int PnpDevicesPresent,
        int PnpDevicesDisabled,
        int PnpDevicesNotPresent,
        int PnpDevicesOtherProblems);

    internal static InventoryHealthCounts? TryGetInventoryHealthCounts()
    {
        if (!IsAvailable || Version < InventoryHealthCountsAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_inventory_health_counts_utf8,
                    ref _inventoryHealthCountsHint, 1024, out byte[] bytes))
                return null;
            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.Length == 0 || !text.EndsWith('\n')) return null;
            string[] fields = text[..^1].Split('\t');
            if (fields.Length != 9 ||
                !int.TryParse(fields[0], out int servicesObserved) ||
                !int.TryParse(fields[1], out int servicesStopped) ||
                !int.TryParse(fields[2], out int driversObserved) ||
                !int.TryParse(fields[3], out int driversStopped) ||
                !int.TryParse(fields[4], out int pnpObserved) ||
                !int.TryParse(fields[5], out int pnpPresent) ||
                !int.TryParse(fields[6], out int pnpDisabled) ||
                !int.TryParse(fields[7], out int pnpAbsent) ||
                !int.TryParse(fields[8], out int pnpProblems))
                return null;
            if (servicesObserved < 0 || servicesStopped < 0 || servicesStopped > servicesObserved ||
                driversObserved < 0 || driversStopped < 0 || driversStopped > driversObserved ||
                pnpObserved < 0 || pnpPresent < 0 || pnpDisabled < 0 || pnpAbsent < 0 ||
                pnpProblems < 0 || pnpDisabled > pnpObserved || pnpProblems > pnpPresent ||
                (long)pnpPresent + pnpAbsent != pnpObserved)
                return null;
            return new InventoryHealthCounts(servicesObserved, servicesStopped,
                driversObserved, driversStopped, pnpObserved, pnpPresent,
                pnpDisabled, pnpAbsent, pnpProblems);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (DecoderFallbackException) { return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Name, ulong AvailableBytes, ulong TotalBytes)>? TryGetFixedVolumeSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_fixed_volume_snapshot_utf8,
                    ref _fixedVolumeSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string Name, ulong AvailableBytes, ulong TotalBytes)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 3 || fields[0].Length != 3 || fields[0][0] is < 'A' or > 'Z' || fields[0][1] != ':' || fields[0][2] != '\\' ||
                        !ulong.TryParse(fields[1], out ulong available) || !ulong.TryParse(fields[2], out ulong total) ||
                        total == 0 || available > total)
                        continue;
                    result.Add((fields[0], available, total));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<string>? TryGetFixedDriveRoots()
    {
        var snapshot = TryGetFixedVolumeSnapshot();
        return snapshot?.Select(static x => x.Name).ToArray();
    }

    internal static IReadOnlyList<(string Name, string FileSystem, string Label, ulong AvailableBytes, ulong TotalBytes)>? TryGetFixedVolumeMetadata()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_fixed_volume_metadata_utf8,
                    ref _fixedVolumeMetadataHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string Name, string FileSystem, string Label, ulong AvailableBytes, ulong TotalBytes)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 5 || fields[0].Length != 3 || fields[0][1] != ':' || fields[0][2] != '\\' ||
                        string.IsNullOrWhiteSpace(fields[1]) || !ulong.TryParse(fields[3], out ulong available) ||
                        !ulong.TryParse(fields[4], out ulong total) || total == 0 || available > total)
                        continue;
                    result.Add((fields[0], fields[1], fields[2], available, total));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(uint Index, string Model, string Bus, string Status, ulong SizeBytes, string Firmware, string Pnp, uint Partition, double? Temperature)>? TryGetPhysicalDiskSnapshot()
    {
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_physical_disk_snapshot_utf8(buffer, capacity),
                    ref _physicalDiskSnapshotHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                string text = new UTF8Encoding(false, true).GetString(bytes);
                if (!text.EndsWith('\n')) return null;
                var result = new List<(uint, string, string, string, ulong, string, string, uint, double?)>();
                foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 9 ||
                        !uint.TryParse(fields[0], out uint index) ||
                        !ulong.TryParse(fields[4], out ulong sizeBytes) || sizeBytes == 0 ||
                        !uint.TryParse(fields[7], out uint partition) ||
                        string.IsNullOrWhiteSpace(fields[1]) || string.IsNullOrWhiteSpace(fields[2]) ||
                        string.IsNullOrWhiteSpace(fields[3]) || string.IsNullOrWhiteSpace(fields[6]) ||
                        fields.Any(static field => field.Contains('\t') || field.Contains('\r') || field.Contains('\n')) ||
                        (!string.IsNullOrEmpty(fields[8]) &&
                         (!double.TryParse(fields[8], System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out double parsedTemperature) || parsedTemperature <= 0 || parsedTemperature >= 200)))
                        continue;
                    double? temperature = double.TryParse(fields[8], System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out double value) ? value : null;
                    result.Add((index, fields[1], fields[2], fields[3], sizeBytes, fields[5], fields[6], partition, temperature));
                }
                return result.Count == 0 ? null : result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (SEHException) { return null; }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or InvalidOperationException or DecoderFallbackException) { return null; }
    }

    internal static IReadOnlyList<(string Kind, string[] Fields)>? TryGetSmbiosMemoryInventory()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => (nint) spanky_try_read_smbios_memory_inventory_utf8(buffer, (uint) capacity),
                    ref _smbiosMemoryInventoryHint, 1024 * 1024, out byte[] bytes))
                return null;
            {
                var rows = new List<(string Kind, string[] Fields)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if ((fields[0] == "B" && fields.Length == 3) || (fields[0] == "R" && fields.Length == 7) ||
                        (fields[0] == "T" && fields.Length == 2))
                        rows.Add((fields[0], fields[1..]));
                }
                return rows.Count == 0 ? null : rows;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static bool TryGetInterfaceMtu(uint interfaceIndex, ushort family, out uint mtu)
    {
        mtu = 0;
        if (!IsAvailable || interfaceIndex == 0 || family is not (2 or 23)) return false;
        try { return spanky_try_get_interface_mtus(interfaceIndex, family, out mtu) == 1; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryIpv4DfEcho(uint destinationAddress, ushort payloadBytes, uint timeoutMs, out bool success)
    {
        success = false;
        if (!IsAvailable || destinationAddress == 0 || payloadBytes is < 548 or > 1472 || timeoutMs is 0 or > 5000)
            return false;
        try
        {
            success = spanky_try_ipv4_df_echo(destinationAddress, payloadBytes, timeoutMs) == 1;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryIcmpEcho(string target, uint timeoutMs, out bool success, out uint roundTripMs)
    {
        success = false;
        roundTripMs = 0;
        if (!IsAvailable || Version < NetworkEchoAbi || string.IsNullOrWhiteSpace(target) ||
            target.Length > 1023 || timeoutMs is 0 or > 5000)
            return false;
        try
        {
            int verdict = spanky_try_icmp_echo(target, timeoutMs, out uint rtt);
            if (verdict is not (1 or 2)) return false;
            success = verdict == 2;
            roundTripMs = rtt;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (SEHException) { return false; }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or InvalidOperationException) { return false; }
    }

    internal static int TryDnsUdpQuery(string address, int port, byte[] request, int timeoutMs,
        byte[] responseBuffer, out int responseLength, out double elapsedMs)
    {
        responseLength = 0;
        elapsedMs = 0;
        if (!IsAvailable || Version < DnsUdpAbi || string.IsNullOrWhiteSpace(address) ||
            address.Length > 63 || port is < 1 or > 65535 || request == null ||
            request.Length is < 12 or > 512 || timeoutMs is < 1 or > 5000 ||
            responseBuffer == null || responseBuffer.Length < 65507)
            return 0;
        try
        {
            int verdict = spanky_try_dns_udp_query(address, (ushort)port, request,
                (nuint)request.Length, (uint)timeoutMs, responseBuffer,
                (nuint)responseBuffer.Length, out nuint length, out ulong elapsedUs);
            if (verdict is not (1 or 2)) return 0;
            if (verdict == 1)
            {
                if (length > (nuint)responseBuffer.Length) return 0;
                responseLength = (int)length;
            }
            elapsedMs = elapsedUs / 1000.0;
            return verdict;
        }
        catch (EntryPointNotFoundException) { return 0; }
        catch (DllNotFoundException) { _available = false; return 0; }
        catch (BadImageFormatException) { _available = false; return 0; }
        catch (SEHException) { return 0; }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or InvalidOperationException) { return 0; }
    }

    internal static bool TrySetInterfaceMtu(uint interfaceIndex, ushort family, uint mtu)
    {
        if (!IsAvailable || interfaceIndex == 0 || (family != 2 && family != 23) ||
            mtu < 576 || mtu > 9000 || (family == 23 && mtu < 1280)) return false;
        try { return spanky_try_set_interface_mtu(interfaceIndex, family, mtu) == 1; }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static IReadOnlyList<(string Name, string Id, uint Type, uint Status, ulong Speed, uint Mtu, uint Ipv4Index, uint Ipv6Index)>? TryGetNetworkAdapterSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_network_adapter_snapshot_utf8(buffer, capacity),
                    ref _networkAdapterSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string Name, string Id, uint Type, uint Status, ulong Speed, uint Mtu, uint Ipv4Index, uint Ipv6Index)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 8 || string.IsNullOrWhiteSpace(fields[0]) || string.IsNullOrWhiteSpace(fields[1]) ||
                        fields[0].Contains('\r') || fields[0].Contains('\n') || fields[1].Contains('\r') || fields[1].Contains('\n') ||
                        !uint.TryParse(fields[2], out uint type) || !uint.TryParse(fields[3], out uint status) ||
                        !ulong.TryParse(fields[4], out ulong speed) || !uint.TryParse(fields[5], out uint mtu) ||
                        !uint.TryParse(fields[6], out uint ipv4Index) || !uint.TryParse(fields[7], out uint ipv6Index))
                        return null;
                    result.Add((fields[0], fields[1], type, status, speed, mtu, ipv4Index, ipv6Index));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static (bool? FullDuplex, bool? RssEnabled, int? ReceiveQueues, bool? RscIpv4)? TryGetNetAdapterCim(string description, string name)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(description) || string.IsNullOrWhiteSpace(name)) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_net_adapter_cim_utf8(description, name,buffer, capacity),
                    ref _netAdapterCimHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                string[] lines = Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length != 1) return null;
                string[] fields = lines[0].TrimEnd('\r').Split('\t');
                if (fields.Length != 4 ||
                    !int.TryParse(fields[0], out int fullDuplex) || !int.TryParse(fields[1], out int rss) ||
                    !int.TryParse(fields[2], out int queues) || !int.TryParse(fields[3], out int rsc) ||
                    fullDuplex is not (-1 or 0 or 1) || rss is not (-1 or 0 or 1) ||
                    rsc is not (-1 or 0 or 1) || queues < -1)
                    return null;
                return (TriState(fullDuplex), TriState(rss), queues == -1 ? null : queues, TriState(rsc));
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Description, long CreationUnixMs)>? TryGetSystemRestoreRecords()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_system_restore_records_utf8(buffer, capacity),
                    ref _systemRestoreRecordsHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                return ParseRestoreRecords(Encoding.UTF8.GetString(bytes));
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    private static IReadOnlyList<(string Description, long CreationUnixMs)>? ParseRestoreRecords(string text)
    {
        var result = new List<(string, long)>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.TrimEnd('\r').Split('\t');
            if (fields.Length != 2 ||
                fields[0].Contains('\r') || fields[0].Contains('\n') ||
                !long.TryParse(fields[1], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out long created) ||
                created < -1)
                return null;
            result.Add((fields[0], created));
        }
        return result;
    }

    internal static IReadOnlyList<(string Name, int InstallState)>? TryGetOptionalFeatureStates()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_optional_feature_states_utf8(buffer, capacity),
                    ref _optionalFeatureStatesHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                return ParseOptionalFeatureStates(Encoding.UTF8.GetString(bytes));
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    private static IReadOnlyList<(string Name, int InstallState)>? ParseOptionalFeatureStates(string text)
    {
        var result = new List<(string, int)>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.TrimEnd('\r').Split('\t');
            if (fields.Length != 2 || string.IsNullOrWhiteSpace(fields[0]) ||
                fields[0].Contains('\r') || fields[0].Contains('\n') ||
                !int.TryParse(fields[1], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out int state) ||
                state < -1)
                return null;
            result.Add((fields[0], state));
        }
        return result;
    }

    private static bool? TriState(int value) => value switch { 1 => true, 0 => false, _ => null };

    /// Memory Compression switch as the PS_MMAgent provider reports it.
    /// `null` means the state is unresolved, which is not the same as disabled.
    internal static bool? TryGetMemoryCompressionState()
    {
        if (!IsAvailable) return null;
        try
        {
            return TriState(spanky_get_memory_compression_state());
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    /// Whether a CIM namespace answers a connect attempt. `null` means the
    /// probe itself could not run, so the caller must not treat it as missing.
    internal static bool? TryIsCimNamespaceAvailable(string namespacePath)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(namespacePath)) return null;
        try
        {
            return TriState(spanky_is_cim_namespace_available(namespacePath));
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    /// Disabled `ms_tcpip6` / `ms_pacer` bindings offered by the binding repair.
    /// `null` means the read failed; an empty list means nothing needs repair.
    internal static IReadOnlyList<(string Name, string ComponentId)>? TryGetDisabledBindings()
    {
        if (!IsAvailable) return null;
        try
        {
            string? text = ReadCimRows((buffer, capacity) => spanky_get_disabled_bindings_utf8(buffer, capacity));
            return text is null ? null : ParseDisabledBindings(text);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    /// Link settings for one adapter. `-3` is a provider-rejected query, `-2` a
    /// class without a row, `-1` an unreadable property; `null` means the whole
    /// read did not run, which is not the same as the adapter being absent.
    internal static (int MediaConnectState, int Rss, int RscIpv4, int RscIpv6, int SelectiveSuspend)?
        TryGetNicLinkSettings(string adapterName)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(adapterName)) return null;
        try
        {
            string? text = ReadCimRows(
                (buffer, capacity) => spanky_get_nic_link_settings_utf8(adapterName, buffer, capacity));
            if (text is null || text.Length == 0) return null;
            string[] fields = text.TrimEnd('\n').TrimEnd('\r').Split('\t');
            if (fields.Length != 5) return null;
            int[] value = new int[5];
            for (int i = 0; i < 5; i++)
                if (!int.TryParse(fields[i], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out value[i]) || value[i] < -3)
                    return null;
            return (value[0], value[1], value[2], value[3], value[4]);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    /// `MediaConnectState` for one adapter, re-read on every call because the
    /// link wait must observe the transition to Up. `null` means the read did
    /// not run, which is not the same as the link being down.
    internal static int? TryGetNicMediaConnectState(string adapterName)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(adapterName)) return null;
        try
        {
            int state = spanky_get_nic_media_connect_state(adapterName);
            return state == -4 ? null : state;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    // Advanced property rows carry instance paths and option lists, so they are
    // the largest CIM answer; a buffer that already fits keeps the read at one
    // query. Only a genuinely oversized answer pays for the second round.
    private const int CimRowsCapacity = 16 * 1024;

    /// Advanced driver properties for one adapter as native TSV rows. `null`
    /// means the read cannot be trusted; an empty string is the honest answer
    /// that the adapter publishes no advanced properties at all.
    internal static string? TryGetNicAdvancedProperties(string adapterName)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(adapterName)) return null;
        try
        {
            return ReadCimRows(
                (buffer, capacity) => spanky_get_nic_advanced_properties_utf8(adapterName, buffer, capacity));
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    // HID discovery is an enumeration of device interfaces, not a query, but it
    // shares the two-step ABI: empty answer means no matching interface and null
    // means the enumeration itself could not be trusted.
    internal static string? TryFindHidControllerPath(ushort vendorId, ushort productId)
    {
        if (!IsAvailable) return null;
        try
        {
            return ReadCimRows(
                (buffer, capacity) => spanky_find_hid_controller_path_utf8(vendorId, productId, buffer, capacity));
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    // One SL-Infinity tachometer transaction on the handle the caller keeps
    // open. 1 fills four RPMs, 2..=7 name which refusal the caller must report
    // in its own words, and -1 means this build has no native HID read so the
    // caller still has its own transaction. The native side writes four 32-bit
    // words, which is exactly the int[] layout.
    internal static int TryLianLiReadFanRpms(nint handle, int[] rpms, out uint detailA, out uint detailB)
    {
        detailA = 0;
        detailB = 0;
        if (!IsAvailable || rpms.Length < 4) return -1;
        try
        {
            return spanky_lianli_read_fan_rpms(handle, rpms, out detailA, out detailB);
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    // NVML is optional: the native side owns the probe cooldown, the cached
    // device handle and the stale-handle recovery, so a 0 answer is final and
    // must not start a second, independent initialization.
    internal static int TryReadNvmlUtilization(out uint gpuPercent)
    {
        gpuPercent = 0;
        if (!IsAvailable) return -1;
        try
        {
            return spanky_read_nvml_utilization(out gpuPercent);
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    internal static int TryReadNvmlTemperature(out uint celsius)
    {
        celsius = 0;
        if (!IsAvailable) return -1;
        try
        {
            return spanky_read_nvml_temperature(out celsius);
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
    }

    internal static void TryShutdownNvml()
    {
        if (!IsAvailable) return;
        try
        {
            spanky_shutdown_nvml();
        }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { _available = false; }
        catch (BadImageFormatException) { _available = false; }
    }

    // WMI can still hold its own reference to the sink after the subscription
    // is stopped, so the trampoline is rooted for the whole process lifetime and
    // only the handler is swapped. A collected delegate would leave WMI calling
    // a freed thunk from one of its worker threads.
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void EventIndication(ulong serial);

    private static readonly EventIndication WmiIndication = serial =>
    {
        // Nothing may unwind into the native COM vtable. The handler already
        // logs its own failures; this is only the last net.
        try { Volatile.Read(ref _wmiIndicationHandler)?.Invoke(serial); }
        catch { }
    };

    private static Action<ulong>? _wmiIndicationHandler;

    /// Subscribes to a CIM event query. `0` means WMI accepted the
    /// registration and the callback is live, any other value means nothing is
    /// running and the caller must watch on its own.
    internal static int TryStartWmiEvents(string scope, string query, Action<ulong> onIndication)
    {
        if (!IsAvailable) return -1;
        Volatile.Write(ref _wmiIndicationHandler, onIndication);
        try
        {
            int started = spanky_wmi_events_start(
                scope, query, Marshal.GetFunctionPointerForDelegate(WmiIndication));
            if (started != 0) Volatile.Write(ref _wmiIndicationHandler, null);
            return started;
        }
        catch (EntryPointNotFoundException)
        {
            Volatile.Write(ref _wmiIndicationHandler, null);
            return -1;
        }
        catch (DllNotFoundException)
        {
            _available = false;
            Volatile.Write(ref _wmiIndicationHandler, null);
            return -1;
        }
        catch (BadImageFormatException)
        {
            _available = false;
            Volatile.Write(ref _wmiIndicationHandler, null);
            return -1;
        }
    }

    internal static void TryStopWmiEvents()
    {
        Volatile.Write(ref _wmiIndicationHandler, null);
        if (!IsAvailable) return;
        try
        {
            spanky_wmi_events_stop();
        }
        catch (EntryPointNotFoundException) { }
        catch (DllNotFoundException) { _available = false; }
        catch (BadImageFormatException) { _available = false; }
    }

    internal static int TryGetWmiEventStatus()
    {
        if (!IsAvailable) return int.MinValue;
        try
        {
            return spanky_wmi_events_last_status();
        }
        catch (EntryPointNotFoundException) { return int.MinValue; }
        catch (DllNotFoundException) { _available = false; return int.MinValue; }
        catch (BadImageFormatException) { _available = false; return int.MinValue; }
    }

    // Authenticode answers stay authoritative or not: 0 carries the signer
    // display name, -3 and -4 are the OS verdict, and -1/-2/-5 mean the native
    // layer produced nothing so the caller must verify on its own.
    private const nuint AuthenticodeSignerCapacity = 4096;

    internal static int TryVerifyAuthenticode(string path, out string signer, out uint status)
    {
        signer = string.Empty;
        status = 0;
        if (!IsAvailable) return -2;
        byte[] buffer = new byte[(int)AuthenticodeSignerCapacity];
        int stage;
        try
        {
            stage = spanky_authenticode_verify(path, buffer, AuthenticodeSignerCapacity, out int raw);
            status = (uint)raw;
        }
        catch (EntryPointNotFoundException) { return -2; }
        catch (DllNotFoundException) { _available = false; return -2; }
        catch (BadImageFormatException) { _available = false; return -2; }
        if (stage != 0) return stage;
        int end = Array.IndexOf(buffer, (byte)0);
        signer = Encoding.UTF8.GetString(buffer, 0, end < 0 ? buffer.Length : end);
        return 0;
    }

    // 0 signed, 1 unsigned, negative values without a metadata verdict.
    internal static int TryReadAuthenticodeSignerMetadata(
        string path, out string signer, out uint status)
    {
        signer = string.Empty;
        status = 0;
        if (!IsAvailable) return -2;
        try
        {
            Span<byte> buffer = stackalloc byte[(int)AuthenticodeSignerCapacity];
            int stage = spanky_authenticode_signer_utf8(
                path, ref MemoryMarshal.GetReference(buffer), AuthenticodeSignerCapacity, out int raw);
            status = (uint)raw;
            if (stage != 0) return stage;
            int end = buffer.IndexOf((byte)0);
            if (end < 0) return -1;
            signer = Encoding.UTF8.GetString(buffer[..end]);
            return 0;
        }
        catch (EntryPointNotFoundException) { return -2; }
        catch (DllNotFoundException) { _available = false; return -2; }
        catch (BadImageFormatException) { _available = false; return -2; }
    }

    // 1 signed, 0 unsigned, -1/-2 without a verdict.
    internal static int TryProbeFileSigned(string path)
    {
        if (!IsAvailable) return -2;
        try
        {
            return spanky_probe_file_signed(path);
        }
        catch (EntryPointNotFoundException) { return -2; }
        catch (DllNotFoundException) { _available = false; return -2; }
        catch (BadImageFormatException) { _available = false; return -2; }
    }

    // 1 carries size, both timestamps and the physical file identity from one
    // handle; 0 is the file system answering that the path is absent; -1 means a
    // refused open proved nothing (locked file, directory, access-denied parent)
    // so the caller must keep its own stat-based verdict.
    internal static int TryReadFileMetadata(string path, out FileMetadataStamp stamp, out uint status)
    {
        stamp = default;
        status = 0;
        if (!IsAvailable) return -1;
        int stage;
        long length = 0;
        ulong creation = 0, lastWrite = 0, identity = 0;
        try
        {
            stage = spanky_get_file_metadata(path, out length, out creation,
                out lastWrite, out identity, out uint raw);
            status = raw;
        }
        catch (EntryPointNotFoundException) { return -1; }
        catch (DllNotFoundException) { _available = false; return -1; }
        catch (BadImageFormatException) { _available = false; return -1; }
        if (stage != 1) return stage;
        stamp = new FileMetadataStamp(true, DateTime.FromFileTimeUtc(unchecked((long)lastWrite)),
            length, DateTime.FromFileTimeUtc(unchecked((long)creation)), identity);
        return stage;
    }

    private static int _logTailHint = 64 * 1024;

    internal static bool TryReadLogTail(
        string path, int maxBytes, int maxLines, CancellationToken token, out string[] lines)
    {
        lines = Array.Empty<string>();
        if (!IsAvailable || Version < LogTailAbi || string.IsNullOrEmpty(path) ||
            path.Length > 32_767 || path.Contains('\0') || maxLines <= 0 || maxLines > 100_000 ||
            maxBytes > 4 * 1024 * 1024)
            return false;
        token.ThrowIfCancellationRequested();

        int[] cancelBox = { 0 };
        CancellationTokenRegistration registration = default;
        GCHandle handle = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            handle = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
            int capacityLimit = Math.Max(4096, maxBytes) + 8 + 4 * maxLines;
            int hint = Math.Min(_logTailHint, capacityLimit);
            bool read = TryReadUtf8Snapshot(
                (buffer, capacity) => spanky_read_log_tail(
                    path, maxBytes, maxLines, handle.AddrOfPinnedObject(), buffer, capacity),
                ref hint, capacityLimit, out byte[] bytes);
            _logTailHint = Math.Max(_logTailHint, hint);
            token.ThrowIfCancellationRequested();
            return read && TryDecodeLogTailPayload(bytes, maxLines, out lines);
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        finally
        {
            if (handle.IsAllocated) handle.Free();
            registration.Dispose();
        }
    }

    private static bool TryDecodeLogTailPayload(byte[] bytes, int maxLines, out string[] lines)
    {
        lines = Array.Empty<string>();
        if (bytes.Length < 8 || !bytes.AsSpan(0, 4).SequenceEqual("LTL1"u8)) return false;
        int count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4, 4));
        if (count < 0 || count > maxLines) return false;
        var result = new string[count];
        int offset = 8;
        for (int index = 0; index < result.Length; index++)
        {
            if (bytes.Length - offset < 4) return false;
            int length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset, 4));
            offset += 4;
            if (length < 0 || length > bytes.Length - offset) return false;
            result[index] = Encoding.UTF8.GetString(bytes, offset, length);
            offset += length;
        }
        if (offset != bytes.Length) return false;
        lines = result;
        return true;
    }

    private const int JournalTailMaxBytes = 16 * 1024 * 1024;
    private static int _journalTailHint = 64 * 1024;

    internal static bool TryReadJournalTail(
        string path, int maxLines, CancellationToken token, out string[] lines)
    {
        lines = Array.Empty<string>();
        if (!IsAvailable || Version < JournalTailAbi || string.IsNullOrEmpty(path) ||
            path.Length > 32_767 || path.Contains('\0') || maxLines <= 0 || maxLines > 100_000)
            return false;

        int[] cancelBox = { 0 };
        CancellationTokenRegistration registration = default;
        GCHandle handle = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            handle = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
            int capacityLimit = JournalTailMaxBytes + 8 + 4 * maxLines;
            int hint = Math.Min(_journalTailHint, capacityLimit);
            bool read = TryReadUtf8Snapshot(
                (buffer, capacity) => spanky_read_journal_tail(
                    path, maxLines, JournalTailMaxBytes, handle.AddrOfPinnedObject(), buffer, capacity),
                ref hint, capacityLimit, out byte[] bytes);
            _journalTailHint = Math.Max(_journalTailHint, hint);
            if (!read)
            {
                token.ThrowIfCancellationRequested();
                return false;
            }
            if (token.IsCancellationRequested && bytes.Length > 8)
                token.ThrowIfCancellationRequested();
            return TryDecodeLogTailPayload(bytes, maxLines, out lines);
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        finally
        {
            if (handle.IsAllocated) handle.Free();
            registration.Dispose();
        }
    }

    internal static bool? TryAreAllTrayIconsPromoted(CancellationToken token)
    {
        if (!IsAvailable || Version < TrayIconsAbi) return null;
        token.ThrowIfCancellationRequested();

        CancellationTokenRegistration registration = default;
        GCHandle handle = default;
        nint cancel = nint.Zero;
        try
        {
            if (token.CanBeCanceled)
            {
                int[] cancelBox = { 0 };
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
                handle = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
                cancel = handle.AddrOfPinnedObject();
            }
            int verdict = spanky_tray_icons_all_promoted(cancel);
            token.ThrowIfCancellationRequested();
            return verdict switch
            {
                1 => true,
                0 => false,
                _ => null,
            };
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        finally
        {
            if (handle.IsAllocated) handle.Free();
            registration.Dispose();
        }
    }

    // The CIM exports are pure queries, so asking for the size first would run
    // the whole WMI enumeration twice. A buffer that already fits is the normal
    // case; only an oversized answer pays for the second round.
    private static int _cimRowsHint = CimRowsCapacity;

    private static string? ReadCimRows(Func<nint, nuint, nint> invoke)
    {
        if (!TryReadUtf8Snapshot(invoke, ref _cimRowsHint, 4 * 1024 * 1024, out byte[] bytes))
            return null;
        return Encoding.UTF8.GetString(bytes);
    }

    private static IReadOnlyList<(string Name, string ComponentId)>? ParseDisabledBindings(string text)
    {
        var result = new List<(string, string)>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.TrimEnd('\r').Split('\t');
            if (fields.Length != 2 || string.IsNullOrWhiteSpace(fields[0]) ||
                string.IsNullOrWhiteSpace(fields[1]) ||
                fields[0].Contains('\r') || fields[0].Contains('\n') ||
                fields[1].Contains('\r') || fields[1].Contains('\n'))
                return null;
            result.Add((fields[0], fields[1]));
        }
        return result;
    }

    private const uint ModernizerServiceStateAbi = 0x000D6200;
    private static int _modernizerServiceStateHint = 64;

    internal readonly record struct ModernizerServiceState(
        bool LltdioManual, bool ArmouryPresent, bool ArmouryDisabled,
        int VendorPresent, int VendorTuned);

    internal static ModernizerServiceState? TryGetModernizerServiceState()
    {
        if (!IsAvailable || Version < ModernizerServiceStateAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_modernizer_service_state_utf8,
                    ref _modernizerServiceStateHint, 256, out byte[] bytes))
                return null;
            string[] lines = Encoding.UTF8.GetString(bytes).Split('\n');
            if (lines.Length != 2 || lines[1].Length != 0) return null;
            string[] fields = lines[0].Split('\t');
            if (fields.Length != 5 ||
                (fields[0] != "0" && fields[0] != "1") ||
                (fields[1] != "0" && fields[1] != "1") ||
                (fields[2] != "0" && fields[2] != "1") ||
                !int.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out int vendorPresent) ||
                !int.TryParse(fields[4], NumberStyles.None, CultureInfo.InvariantCulture, out int vendorTuned) ||
                vendorTuned > vendorPresent || (fields[2] == "1" && fields[1] != "1"))
                return null;
            return new ModernizerServiceState(fields[0] == "1", fields[1] == "1",
                fields[2] == "1", vendorPresent, vendorTuned);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    // The adapter snapshot gained the IPv4 unicast column and started asking the
    // kernel for gateway lists, so readers must not parse an older payload.
    private const uint AdapterSnapshotGatewaysAbi = 0x000D2F00;

    internal static IReadOnlyList<(string Name, string Description, uint Type, bool IsUp, ulong Speed, uint Mtu, uint Ipv4Index, uint Ipv6Index, string? Gateway, string[] Dns, uint Ipv6UnicastCount, string[] Ipv4Unicast)>? TryGetMtuAdapterSnapshot()
    {
        if (!IsAvailable || Version < AdapterSnapshotGatewaysAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_mtu_adapter_snapshot_utf8(buffer, capacity),
                    ref _mtuAdapterSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string Name, string Description, uint Type, bool IsUp, ulong Speed, uint Mtu, uint Ipv4Index, uint Ipv6Index, string? Gateway, string[] Dns, uint Ipv6UnicastCount, string[] Ipv4Unicast)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 12 || string.IsNullOrWhiteSpace(fields[0]) || string.IsNullOrWhiteSpace(fields[1]) ||
                        fields.Take(2).Any(x => x.Contains('\r') || x.Contains('\n')) ||
                        !uint.TryParse(fields[2], out uint type) || !uint.TryParse(fields[3], out uint up) || up > 1 ||
                        !ulong.TryParse(fields[4], out ulong speed) || !uint.TryParse(fields[5], out uint mtu) ||
                        !uint.TryParse(fields[6], out uint ipv4Index) || !uint.TryParse(fields[7], out uint ipv6Index) ||
                        !uint.TryParse(fields[10], out uint ipv6UnicastCount) || ipv6UnicastCount > 256) return null;
                    string? gateway = string.IsNullOrWhiteSpace(fields[8]) ? null : fields[8];
                    if (gateway != null && (!System.Net.IPAddress.TryParse(gateway, out System.Net.IPAddress? parsed) || parsed.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || System.Net.IPAddress.Any.Equals(parsed))) return null;
                    string[] dns = fields[9].Length == 0 ? Array.Empty<string>() : fields[9].Split(',', StringSplitOptions.RemoveEmptyEntries);
                    if (dns.Any(x => !System.Net.IPAddress.TryParse(x, out _))) return null;
                    string[] ipv4Unicast = fields[11].Length == 0 ? Array.Empty<string>() : fields[11].Split(',', StringSplitOptions.RemoveEmptyEntries);
                    if (ipv4Unicast.Any(x => !System.Net.IPAddress.TryParse(x, out System.Net.IPAddress? address) ||
                        address!.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)) return null;
                    result.Add((fields[0], fields[1], type, up == 1, speed, mtu, ipv4Index, ipv6Index, gateway, dns, ipv6UnicastCount, ipv4Unicast));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Name, int Id, long WorkingSetBytes, ulong CpuTicks)>? TryGetProcessSnapshot(
        bool includeCounters, bool requireWorkingSet = false)
    {
        if (!IsAvailable) return null;
        try
        {
            int mode = includeCounters ? (requireWorkingSet ? 2 : 1) : 0;
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_process_snapshot_utf8(buffer, capacity, mode),
                    ref _processSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string Name, int Id, long WorkingSetBytes, ulong CpuTicks)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 4 || string.IsNullOrWhiteSpace(fields[0]) ||
                        fields[0].Contains('\r') || fields[0].Contains('\n') ||
                        !int.TryParse(fields[1], out int id) || id <= 0 ||
                        !long.TryParse(fields[2], out long workingSet) || workingSet < 0 ||
                        !ulong.TryParse(fields[3], out ulong cpuTicks))
                        return null;
                    result.Add((fields[0], id, workingSet, cpuTicks));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Name, int Id, long WorkingSetBytes, ulong CpuTicks, int ThreadCount, bool WorkingSetReadable, bool CpuReadable)>? TryGetProcessCpuSnapshot(
        bool includeThreadCounts = true)
    {
        if (!IsAvailable) return null;
        try
        {
            // Mode 6 renders the same records without walking every thread in
            // the system, which is most of the cost of this snapshot.
            int mode = includeThreadCounts ? 3 : 6;
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_process_snapshot_utf8(buffer, capacity, mode),
                    ref _processCpuSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string, int, long, ulong, int, bool, bool)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 6 || string.IsNullOrWhiteSpace(fields[0]) ||
                        fields[0].Contains('\r') || fields[0].Contains('\n') ||
                        !int.TryParse(fields[1], out int id) || id <= 0 ||
                        !long.TryParse(fields[2], out long workingSet) || workingSet < 0 ||
                        !ulong.TryParse(fields[3], out ulong cpuTicks) ||
                        !int.TryParse(fields[4], out int threadCount) || threadCount < 0 ||
                        !uint.TryParse(fields[5], out uint status) || (status & ~3u) != 0)
                        return null;
                    result.Add((fields[0], id, workingSet, cpuTicks,
                        threadCount, (status & 1) != 0, (status & 2) != 0));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Name, int Id, long PrivateBytes, ulong CpuTicks, long WorkingSetBytes)>?
        TryGetProcessUsageSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            const int mode = 5;
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_process_snapshot_utf8(buffer, capacity, mode),
                    ref _processUsageSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string, int, long, ulong, long)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 6 || string.IsNullOrWhiteSpace(fields[0]) ||
                        !int.TryParse(fields[1], out int id) || id <= 0 ||
                        !long.TryParse(fields[2], out long privateBytes) || privateBytes < 0 ||
                        !ulong.TryParse(fields[3], out ulong cpuTicks) ||
                        !long.TryParse(fields[4], out long workingSet) || workingSet < 0 ||
                        fields[5] != "3")
                        return null;
                    result.Add((fields[0], id, privateBytes, cpuTicks, workingSet));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal const int ActivityProcessSnapshotTopCount = 30;

    internal static IReadOnlyList<(string Name, int Id, long WorkingSetBytes)>? TryGetTopWorkingSetSnapshot()
    {
        if (!IsAvailable) return null;
        try
        {
            const int mode = 4;
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_process_snapshot_utf8(buffer, capacity, mode),
                    ref _topWorkingSetSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                string text = Encoding.UTF8.GetString(bytes);
                if (text.Length == 0) return Array.Empty<(string, int, long)>();
                if (text[^1] != '\n') return null;
                var result = new List<(string, int, long)>(ActivityProcessSnapshotTopCount);
                ReadOnlySpan<char> remaining = text.AsSpan();
                while (!remaining.IsEmpty)
                {
                    int newline = remaining.IndexOf('\n');
                    if (newline < 0) return null;
                    ReadOnlySpan<char> line = remaining[..newline];
                    if (!line.IsEmpty && line[^1] == '\r') line = line[..^1];
                    if (line.IsEmpty)
                    {
                        remaining = remaining[(newline + 1)..];
                        continue;
                    }
                    int first = line.IndexOf('\t');
                    if (first <= 0) return null;
                    int second = line[(first + 1)..].IndexOf('\t');
                    if (second < 0) return null;
                    second += first + 1;
                    int third = line[(second + 1)..].IndexOf('\t');
                    if (third < 0) return null;
                    third += second + 1;
                    if (line[(third + 1)..].IndexOf('\t') >= 0 ||
                        !int.TryParse(line[(first + 1)..second], NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id <= 0 ||
                        !long.TryParse(line[(second + 1)..third], NumberStyles.None, CultureInfo.InvariantCulture, out long workingSet) || workingSet < 0 ||
                        !ulong.TryParse(line[(third + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out _))
                        return null;
                    string name = line[..first].ToString();
                    if (string.IsNullOrWhiteSpace(name)) return null;
                    result.Add((name, id, workingSet));
                    remaining = remaining[(newline + 1)..];
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<(string Name, int Count, long WorkingSetBytes, double CpuSeconds)>?
        TryGetNamedProcessAggregate(IReadOnlySet<string> names, bool includeCounters)
    {
        if (!IsAvailable || names.Count == 0) return null;
        byte[] nameBytes = Encoding.UTF8.GetBytes(string.Join('\n', names));
        if (nameBytes.Length == 0 || nameBytes.Length > 1024 * 1024) return null;
        nint nameBuffer = Marshal.AllocHGlobal(nameBytes.Length);
        try
        {
            Marshal.Copy(nameBytes, 0, nameBuffer, nameBytes.Length);
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_named_process_aggregate_utf8(buffer, capacity, nameBuffer, (nuint)nameBytes.Length, includeCounters ? 1 : 0),
                    ref _namedProcessAggregateHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string, int, long, double)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 4 || string.IsNullOrWhiteSpace(fields[0]) ||
                        !int.TryParse(fields[1], out int count) || count <= 0 ||
                        !long.TryParse(fields[2], out long workingSet) || workingSet < 0 ||
                        !ulong.TryParse(fields[3], out ulong cpuTicks))
                        return null;
                    result.Add((fields[0], count, workingSet, cpuTicks / 10_000_000d));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
        finally { Marshal.FreeHGlobal(nameBuffer); }
    }

    internal static IReadOnlyList<(string Name, int Id)>? TryGetNamedProcessIds(IReadOnlySet<string> names)
    {
        if (!IsAvailable || names.Count == 0) return null;
        byte[] nameBytes = Encoding.UTF8.GetBytes(string.Join('\n', names));
        if (nameBytes.Length == 0 || nameBytes.Length > 1024 * 1024) return null;
        nint nameBuffer = Marshal.AllocHGlobal(nameBytes.Length);
        try
        {
            Marshal.Copy(nameBytes, 0, nameBuffer, nameBytes.Length);
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_named_process_ids_utf8(buffer, capacity, nameBuffer, (nuint)nameBytes.Length),
                    ref _namedProcessIdsHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(string, int)>();
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] fields = line.TrimEnd('\r').Split('\t');
                    if (fields.Length != 2 || string.IsNullOrWhiteSpace(fields[0]) ||
                        fields[0].Contains('\r') || fields[0].Contains('\n') ||
                        !int.TryParse(fields[1], out int id) || id <= 0) return null;
                    result.Add((fields[0], id));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
        finally { Marshal.FreeHGlobal(nameBuffer); }
    }

    public static IReadOnlyList<DeviceInfo>? TryGetPresentDevices()
    {
        if (!IsAvailable) return null;
        return ReadPresentDevices(
            (buffer, capacity) => spanky_get_present_devices_utf8(buffer, capacity),
            ref _presentDevicesHint, allowEmpty: false);
    }

    internal static IReadOnlyList<DeviceInfo>? TryGetUsbHidDeviceCandidates()
    {
        if (!IsAvailable || Version < PresentDeviceCandidateAbi) return null;
        return ReadPresentDevices(
            (buffer, capacity) => spanky_get_usb_hid_device_candidates_utf8(buffer, capacity),
            ref _usbHidDeviceCandidatesHint, allowEmpty: true);
    }

    internal static (int total, int enabled)? TryGetUsbHidPowerCounts()
    {
        if (!IsAvailable || Version < UsbHidPowerAbi) return null;
        try
        {
            if (spanky_get_usb_hid_power_counts(out uint total, out uint enabled) != 1 ||
                total > int.MaxValue || enabled > total)
                return null;
            return ((int)total, (int)enabled);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
    }

    private static IReadOnlyList<DeviceInfo>? ReadPresentDevices(
        Func<nint, nuint, nint> read, ref int hintBytes, bool allowEmpty)
    {
        try
        {
            if (!TryReadUtf8Snapshot(read, ref hintBytes, 8 * 1024 * 1024, out byte[] bytes))
                return null;
            string text = Encoding.UTF8.GetString(bytes);
            var list = new List<DeviceInfo>(256);
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] p = line.Split('\t');
                if (p.Length != 5 || !int.TryParse(p[4], out int problemCode)) return null;
                list.Add(new DeviceInfo(p[0], p[1], p[2], Present: true,
                    string.IsNullOrWhiteSpace(p[3]) ? "Unknown" : p[3], problemCode));
            }
            return list.Count == 0 && !allowEmpty ? null : list;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (Exception) { return null; }
    }

    public static IReadOnlyList<string>? TryGetDisconnectedUsbHidDeviceIds()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_disconnected_usb_hid_utf8(buffer, capacity),
                    ref _disconnectedUsbHidHint, 8 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<string>();
                foreach (string raw in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string id = raw.TrimEnd('\r');
                    if (!id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) &&
                        !id.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase)) return null;
                    if (id.Contains('\t') || id.Contains('\r') || id.Contains('\n')) return null;
                    result.Add(id);
                }
                return result.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    // wevtutil el is a child process whose whole output is text, so a locale or
    // layout change can stop the parse while the channels stay registered. One
    // EvtOpenChannelEnum pass answers the same question; null is no verdict and
    // keeps the caller on the process fallback instead of inventing an empty
    // channel list, which a maintenance action would read as "already clear".
    internal static IReadOnlyList<string>? TryGetEventLogChannels()
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_event_log_channels_utf8(buffer, capacity),
                    ref _eventLogChannelsHint, 8 * 1024 * 1024, out byte[] bytes))
                return null;
            var result = new List<string>();
            foreach (string raw in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string channel = raw.TrimEnd('\r');
                if (channel.Length == 0 || channel.Length > 256) return null;
                if (channel.Contains('\t') || channel.Contains('\r') || channel.Contains('\0')) return null;
                result.Add(channel);
            }
            if (result.Count == 0) return null;
            return result.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal readonly record struct WindowsUpdateErrorSummary(int Count, string LastError);

    internal static WindowsUpdateErrorSummary? TryGetWindowsUpdateErrors()
    {
        if (!IsAvailable || Version < WindowsUpdateErrorsAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot(spanky_get_windows_update_errors_utf8,
                    ref _windowsUpdateErrorsHint, 256 * 1024, out byte[] bytes))
                return null;
            string text = new UTF8Encoding(false, true).GetString(bytes);
            int separator = text.IndexOf('\n');
            if (separator <= 0 ||
                !int.TryParse(text.AsSpan(0, separator), out int count) || count is < 0 or > 80)
                return null;
            return new WindowsUpdateErrorSummary(count, text[(separator + 1)..]);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (DecoderFallbackException) { return null; }
        catch (OverflowException) { return null; }
    }

    // The channel list was one enumerator but clearing stayed one child process
    // per channel, so a sweep over the registered channels cost hundreds of
    // launches. `EvtClearLog` with no session and no backup file is exactly what
    // `wevtutil cl` calls, so the Win32 code answers with the verdict the exit
    // code used to carry. False means NativeCore did not answer at all and the
    // caller keeps its process fallback.
    private const uint EventLogClearAbi = 0x000D3100;

    internal static bool TryClearEventLogChannel(string? channel, out int code)
    {
        code = -1;
        if (!IsAvailable || Version < EventLogClearAbi) return false;
        if (string.IsNullOrEmpty(channel)) return false;
        try
        {
            code = spanky_clear_event_log(channel);
            return code != -1;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // pnputil /enum-devices /disconnected costs a child process on every read
    // and its text layout is locale dependent, so the filter parse can silently
    // stop matching while the devices remain. One SetupAPI pass over the present
    // and all-devnode sets answers the same question; null keeps the caller on
    // the process fallback instead of inventing an empty device list.
    internal static IReadOnlyList<string>? TryGetDisconnectedDevices(string? classFilter)
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_disconnected_devices_utf8(classFilter, buffer, capacity),
                    ref _disconnectedDevicesHint, 8 * 1024 * 1024, out byte[] bytes))
                return null;
            var result = new List<string>();
            foreach (string raw in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string id = raw.TrimEnd('\r');
                if (!id.Contains('\\') || id.Contains('\t') || id.Contains('\r') || id.Contains('\n')) return null;
                result.Add(id);
            }
            return result.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    public static bool TryRemoveDisconnectedUsbHidDevice(string instanceId, out int error)
    {
        error = -1;
        if (!IsAvailable) return false;
        try
        {
            int result = spanky_remove_disconnected_usb_hid_device(instanceId);
            if (result == 1) return true;
            error = result;
            return false;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // The full inventory walk is bounded by a flag the native loop reads once
    // per device, so a caller that abandons the read does not need a child
    // process to kill: the walk stops by itself and reports no verdict.
    internal static IReadOnlyList<(string DeviceId, string Name, string DeviceClass,
        string Manufacturer, string Provider, string Version, long DateFileTime,
        string InfName, bool Signed, int ErrorCode, string Category)>? TryGetDriverInventory(
        CancellationToken token = default)
    {
        if (!IsAvailable || Version < DriverInventoryCancelAbi) return null;

        var cancelBox = new int[1];
        GCHandle pinned = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
        CancellationTokenRegistration registration = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            nint cancelAddress = pinned.AddrOfPinnedObject();
            return ParseDriverInventoryRows(
                (buffer, capacity) => spanky_get_driver_inventory_utf8(cancelAddress, buffer, capacity),
                ref _driverInventoryHint, token);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
        finally
        {
            registration.Dispose();
            pinned.Free();
        }
    }

    // A single GPU name or disk-driver map must not rebuild driver metadata for
    // every present device, so the same rows are read through a class filter.
    internal static IReadOnlyList<(string DeviceId, string Name, string DeviceClass,
        string Manufacturer, string Provider, string Version, long DateFileTime,
        string InfName, bool Signed, int ErrorCode, string Category)>? TryGetDeviceInventory(
        string deviceClass, CancellationToken token = default)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(deviceClass) ||
            Version < DriverCategoryAbi) return null;
        try
        {
            return ParseDriverInventoryRows(
                (buffer, capacity) => spanky_get_device_inventory_utf8(deviceClass, buffer, capacity),
                ref _deviceInventoryHint, token);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static IReadOnlyList<DeviceInfo>? TryGetPresentDevicesByClass(
        string deviceClass, CancellationToken token = default)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(deviceClass) ||
            Version < DriverCategoryAbi) return null;
        try
        {
            var rows = ParseDriverInventoryRows(
                (buffer, capacity) => spanky_get_device_inventory_utf8(deviceClass, buffer, capacity),
                ref _deviceInventoryHint, token, useInstanceIdForMissingName: false);
            if (rows is null) return null;
            return rows.Select(row => new DeviceInfo(row.Item1, row.Item3, row.Item2,
                Present: true, row.Item4, row.Item10)).ToArray();
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    // The Debloater group of a package is decided from its name alone, and the
    // rows that carry the name are already enumerated, so the label is answered
    // natively. `System` is not answered: it is the protection verdict, and a
    // protection rule must stay readable in the managed caller that enforces it.
    private const uint InstalledAppGroupAbi = 0x000D3400;

    internal static bool TryClassifyInstalledApp(string packageName, out int category)
    {
        category = -1;
        if (!IsAvailable || string.IsNullOrEmpty(packageName) ||
            Version < InstalledAppGroupAbi) return false;
        try
        {
            int result = spanky_classify_installed_app(packageName);
            if (result is < 0 or > 5) return false;
            category = result;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    [Flags]
    internal enum ServiceRegistryFields
    {
        ImagePath = 0x1,
        Type = 0x2,
        Start = 0x4,
        EnumCount = 0x8,
        ServiceDll = 0x10,
        All = ImagePath | Type | Start | EnumCount | ServiceDll,
    }

    internal readonly record struct ServiceRegistryRow(
        string Name, string? ImagePath, int? Type, int? Start, int? EnumCount, string? ServiceDll);

    // One service configuration read costs the managed path up to six registry
    // transitions plus a RegistryKey object per subkey, and the safety policy
    // needs "absent" apart from "empty". The export answers every requested
    // field in one call; null means no verdict and the caller keeps its
    // managed read, so this never invents a value the key does not have.
    internal static ServiceRegistryRow? TryReadServiceRegistry(
        string service, ServiceRegistryFields fields)
    {
        if (!IsAvailable || string.IsNullOrEmpty(service) || service.Length > 255 ||
            fields == 0 || (fields & ~ServiceRegistryFields.All) != 0)
            return null;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_read_service_registry_utf8(
                        service, (uint)fields, buffer, capacity),
                    ref _serviceRegistryHint, 64 * 1024, out byte[] bytes))
                return null;
            string text = Encoding.UTF8.GetString(bytes);
            if (!text.EndsWith('\n') || text.Count(x => x == '\n') != 1) return null;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 6 || cells[0] != service) return null;
            if (!TryReadServiceRegistryCell(cells[1], out string? imagePath) ||
                !TryReadServiceRegistryCell(cells[4], out string? serviceDll) ||
                !TryReadServiceRegistryNumber(cells[2], out int? type) ||
                !TryReadServiceRegistryNumber(cells[3], out int? start) ||
                !TryReadServiceRegistryNumber(cells[5], out int? enumCount))
                return null;
            if (((fields & ServiceRegistryFields.ImagePath) == 0) != (imagePath == null) ||
                ((fields & ServiceRegistryFields.Type) == 0) != (type == null) ||
                ((fields & ServiceRegistryFields.Start) == 0) != (start == null) ||
                ((fields & ServiceRegistryFields.EnumCount) == 0) != (enumCount == null) ||
                ((fields & ServiceRegistryFields.ServiceDll) == 0) != (serviceDll == null))
                return null;
            return new ServiceRegistryRow(service, imagePath, type, start, enumCount, serviceDll);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal readonly record struct AutoServiceRow(string Name, string ImagePath);

    internal static IReadOnlyList<AutoServiceRow>? TryGetAutoServiceRows()
    {
        if (!IsAvailable || Version < AutoServiceRowsAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot(
                    spanky_get_auto_service_rows_utf8,
                    ref _autoServiceRowsHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;
            if (bytes.Length == 0) return Array.Empty<AutoServiceRow>();
            if (bytes[^1] != (byte)'\n') return null;
            var rows = new List<AutoServiceRow>(32);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int lineStart = 0;
            while (lineStart < bytes.Length)
            {
                int newline = bytes.AsSpan(lineStart).IndexOf((byte)'\n');
                if (newline < 0) return null;
                ReadOnlySpan<byte> line = bytes.AsSpan(lineStart, newline);
                int tab = line.IndexOf((byte)'\t');
                if (tab <= 0 || line[(tab + 1)..].IndexOf((byte)'\t') >= 0) return null;
                if (!TryDecodeCatalogCell(line[..tab], out string? name) ||
                    !TryDecodeCatalogCell(line[(tab + 1)..], out string? imagePath) ||
                    name == null || name.Length == 0 || imagePath == null || !names.Add(name))
                    return null;
                rows.Add(new AutoServiceRow(name, imagePath));
                if (rows.Count > 65536) return null;
                lineStart += newline + 1;
            }
            return rows;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (Exception) { return null; }
    }

    internal static bool TryReadServiceCatalog(out ServiceInfo[] services)
    {
        services = Array.Empty<ServiceInfo>();
        if (!IsAvailable || Version < ServiceCatalogAbi) return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_service_catalog_utf8(buffer, capacity),
                    ref _serviceCatalogHint, 4 * 1024 * 1024, out byte[] bytes))
                return false;
            if (bytes.Length == 0) return true;
            if (bytes[^1] != (byte)'\n') return false;
            var list = new List<ServiceInfo>(512);
            int lineStart = 0;
            while (lineStart < bytes.Length)
            {
                int newline = bytes.AsSpan(lineStart).IndexOf((byte)'\n');
                if (newline < 0) return false;
                ReadOnlySpan<byte> line = bytes.AsSpan(lineStart, newline);
                int first = line.IndexOf((byte)'\t');
                if (first <= 0) return false;
                int second = line[(first + 1)..].IndexOf((byte)'\t');
                if (second < 0) return false;
                second += first + 1;
                if (second == first + 1) return false;
                int third = line[(second + 1)..].IndexOf((byte)'\t');
                if (third < 0) return false;
                third += second + 1;
                if (third == second + 1 || line[(third + 1)..].IndexOf((byte)'\t') >= 0)
                    return false;
                if (!TryDecodeCatalogCell(line[..first], out string? name) ||
                    !TryDecodeCatalogCell(line[(second + 1)..third], out string? displayName) ||
                    !TryDecodeCatalogCell(line[(third + 1)..], out string? imagePath) ||
                    name == null || name.Length == 0 || displayName == null || imagePath == null ||
                    !Utf8Parser.TryParse(line[(first + 1)..second], out int startType, out int consumed) ||
                    consumed != second - first - 1)
                    return false;
                list.Add(new ServiceInfo(name, displayName, startType, imagePath));
                lineStart += newline + 1;
            }
            services = list.ToArray();
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (OverflowException) { return false; }
    }

    private static bool TryDecodeCatalogCell(ReadOnlySpan<byte> cell, out string? value)
    {
        value = null;
        if (cell.SequenceEqual("-"u8)) return false;
        if (cell.SequenceEqual("~"u8)) { value = string.Empty; return true; }
        value = Encoding.UTF8.GetString(cell);
        if (value.IndexOf('^') >= 0) value = DecodeCell(value);
        return value != null;
    }

    // `-` absent, `~` present but empty, `^` escapes a literal leading sigil.
    private static bool TryReadServiceRegistryCell(string cell, out string? value)
    {
        value = cell switch
        {
            "-" => null,
            "~" => string.Empty,
            ['^', ..var rest] => rest,
            _ => cell,
        };
        return true;
    }

    private static bool TryReadServiceRegistryNumber(string cell, out int? value)
    {
        if (cell == "-") { value = null; return true; }
        if (!int.TryParse(cell, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int parsed))
        { value = null; return false; }
        value = parsed;
        return true;
    }

    /// Aggregate totals for one rooted, reparse-safe recursive directory walk.
    internal readonly record struct DirectoryUsage(
        long Files, long Bytes, long Directories, long ReparseSkipped, long Errors);

    /// Reads recursive directory usage in a single native pass.
    ///
    /// The managed scan paid three metadata round trips per file — enumeration,
    /// reparse check and length stat — although the directory record already
    /// carries attributes and size. A row is accepted only when the walk stayed
    /// inside its depth cap; every other answer leaves the caller's traversal in
    /// charge, which is also the path that reports cancellation.
    internal static bool TryGetDirectoryUsage(
        string root, CancellationToken token, out DirectoryUsage usage)
    {
        usage = default;
        if (!IsAvailable || string.IsNullOrWhiteSpace(root) || root.Length > 32_767)
            return false;

        var cancelBox = new int[1];
        GCHandle pinned = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
        CancellationTokenRegistration registration = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            nint cancelAddress = pinned.AddrOfPinnedObject();
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_directory_usage_utf8(
                        root, cancelAddress, buffer, capacity),
                    ref _directoryUsageHint, 4 * 1024, out byte[] bytes))
                return false;

            string text = Encoding.UTF8.GetString(bytes);
            if (!text.EndsWith('\n') || text.Count(x => x == '\n') != 1) return false;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 6) return false;
            if (!TryParseUsageCell(cells[0], out long files) ||
                !TryParseUsageCell(cells[1], out long totalBytes) ||
                !TryParseUsageCell(cells[2], out long directories) ||
                !TryParseUsageCell(cells[3], out long reparseSkipped) ||
                !TryParseUsageCell(cells[4], out long errors) ||
                !TryParseUsageCell(cells[5], out long depthLimited) ||
                depthLimited != 0)
                return false;

            usage = new DirectoryUsage(files, totalBytes, directories, reparseSkipped, errors);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { return false; }
        catch (BadImageFormatException) { return false; }
        finally
        {
            registration.Dispose();
            pinned.Free();
        }
    }

    private static bool TryParseUsageCell(string cell, out long value) =>
        long.TryParse(cell, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out value);

    private const uint NtfsCompressionAbi = 0x000D3200;

    /// Counters for one NTFS compression sweep over a directory tree.
    internal readonly record struct NtfsCompressionSweep(
        long Entries, long Applied, long Already, long Skipped, long Failed, int LastError);

    /// Sets or clears the NTFS compression state of every entry under `root`.
    ///
    /// `compact.exe /C|/U /S:"root" /I /Q "root\*"` is not a volume call: it is
    /// one `FSCTL_SET_COMPRESSION` per entry, so NativeCore makes the same pass
    /// without a child process and without the tool's own traversal. `false`
    /// means no verdict — a root that could not be inspected or is itself a
    /// link, a sweep the caller cancelled, or a tree the walk refused to cover
    /// partially — and then the caller keeps the tool. `Failed` mirrors the
    /// tool's `/I`: an entry that could not be touched is counted, not fatal,
    /// and `Skipped` counts the reparse points the tool likewise leaves alone.
    ///
    /// The export has no sizing mode, because a query must not run a mutation
    /// it cannot report; the row is bounded, so one fixed buffer is enough.
    internal static bool TrySetNtfsCompression(
        string root, bool compress, CancellationToken token, out NtfsCompressionSweep sweep)
    {
        sweep = default;
        if (!IsAvailable || Version < NtfsCompressionAbi ||
            string.IsNullOrWhiteSpace(root) || root.Length > 32_767)
            return false;

        var cancelBox = new int[1];
        byte[] row = new byte[NtfsCompressionRowBytes];
        GCHandle pinned = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
        GCHandle rowPinned = GCHandle.Alloc(row, GCHandleType.Pinned);
        CancellationTokenRegistration registration = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            nint written = spanky_set_ntfs_compression(
                root, compress ? 1 : 0, pinned.AddrOfPinnedObject(),
                rowPinned.AddrOfPinnedObject(), (nuint)row.Length);
            if (written < 0 || written > row.Length - 1) return false;

            string text = Encoding.UTF8.GetString(row, 0, (int)written);
            if (!text.EndsWith('\n') || text.Count(x => x == '\n') != 1) return false;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 6) return false;
            if (!TryParseUsageCell(cells[0], out long entries) ||
                !TryParseUsageCell(cells[1], out long applied) ||
                !TryParseUsageCell(cells[2], out long already) ||
                !TryParseUsageCell(cells[3], out long skipped) ||
                !TryParseUsageCell(cells[4], out long failed) ||
                !int.TryParse(cells[5], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out int lastError))
                return false;

            sweep = new NtfsCompressionSweep(entries, applied, already, skipped, failed, lastError);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { return false; }
        catch (BadImageFormatException) { return false; }
        finally
        {
            registration.Dispose();
            rowPinned.Free();
            pinned.Free();
        }
    }

    /// One temporary-file sweep as the core's single enumeration pass reported it.
    internal readonly record struct TempSweepCounters(
        long Visited, long Eligible, long Removed, long Skipped, long Failed,
        long EligibleBytes, long RemovedBytes, bool Truncated);

    private const uint TempSweepAbi = 0x000D7E00;

    /// Bounded row: eight counters of at most twenty digits, seven tabs, newline
    /// and NUL. It is the same bound the core proves for one sweep row.
    private const int TempSweepRowBytes = 8 * 20 + 7 + 2;

    /// Counts, and optionally removes, the files a temporary sweep may touch in
    /// one native pass.
    ///
    /// The managed traversal pays a metadata round trip per entry for flags,
    /// timestamp and length although the enumeration record carries all three, so
    /// the core decides from the record and never materialises the path list: the
    /// preview and the delete both report only counters. `false` means no verdict
    /// — a root the core will not open, a sweep the caller cancelled, or a tree
    /// deeper than the walk may descend — and then the caller keeps its own
    /// traversal, which is also the path that reports cancellation.
    ///
    /// The export has no sizing mode because `delete` makes it a mutation: a call
    /// that cannot receive its answer must not remove files and report nothing.
    internal static bool TrySweepTempFiles(
        string root, bool delete, TimeSpan minimumAge, int maxVisited, int maxDirectories,
        CancellationToken token, out TempSweepCounters counters)
    {
        counters = default;
        if (!IsAvailable || Version < TempSweepAbi ||
            string.IsNullOrWhiteSpace(root) || root.Length > 32_767 ||
            minimumAge < TimeSpan.Zero || maxVisited < 1 || maxDirectories < 1)
            return false;

        var cancelBox = new int[1];
        byte[] row = new byte[TempSweepRowBytes];
        GCHandle pinned = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
        GCHandle rowPinned = GCHandle.Alloc(row, GCHandleType.Pinned);
        CancellationTokenRegistration registration = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            nint written = spanky_sweep_temp_files_utf8(
                root, delete ? 1 : 0, minimumAge.Ticks, maxVisited, maxDirectories,
                pinned.AddrOfPinnedObject(), rowPinned.AddrOfPinnedObject(), (nuint)row.Length);
            if (written < 0 || written > row.Length - 1) return false;

            string text = Encoding.UTF8.GetString(row, 0, (int)written);
            if (!text.EndsWith('\n') || text.Count(x => x == '\n') != 1) return false;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 8) return false;
            if (!TryParseUsageCell(cells[0], out long visited) ||
                !TryParseUsageCell(cells[1], out long eligible) ||
                !TryParseUsageCell(cells[2], out long removed) ||
                !TryParseUsageCell(cells[3], out long skipped) ||
                !TryParseUsageCell(cells[4], out long failed) ||
                !TryParseUsageCell(cells[5], out long eligibleBytes) ||
                !TryParseUsageCell(cells[6], out long removedBytes) ||
                !TryParseUsageCell(cells[7], out long truncated))
                return false;

            counters = new TempSweepCounters(visited, eligible, removed, skipped, failed,
                eligibleBytes, removedBytes, truncated != 0);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { return false; }
        catch (BadImageFormatException) { return false; }
        finally
        {
            registration.Dispose();
            rowPinned.Free();
            pinned.Free();
        }
    }

    /// One registry value as the native enumeration reported it.
    ///
    /// `Value` carries the same managed shape `RegistryKey.GetValue` produces for
    /// the kind, so callers classify a native row and a fallback row identically.
    internal readonly record struct RegistryValueRow(string Name, int Kind, object? Value);

    internal readonly record struct AudioEndpointId(bool IsOutput, string Id);

    /// Přečte existující Render/Capture endpointy FxProperties jedním native průchodem.
    /// Null znamená, že není spolehlivý verdikt a zůstává řízení u managed enumerace.
    internal static IReadOnlyList<AudioEndpointId>? TryReadAudioEndpoints(CancellationToken token)
    {
        if (!IsAvailable || Version < AudioEndpointsAbi) return null;
        token.ThrowIfCancellationRequested();

        var cancelBox = new int[1];
        GCHandle pinned = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
        CancellationTokenRegistration registration = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(
                    static state => Volatile.Write(ref ((int[])state!)[0], 1), cancelBox);
            bool read = TryReadUtf8Snapshot(
                (buffer, capacity) => spanky_audio_endpoint_ids_utf8(
                    pinned.AddrOfPinnedObject(), buffer, capacity),
                ref _audioEndpointIdsHint, 1024 * 1024, out byte[] bytes);
            token.ThrowIfCancellationRequested();
            if (!read) return null;

            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.Length == 0) return Array.Empty<AudioEndpointId>();
            if (!text.EndsWith('\n')) return null;
            string[] lines = text[..^1].Split('\n');
            if (lines.Length > 4096) return null;
            var endpoints = new List<AudioEndpointId>(lines.Length);
            foreach (string line in lines)
            {
                token.ThrowIfCancellationRequested();
                string[] cells = line.Split('\t');
                if (cells.Length != 2 || (cells[0] != "R" && cells[0] != "C")) return null;
                string? id = DecodeCell(cells[1]);
                if (string.IsNullOrEmpty(id) || id.Length > 255 || id.Contains('\\') ||
                    id.Any(char.IsControl) || !Guid.TryParse(id, out _))
                    return null;
                endpoints.Add(new AudioEndpointId(cells[0][0] == 'R', id!));
            }
            return endpoints;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (System.Text.DecoderFallbackException) { return null; }
        finally
        {
            registration.Dispose();
            pinned.Free();
        }
    }

    /// Reads every value of one registry key in a single native pass.
    ///
    /// The managed read opens a base key and a subkey, enumerates the names and
    /// then looks each name up again, roughly two registry calls per value.
    /// `RegEnumValueW` returns name, kind and data together, so one open plus one
    /// call per value covers the key. A null answer means no verdict: an
    /// unopenable key, a truncated enumeration or a value whose stored byte count
    /// contradicts its own type, where guessing would silently change a startup
    /// entry. Value order follows the enumeration, which is the order the
    /// managed name list uses.
    internal static IReadOnlyList<RegistryValueRow>? TryReadRegistryKeyValues(
        RegistryHive hive, RegistryView view, string subkey)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(subkey)) return null;
        if (!TryNativeHiveView(hive, view, out int nativeHive, out uint nativeView)) return null;

        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_read_registry_key_values_utf8(
                        nativeHive, nativeView, subkey, buffer, capacity),
                    ref _registryKeyValuesHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;

            string text = Encoding.UTF8.GetString(bytes);
            if (text.Length != 0 && !text.EndsWith('\n')) return null;
            var rows = new List<RegistryValueRow>();
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] cells = line.Split('\t');
                if (cells.Length != 3) return null;
                string? name = DecodeCell(cells[0]);
                if (name is null || !int.TryParse(cells[1], out int kind)) return null;
                if (!TryDecodeValue(kind, cells[2], out object? value)) return null;
                rows.Add(new RegistryValueRow(name, kind, value));
            }
            return rows;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { return null; }
        catch (BadImageFormatException) { return null; }
    }

    /// Maps the managed hive and view onto the integers the registry exports
    /// accept. A combination outside that set answers false, so a caller reads
    /// managed rather than sending a code the ABI has no meaning for.
    private static bool TryNativeHiveView(RegistryHive hive, RegistryView view,
        out int nativeHive, out uint nativeView)
    {
        nativeHive = hive switch
        {
            RegistryHive.LocalMachine => 0,
            RegistryHive.CurrentUser => 1,
            RegistryHive.Users => 2,
            RegistryHive.ClassesRoot => 3,
            _ => -1,
        };
        nativeView = view switch
        {
            RegistryView.Default => 0,
            RegistryView.Registry64 => 1,
            RegistryView.Registry32 => 2,
            _ => 3,
        };
        return nativeHive >= 0 && nativeView <= 2;
    }

    /// One registry value the native core answered for, or the proof that the
    /// opened key does not carry it.
    internal readonly record struct RegistryValueReading(bool Present, int Kind, object? Value);

    /// Reads a single registry value through one key open and one query.
    ///
    /// The managed question "what is this value and what type is it" costs a
    /// base-key open, a value lookup, an enumeration of every value name to prove
    /// the name exists and a separate kind query — on a key such as
    /// `SYSTEM\CurrentControlSet\Control` that is dozens of registry calls to read
    /// one setting. `RegQueryValueExW` returns the type and the data of a named
    /// value together, so this read stays at two calls whatever the key holds.
    ///
    /// A null answer means no verdict — a key that could not be opened or stored
    /// bytes that contradict their own type — and the caller must fall back: an
    /// unreadable key reported as an absent value would let a policy overwrite a
    /// setting it never saw. `Present == false` is different, because there the
    /// key opened and simply does not carry the name.
    internal static RegistryValueReading? TryReadRegistryValue(
        RegistryHive hive, RegistryView view, string subkey, string name)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(subkey) || name is null) return null;
        if (!TryNativeHiveView(hive, view, out int nativeHive, out uint nativeView)) return null;

        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_read_registry_value_utf8(
                        nativeHive, nativeView, subkey, name, buffer, capacity),
                    ref _registryValueHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;

            string text = Encoding.UTF8.GetString(bytes);
            // A present row always carries a tab, so a lone dash cannot be a
            // value whose data happens to look like the absence marker.
            if (text == "-\n") return new RegistryValueReading(false, 0, null);
            if (!text.EndsWith('\n')) return null;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 2 || !int.TryParse(cells[0], out int kind)) return null;
            if (!TryDecodeValue(kind, cells[1], out object? value)) return null;
            return new RegistryValueReading(true, kind, value);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { return null; }
        catch (BadImageFormatException) { return null; }
    }

    internal readonly record struct RegistryValuesSnapshot(
        bool KeyPresent, IReadOnlyList<RegistryValueReading> Values);

    /// Reads selected values through one native key open, preserving request
    /// order. A missing key yields confirmed absent values; a null answer means
    /// no verdict and leaves the caller's managed reader in charge.
    internal static RegistryValuesSnapshot? TryReadRegistryValues(
        RegistryHive hive, RegistryView view, string subkey, IReadOnlyList<string> names)
    {
        if (!IsAvailable || Version < RegistryValuesAbi || string.IsNullOrWhiteSpace(subkey) ||
            subkey.Length > 32_767 || names is null || names.Count is < 1 or > 64 ||
            names.Any(name => string.IsNullOrEmpty(name) || name.Length > 16_383 ||
                              name.Any(char.IsControl)))
            return null;
        if (!TryNativeHiveView(hive, view, out int nativeHive, out uint nativeView)) return null;

        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_read_registry_values_utf8(
                        nativeHive, nativeView, subkey, string.Join("\n", names), buffer, capacity),
                    ref _registryValuesHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;

            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (!text.EndsWith('\n')) return null;
            string[] lines = text[..^1].Split('\n');
            if (lines.Length < 1) return null;
            string[] header = lines[0].Split('\t');
            if (header.Length != 2 || !int.TryParse(header[1], out int count) || count != names.Count)
                return null;

            if (header[0] == "absent")
            {
                if (lines.Length != 1) return null;
                var absent = new RegistryValueReading[names.Count];
                Array.Fill(absent, new RegistryValueReading(false, 0, null));
                return new RegistryValuesSnapshot(false, absent);
            }
            if (header[0] != "present" || lines.Length != names.Count + 1) return null;

            var values = new RegistryValueReading[names.Count];
            for (int index = 0; index < values.Length; index++)
            {
                string line = lines[index + 1];
                if (line == "-")
                {
                    values[index] = new RegistryValueReading(false, 0, null);
                    continue;
                }
                string[] cells = line.Split('\t');
                if (cells.Length != 2 || !int.TryParse(cells[0], out int kind) ||
                    !TryDecodeValue(kind, cells[1], out object? value))
                    return null;
                values[index] = new RegistryValueReading(true, kind, value);
            }
            return new RegistryValuesSnapshot(true, values);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { return null; }
        catch (BadImageFormatException) { return null; }
        catch (System.Text.DecoderFallbackException) { return null; }
    }

    // The indirect-string resolver arrived with ABI 0x000D3000; an older core has
    // no entry point to bind, so every caller keeps its own reading.
    private const uint ShellIndirectStringAbi = 0x000D3000;

    /// Expands one shell indirect string (`@{…?ms-resource://…}`,
    /// `@%SystemRoot%…`) into the text the shell would display.
    ///
    /// The deployment service caches a package display name in the registry, but
    /// for system apps it caches the indirect form and only the shell knows how
    /// to resolve it. One call answers what the projection pays by marshalling a
    /// package object and walking its resource map.
    ///
    /// A null answer means no verdict — the text is not in the indirect grammar,
    /// the shell refused it, or the core predates the export — and the caller
    /// keeps its own reading instead of displaying nothing.
    internal static string? TryResolveIndirectString(string? source)
    {
        if (!IsAvailable || Version < ShellIndirectStringAbi) return null;
        if (string.IsNullOrEmpty(source) || source[0] != '@') return null;

        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_resolve_indirect_string_utf8(source, buffer, capacity),
                    ref _indirectStringHint, 64 * 1024, out byte[] bytes))
                return null;

            return bytes.Length == 0 ? null : Encoding.UTF8.GetString(bytes);
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { return null; }
        catch (BadImageFormatException) { return null; }
    }

    /// One scheduled task as the native walk reported it. `RawCommand` is still
    /// HTML-encoded and unexpanded, because that rule belongs to the caller.
    internal readonly record struct TaskInventoryRow(
        string Path, bool Enabled, bool StartupTrigger, string? RawCommand);

    /// Reads the whole Task Scheduler tree in a single native pass.
    ///
    /// The managed walk resolved `Path`, `Enabled` and `Xml` through `dynamic`,
    /// so every property paid a DLR binder lookup plus an `IDispatch` name
    /// resolution on top of the COM call, and each task definition arrived as a
    /// managed string just to look for two trigger tags. The native walk keeps
    /// the XML inside the scheduler's own BSTR and drains each collection
    /// through one enumerator instead of an `Item` dispatch per entry.
    ///
    /// A false result means no verdict — including cancellation — and leaves the
    /// caller's own COM walk in charge, so nothing here can shorten the list a
    /// caller publishes.
    internal static bool TryReadTaskInventory(
        bool enrich, CancellationToken token, out TaskInventoryRow[] rows)
    {
        rows = Array.Empty<TaskInventoryRow>();
        if (!IsAvailable) return false;

        var cancelBox = new int[1];
        GCHandle pinned = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
        CancellationTokenRegistration registration = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(static state => ((int[])state!)[0] = 1, cancelBox);
            nint cancelAddress = pinned.AddrOfPinnedObject();
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_task_inventory_utf8(
                        enrich ? 1 : 0, cancelAddress, buffer, capacity),
                    ref _taskInventoryHint, 2 * 1024 * 1024, out byte[] bytes))
                return false;

            string text = Encoding.UTF8.GetString(bytes);
            if (text.Length != 0 && !text.EndsWith('\n')) return false;
            string[] lines = text.Split('\n');
            if (lines[^1].Length != 0) return false;
            var parsed = new List<TaskInventoryRow>(lines.Length - 1);
            for (int index = 0; index < lines.Length - 1; index++)
            {
                string[] cells = lines[index].Split('\t');
                if (cells.Length != 4) return false;
                if (cells[1].Length != 1 || cells[2].Length != 1) return false;
                if (cells[1][0] != '0' && cells[1][0] != '1') return false;
                if (cells[2][0] != '0' && cells[2][0] != '1') return false;
                string? path = DecodeCell(cells[0]);
                // An empty path is not a task the caller can key on, so the
                // whole answer is refused rather than dropping a row.
                if (string.IsNullOrEmpty(path)) return false;
                string? command = DecodeCell(cells[3]);
                parsed.Add(new TaskInventoryRow(
                    path!, cells[1][0] == '1', cells[2][0] == '1',
                    string.IsNullOrEmpty(command) ? null : command));
            }
            rows = parsed.ToArray();
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { return false; }
        catch (BadImageFormatException) { return false; }
        finally
        {
            registration.Dispose();
            pinned.Free();
        }
    }

    /// Reverses the native cell grammar: `-` absent, `~` present but empty, and
    /// `^^ ^I ^J ^M ^Z` for a caret, a tab, a newline, a carriage return and a
    /// NUL. A cell that keeps a leading `^` after that only carried a sigil.
    private static string? DecodeCell(string cell)
    {
        if (cell == "-") return null;
        if (cell == "~") return string.Empty;
        if (cell.StartsWith("^-", StringComparison.Ordinal) ||
            cell.StartsWith("^~", StringComparison.Ordinal))
            cell = cell[1..];
        if (cell.IndexOf('^') < 0) return cell;
        var sb = new StringBuilder(cell.Length);
        for (int i = 0; i < cell.Length; i++)
        {
            if (cell[i] == '^' && i + 1 < cell.Length && CellEscape(cell[i + 1]) is char mapped)
            {
                sb.Append(mapped);
                i++;
                continue;
            }
            // A caret before anything else is literal content, not an escape.
            sb.Append(cell[i]);
        }
        return sb.ToString();
    }

    private static char? CellEscape(char c) => c switch
    {
        '^' => '^',
        'I' => '\t',
        'J' => '\n',
        'M' => '\r',
        'Z' => '\0',
        _ => null,
    };

    internal readonly record struct InstalledAppRow(
        string Name,
        string FullName,
        string FamilyName,
        string DisplayName,
        string PublisherDisplayName,
        string PublisherId,
        string? InstalledRoot,
        string? LogoRelativePath);

    internal readonly record struct InstalledPackageRow(
        string Name,
        bool IsFramework,
        bool IsResourcePackage,
        string? InstalledRoot,
        string? LogoRelativePath);

    internal static bool TryGetInstalledAppRows(
        bool includeDetails, CancellationToken token, out InstalledAppRow[] rows)
    {
        rows = Array.Empty<InstalledAppRow>();
        if (!IsAvailable || Version < InstalledAppInventoryAbi) return false;
        token.ThrowIfCancellationRequested();

        var cancelBox = new int[1];
        GCHandle pinned = GCHandle.Alloc(cancelBox, GCHandleType.Pinned);
        CancellationTokenRegistration registration = default;
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(
                    static state => Volatile.Write(ref ((int[])state!)[0], 1), cancelBox);
            nint cancelAddress = pinned.AddrOfPinnedObject();
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_installed_app_rows_utf8(
                        includeDetails ? 1 : 0, cancelAddress, buffer, capacity),
                    ref _installedAppRowsHint, 8 * 1024 * 1024, out byte[] bytes))
                return false;

            string text = Encoding.UTF8.GetString(bytes);
            if (text.Length == 0) return true;
            if (!text.EndsWith('\n')) return false;
            string[] lines = text.Split('\n');
            if (lines[^1].Length != 0 || lines.Length - 1 > 4096) return false;
            var parsed = new List<InstalledAppRow>(lines.Length - 1);
            for (int index = 0; index < lines.Length - 1; index++)
            {
                string[] cells = lines[index].Split('\t');
                if (cells.Length != 8) return false;
                string? name = DecodeCell(cells[0]);
                string? fullName = DecodeCell(cells[1]);
                string? familyName = DecodeCell(cells[2]);
                string? displayName = DecodeCell(cells[3]);
                string? publisherDisplayName = DecodeCell(cells[4]);
                string? publisherId = DecodeCell(cells[5]);
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(fullName) ||
                    familyName is null || displayName is null ||
                    publisherDisplayName is null || publisherId is null)
                    return false;
                string? root = DecodeCell(cells[6]);
                string? logo = DecodeCell(cells[7]);
                parsed.Add(new InstalledAppRow(
                    name, fullName, familyName, displayName, publisherDisplayName, publisherId,
                    string.IsNullOrEmpty(root) ? null : root,
                    string.IsNullOrEmpty(logo) ? null : logo));
            }
            rows = parsed.ToArray();
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (OverflowException) { return false; }
        finally
        {
            registration.Dispose();
            pinned.Free();
        }
    }

    internal static bool TryFindInstalledPackage(
        string fullName, bool allUsers, bool includeDetails, out InstalledPackageRow? package)
    {
        package = null;
        if (!IsAvailable || Version < InstalledAppInventoryAbi ||
            string.IsNullOrWhiteSpace(fullName) || fullName.Length > 32_767 ||
            fullName.IndexOf('\0') >= 0)
            return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_find_installed_package_utf8(
                        fullName, allUsers ? 1 : 0, includeDetails ? 1 : 0, buffer, capacity),
                    ref _installedPackageHint, 1024 * 1024, out byte[] bytes))
                return false;
            string text = Encoding.UTF8.GetString(bytes);
            if (text == "-\n") return true;
            if (!text.EndsWith('\n')) return false;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 5 || cells[1].Length != 1 || cells[2].Length != 1 ||
                (cells[1][0] != '0' && cells[1][0] != '1') ||
                (cells[2][0] != '0' && cells[2][0] != '1'))
                return false;
            string? name = DecodeCell(cells[0]);
            if (string.IsNullOrEmpty(name)) return false;
            string? root = DecodeCell(cells[3]);
            string? logo = DecodeCell(cells[4]);
            package = new InstalledPackageRow(
                name, cells[1][0] == '1', cells[2][0] == '1',
                string.IsNullOrEmpty(root) ? null : root,
                string.IsNullOrEmpty(logo) ? null : logo);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (OverflowException) { return false; }
    }

    internal static bool TryResolveInstalledAppLogo(
        string? root, string? relative, out string? path)
    {
        path = null;
        if (!IsAvailable || Version < InstalledAppInventoryAbi ||
            string.IsNullOrWhiteSpace(root) || root.Length > 32_767 ||
            (relative?.Length ?? 0) > 32_767 || root.IndexOf('\0') >= 0 ||
            (relative is not null && relative.IndexOf('\0') >= 0))
            return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_resolve_installed_app_logo_utf8(
                        root, relative ?? string.Empty, buffer, capacity),
                    ref _installedAppLogoHint, 1024 * 1024, out byte[] bytes))
                return false;
            string text = Encoding.UTF8.GetString(bytes);
            if (text == "-\n") return true;
            if (!text.EndsWith('\n')) return false;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 1) return false;
            string? resolved = DecodeCell(cells[0]);
            if (string.IsNullOrEmpty(resolved)) return false;
            path = resolved;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (OverflowException) { return false; }
    }

    /// Turns one encoded data cell back into the managed value shape. Integer
    /// kinds arrive as decimal text; an `x`-prefixed cell there means the stored
    /// byte count did not match the declared type, which has no faithful managed
    /// equivalent and therefore refuses an answer instead of zero-padding.
    private static bool TryDecodeValue(int kind, string cell, out object? value)
    {
        value = null;
        switch (kind)
        {
            case 1:
            case 2:
            case 6:
                value = DecodeCell(cell) ?? string.Empty;
                return true;
            case 7:
                if (cell == "-") return true;
                if (cell == "~") { value = Array.Empty<string>(); return true; }
                string[] parts = cell.Split("^Z", StringSplitOptions.None);
                var texts = new string[parts.Length];
                for (int i = 0; i < parts.Length; i++)
                    texts[i] = DecodeCell(parts[i]) ?? string.Empty;
                value = texts;
                return true;
            // An `x` cell under an integer kind means the stored byte count
            // contradicted the declared type, so refuse instead of padding.
            // The core writes the raw unsigned bit pattern, while the managed
            // reader hands a DWORD back as Int32, so a value at or above 2^31
            // - such as the 0xFFFFFFFF a flag or a color often stores - has to
            // arrive through the unsigned parse and wrap like the runtime does.
            // Parsing it signed would refuse the whole key instead.
            case 4:
                if (!uint.TryParse(cell, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out uint dword))
                    return false;
                value = unchecked((int)dword);
                return true;
            case 11:
                if (!ulong.TryParse(cell, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out ulong qword))
                    return false;
                value = unchecked((long)qword);
                return true;
            default:
                if (cell == "-") return true;
                if (cell == "~") { value = Array.Empty<byte>(); return true; }
                if (cell.Length > 1 && cell[0] == 'x' &&
                    TryHexBytes(cell[1..], out byte[] raw))
                {
                    value = raw;
                    return true;
                }
                value = DecodeCell(cell);
                return value is not null;
        }
    }

    private static bool TryHexBytes(string text, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if (text.Length % 2 != 0) return false;
        var result = new byte[text.Length / 2];
        for (int i = 0; i < result.Length; i++)
        {
            int high = HexDigit(text[i * 2]);
            int low = HexDigit(text[i * 2 + 1]);
            if (high < 0 || low < 0) return false;
            result[i] = (byte)((high << 4) | low);
        }
        bytes = result;
        return true;
    }

    private static int HexDigit(char c) =>
        c is >= '0' and <= '9' ? c - '0'
        : c is >= 'a' and <= 'f' ? c - 'a' + 10
        : c is >= 'A' and <= 'F' ? c - 'A' + 10
        : -1;

    /// Company, product and file version of one executable, read natively.
    ///
    /// The managed reader walks the same version resource but marshals every
    /// string separately; one call returns the three the UI actually shows. A
    /// null field means the resource has no such string, which the managed
    /// reader also reports as null, so callers keep their own wording. A false
    /// answer means no verdict, so the caller keeps its own reader.
    internal readonly record struct NativeVersionInfo(
        string? CompanyName, string? ProductVersion, string? FileVersion);

    internal static bool TryGetVersionInfo(string path, out NativeVersionInfo info)
    {
        info = default;
        if (!IsAvailable || string.IsNullOrWhiteSpace(path) || path.Length > 32_767)
            return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_version_info_utf8(path, buffer, capacity),
                    ref _versionInfoHint, 8 * 1024, out byte[] bytes))
                return false;
            string text = Encoding.UTF8.GetString(bytes);
            if (!text.EndsWith('\n') || text.Count(x => x == '\n') != 1) return false;
            string[] cells = text[..^1].Split('\t');
            if (cells.Length != 3) return false;
            string? company = DecodeCell(cells[0]);
            string? product = DecodeCell(cells[1]);
            string? file = DecodeCell(cells[2]);
            info = new NativeVersionInfo(company, product, file);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { return false; }
        catch (BadImageFormatException) { return false; }
    }

    // The driver rows now carry the UI group the kernel already had the class
    // and description for, so the row width is part of the contract: a kernel
    // that predates the column yields no inventory rather than an ungrouped one.
    private const uint DriverCategoryAbi = 0x000D3400;
    private const uint PresentDeviceCandidateAbi = 0x000D6300;
    private const uint UsbHidPowerAbi = 0x000D6F00;
    private const uint InventoryHealthCountsAbi = 0x000D7200;
    private const uint WindowsUpdateErrorsAbi = 0x000D7300;

    // The full walk now takes the cancel flag as its first argument. A kernel
    // that predates it must answer no verdict rather than be called with an
    // argument it would read as the buffer.
    private const uint DriverInventoryCancelAbi = 0x000D3900;

    private static IReadOnlyList<(string, string, string, string, string, string, long, string, bool, int, string)>
        ParseDriverInventoryRows(Func<nint, nuint, nint> read, ref int hintBytes,
            CancellationToken token, bool useInstanceIdForMissingName = true)    {
        if (!TryReadUtf8Snapshot(read, ref hintBytes, 32 * 1024 * 1024, out byte[] bytes))
            return null;
        var result = new List<(string, string, string, string, string, string, long, string, bool, int, string)>();
        foreach (string rawLine in Encoding.UTF8.GetString(bytes)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            token.ThrowIfCancellationRequested();
            string[] fields = rawLine.TrimEnd('\r').Split('\t');
            if (fields.Length != 11 || string.IsNullOrWhiteSpace(fields[0]) ||
                !long.TryParse(fields[6], out long dateFileTime) || dateFileTime < 0 ||
                (fields[8] != "0" && fields[8] != "1") ||
                !int.TryParse(fields[9], out int errorCode) || fields[10].Length == 0)
                return null;
            result.Add((fields[0],
                fields[2].Length == 0 && useInstanceIdForMissingName ? fields[0] : fields[2],
                fields[1], string.IsNullOrWhiteSpace(fields[3]) ? "Unknown" : fields[3],
                fields[4], fields[5], dateFileTime, fields[7], fields[8] == "1", errorCode,
                fields[10]));
        }
        return result;
    }

    internal static IReadOnlyList<(bool Present, int ProblemCode)>? TryGetPnpCoverage(
        CancellationToken token = default)
    {
        if (!IsAvailable) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_pnp_coverage_utf8(buffer, capacity),
                    ref _pnpCoverageHint, 16 * 1024 * 1024, out byte[] bytes))
                return null;
            {
                var result = new List<(bool, int)>(256);
                foreach (string line in Encoding.UTF8.GetString(bytes)
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    token.ThrowIfCancellationRequested();
                    string[] fields = line.Split('\t');
                    if (fields.Length != 3 || fields[0].Length == 0 ||
                        !int.TryParse(fields[2], out int problem) ||
                        (fields[1] != "0" && fields[1] != "1")) return null;
                    result.Add((fields[1] == "1", problem));
                }
                return result;
            }
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    /// One `powercfg` alias and the GUID it names.
    internal readonly record struct PowerAliasRow(string Symbol, string Identifier);

    // `powercfg /aliases` costs a child process and prints text whose layout a
    // locale change owns, while the map it returns decides whether a power read
    // or write stays native at all. The symbols exist in no registry key, so the
    // table is compiled into the tool; the same 33 rows are answered from a
    // static table here, and a row that does not parse yields null so the caller
    // keeps reading the tool rather than resolving against a partial map.
    private const uint PowerAliasAbi = 0x000D3300;

    internal static IReadOnlyList<PowerAliasRow>? TryGetPowerAliasRows()
    {
        if (!IsAvailable || Version < PowerAliasAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_power_alias_rows_utf8(buffer, capacity),
                    ref _powerAliasRowsHint, 64 * 1024, out byte[] bytes))
                return null;

            string text = Encoding.UTF8.GetString(bytes);
            if (text.Length == 0 || !text.EndsWith('\n')) return null;
            var rows = new List<PowerAliasRow>();
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] cells = line.Split('\t');
                if (cells.Length != 2) return null;
                if (cells[0].Length == 0 || !Guid.TryParse(cells[1], out _)) return null;
                rows.Add(new PowerAliasRow(cells[0], cells[1]));
            }
            if (rows.Count == 0) return null;
            return rows;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    // A resolver table is read out of a document downloaded from the network,
    // so the scan over text whose shape is not ours answers here. An argument
    // the row format cannot carry - a tab or a newline inside a quoted name -
    // yields null and the service parses the document itself, which is also
    // what happens on a core without the export.
    private const uint DnsUpstreamAbi = 0x000D3A00;

    internal readonly record struct DnsUpstreamRow(
        string Protocol,
        string Address,
        int Port,
        string TlsHost,
        string Provider);

    internal static IReadOnlyList<DnsUpstreamRow>? TryParseDnsUpstream(string source)
    {
        if (!IsAvailable || Version < DnsUpstreamAbi || source.Length == 0) return null;
        byte[] sourceBytes = Encoding.UTF8.GetBytes(source);
        if (sourceBytes.Length == 0 || sourceBytes.Length > 8 * 1024 * 1024) return null;
        nint input = Marshal.AllocHGlobal(sourceBytes.Length);
        try
        {
            Marshal.Copy(sourceBytes, 0, input, sourceBytes.Length);
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_parse_dns_upstream_utf8(
                    buffer, capacity, input, (nuint)sourceBytes.Length),
                    ref _dnsUpstreamRowsHint, 4 * 1024 * 1024, out byte[] bytes))
                return null;

            string text = Encoding.UTF8.GetString(bytes);
            // An empty table is a verdict: the document simply held no call
            // site. Anything that stops short of a whole row is not a table.
            if (text.Length != 0 && !text.EndsWith('\n')) return null;
            var rows = new List<DnsUpstreamRow>();
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] cells = line.Split('\t');
                if (cells.Length != 5) return null;
                if (!int.TryParse(cells[2],
                        System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out int port))
                    return null;
                if (cells[0].Length == 0 || cells[1].Length == 0 || cells[4].Length == 0) return null;
                rows.Add(new DnsUpstreamRow(cells[0], cells[1], port, cells[3], cells[4]));
            }
            return rows;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
        finally { Marshal.FreeHGlobal(input); }
    }

    // A power-setting label is a short identifier and one number, and the row
    // already carries both, so the wording is answered next to the number
    // instead of being recomputed in the service that only shows it. An
    // identifier the native table does not know is no verdict rather than a
    // guess about how a later setting would want to read.
    private const uint PowerLabelAbi = 0x000D3500;

    internal static bool TryFormatPowerValue(string id, int? value, out string label)
    {
        label = string.Empty;
        if (!IsAvailable || string.IsNullOrEmpty(id) || Version < PowerLabelAbi) return false;
        try
        {
            if (TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_format_power_value_utf8(
                        id, value ?? 0, value is null ? 0 : 1, buffer, capacity),
                    ref _powerLabelHint, 256, out byte[] bytes))
                label = Encoding.UTF8.GetString(bytes);
            return label.Length != 0;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // The affinity policy of an interrupt device names itself the same way, from
    // one number, and the row that shows it already read that number.
    private const uint InterruptPolicyLabelAbi = 0x000D3500;

    internal static bool TryFormatInterruptPolicy(int? policy, out string label)
    {
        label = string.Empty;
        if (!IsAvailable || Version < InterruptPolicyLabelAbi) return false;
        try
        {
            if (TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_format_interrupt_policy_utf8(
                        policy ?? 0, policy is null ? 0 : 1, buffer, capacity),
                    ref _interruptPolicyLabelHint, 256, out byte[] bytes))
                label = Encoding.UTF8.GetString(bytes);
            return label.Length != 0;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Only devices whose affinity is worth reading appear in the interrupt list,
    // and the rule compares the class and description the inventory already
    // returned. An empty category is the verdict "this device is not in the
    // list", which is not the same as no verdict at all.
    private const uint InterruptDeviceGroupAbi = 0x000D3500;

    internal static bool TryClassifyInterruptDevice(
        string? deviceClass, string? friendlyName, out string category)
    {
        category = string.Empty;
        // The ABI hands the kernel a NUL-terminated string, so text carrying a
        // NUL would be read as ending there - shorter than the managed rule
        // compares. No verdict keeps the whole text in front of the rule.
        if (!IsAvailable || Version < InterruptDeviceGroupAbi ||
            (deviceClass?.Contains('\0') ?? false) || (friendlyName?.Contains('\0') ?? false))
            return false;
        try
        {
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_classify_interrupt_device_utf8(
                        deviceClass, friendlyName, buffer, capacity),
                    ref _interruptDeviceGroupHint, 256, out byte[] bytes))
                return false;
            category = Encoding.UTF8.GetString(bytes);
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // The rule these read is a constant; only the text it is asked of arrives at
    // run time, and the text is already in the caller's hand. The native answer
    // is therefore either exactly what the managed pattern would have said or no
    // answer at all, which happens when a character class or a line terminator
    // could be read differently by the two engines - then the caller keeps its
    // own pattern and the verdict stays written where it is used.
    private const uint ToolOutputVerdictAbi = 0x000D3600;

    private static int _googleDriveIdsHint = 4 * 1024;
    private static int _cpuArchitectureHint = 64;

    // `bcdedit /enum {current}` was the last primary read that started a process,
    // and what its callers ask of it is whether one named setting is there. The
    // rows are the store's own element values under a table limited to the ids
    // whose spelling the tool was seen to produce, so a row here is a line the
    // tool would have printed: separated by a tab, which every whitespace class
    // below already treats as a separator, and complete or absent. A `{current}`
    // that cannot be resolved uniquely, an enumeration that stops short or a
    // payload that contradicts its element id yields null and the caller runs the
    // tool, which is also what happens on a core without this export.
    private const uint BcdStoreAbi = 0x000D4300;

    private static int _bcdCurrentRowsHint = 4 * 1024;

    internal static string? TryGetBcdCurrentRows()
    {
        if (!IsAvailable || Version < BcdStoreAbi) return null;
        try
        {
            if (!TryReadUtf8Snapshot((buffer, capacity) => spanky_get_bcd_current_rows_utf8(buffer, capacity),
                    ref _bcdCurrentRowsHint, 64 * 1024, out byte[] bytes))
                return null;

            string text = Encoding.UTF8.GetString(bytes);
            // The core only ever answers with whole rows, so a payload that does
            // not end its last row is not an answer this reader can trust.
            if (bytes.Length != 0 && !text.EndsWith('\n')) return null;
            return text;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (OverflowException) { return null; }
    }

    internal static bool TryReadBcdHypervisorOff(string? text, out bool off)
        => ReadToolVerdict(ToolOutputVerdictAbi, text, spanky_read_bcd_hypervisor_off, out off);

    internal static bool TryReadBcdTimerOverride(string? text, out bool overridden)
        => ReadToolVerdict(ToolOutputVerdictAbi, text, spanky_read_bcd_timer_override, out overridden);

    internal static bool TryReadIpv6TransitionDisabled(string? text, out bool disabled)
        => ReadToolVerdict(ToolOutputVerdictAbi, text, spanky_read_ipv6_transition_disabled, out disabled);

    private static bool ReadToolVerdict(
        uint requiredVersion, string? text, Func<string, int> ask, out bool answer)
    {
        answer = false;
        if (!IsAvailable || Version < requiredVersion || text is null || text.Contains('\0'))
            return false;
        try
        {
            int verdict = ask(text);
            if (verdict < 0) return false;
            answer = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // A privileged launch contract decides whether an elevated process may be
    // started at all, so a core that is certain about a rejection answers with
    // it; text whose control characters or case model the two engines could
    // read differently is no verdict and the managed rules decide, as before.
    private const uint PrivilegedGateAbi = 0x000D3B00;

    internal static bool TryReadPrivilegedExecutableAllowed(string? file, out bool allowed)
        => ReadToolVerdict(PrivilegedGateAbi, file, spanky_privileged_executable_allowed, out allowed);

    internal static bool TryReadPrivilegedArgumentsAllowed(
        string? executable,
        string? arguments,
        out bool allowed)
    {
        allowed = false;
        if (!IsAvailable || Version < PrivilegedGateAbi
            || executable is null || arguments is null
            || executable.Contains('\0') || arguments.Contains('\0'))
            return false;
        try
        {
            int verdict = spanky_privileged_arguments_allowed(executable, arguments);
            if (verdict < 0) return false;
            allowed = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // The Default Guard table decides whether a documented registry override is
    // bad enough to revert, whether reverting deletes the value, and whether the
    // group needs an administrator. Each answer gates a machine registry write
    // or an elevated repair request, so the core answers when it is certain and
    // declines a rule name it does not carry or a number that is not the
    // canonical decimal a REG_DWORD is rendered as; the managed rule decides
    // those, exactly as it did before the table moved.
    private const uint DefaultGuardAbi = 0x000D3C00;

    internal static bool TryReadDefaultGuardRestoresByRemoving(string? name, out bool removes)
        => ReadToolVerdict(DefaultGuardAbi, name, spanky_default_guard_restores_by_removing, out removes);

    internal static bool TryReadDefaultGuardNeedsAdministrator(string? group, out bool elevated)
        => ReadToolVerdict(DefaultGuardAbi, group, spanky_default_guard_needs_administrator, out elevated);

    internal static bool TryReadDefaultGuardExpectedKind(string? name, out int kind)
    {
        kind = -1;
        if (!IsAvailable || Version < DefaultGuardAbi || name is null || name.Contains('\0'))
            return false;
        try
        {
            int answer = spanky_default_guard_expected_kind(name);
            if (answer < 0) return false;
            kind = answer;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // A null `value` here is a real observation - the guarded value is absent -
    // so it is marshalled as a null pointer rather than filtered out.
    internal static bool TryReadDefaultGuardShouldRestore(
        string? name,
        int kind,
        string? value,
        out bool restore)
    {
        restore = false;
        if (!IsAvailable || Version < DefaultGuardAbi || name is null || name.Contains('\0')
            || (value is not null && value.Contains('\0')))
            return false;
        try
        {
            int verdict = spanky_default_guard_should_restore(name, kind, value);
            if (verdict < 0) return false;
            restore = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    // Which worker action needs an elevated process, which one the host
    // dispatches at all, and which service identity the AI resource manager
    // must never touch: three lists whose answer decides a privilege or blocks
    // a machine mutation. The core answers a name it can read as ASCII, where
    // ignoring case is arithmetic and cannot differ between the engines;
    // anything else, and any name holding a NUL that a C string cannot carry,
    // is decided by the managed lists as before.
    private const uint WorkerActionTablesAbi = 0x000D3D00;

    internal static bool TryReadWorkerActionRequiresElevation(string? action, out bool elevated)
        => ReadToolVerdict(WorkerActionTablesAbi, action, spanky_worker_action_requires_elevation, out elevated);

    internal static bool TryReadWorkerActionIsHandled(string? action, out bool handled)
        => ReadToolVerdict(WorkerActionTablesAbi, action, spanky_worker_action_is_handled, out handled);

    internal static bool TryReadAiServiceIsCritical(string? name, out bool critical)
        => ReadToolVerdict(WorkerActionTablesAbi, name, spanky_ai_service_is_critical, out critical);

    // Six guard rules over text the caller already holds: which archive member
    // may be extracted and which entry type may reach the file system, which
    // service name may get a receipt, which task folder the scheduler may be
    // pointed at, and what origin an installer and an upstream snapshot may
    // come from. Unlike the list membership above, no rule on the path that
    // accepts reads a case table or a Unicode category, so the core answers the
    // whole text; only the archive rule compares ignore-case, and it answers
    // just ASCII plus the three superscript digits the rule itself names. A NUL,
    // which a C string cannot carry, and text the reader cannot take in whole
    // stay with the managed rule.
    private const uint TextGuardRulesAbi = 0x000D3E00;
    private const uint ExtractedArchiveTreeAbi = 0x000D7400;

    internal static bool TryValidateExtractedArchiveTree(string root, out int verdict)
    {
        verdict = -1;
        if (!IsAvailable || Version < ExtractedArchiveTreeAbi ||
            string.IsNullOrWhiteSpace(root) || root.Length > 32_767)
            return false;
        try
        {
            verdict = spanky_validate_extracted_archive_tree(root);
            return verdict is >= 0 and <= 5;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadArchiveEntryPartsAreSafe(string? entry, out bool safe)
        => ReadToolVerdict(TextGuardRulesAbi, entry, spanky_archive_entry_parts_are_safe, out safe);

    internal static bool TryReadArchiveListingIsPlain(string? listing, out bool plain)
        => ReadToolVerdict(TextGuardRulesAbi, listing, spanky_archive_listing_types_are_plain, out plain);

    internal static bool TryReadServiceStartNameIsValid(string? name, out bool valid)
        => ReadToolVerdict(TextGuardRulesAbi, name, spanky_service_start_name_is_valid, out valid);

    internal static bool TryReadTaskPathIsValid(string? path, out bool valid)
        => ReadToolVerdict(TextGuardRulesAbi, path, spanky_task_path_is_valid, out valid);

    internal static bool TryReadInstallerUrlIsOfficial(string? url, out bool official)
        => ReadToolVerdict(TextGuardRulesAbi, url, spanky_release_installer_url_is_official, out official);

    internal static bool TryReadGitCommitIsCanonical(string? commit, out bool canonical)
        => ReadToolVerdict(TextGuardRulesAbi, commit, spanky_git_commit_is_canonical, out canonical);

    // Three name tables stand in front of a delete: the caches the temporary
    // sweep must never remove, the components the running build has retired and
    // the two directory names the startup cleanup may read as its own. Membership
    // is a per-unit ignore-case compare, and above U+007F the managed comparison
    // and the core's single-unit fold are not the same rule - a long s and a
    // dotless i are the measured examples - so the core declines any name holding
    // such a unit and the managed table decides it. Because every entry is ASCII
    // and no non-ASCII unit folds onto an ASCII one, the decline never withholds a
    // match; the probe sweeps the units these tables actually use to show that.
    private const uint ProtectedNamesAbi = 0x000D3F00;

    internal static bool TryReadTempCacheDirectoryIsProtected(string? name, out bool isProtected)
        => ReadToolVerdict(ProtectedNamesAbi, name, spanky_temp_cache_directory_is_protected, out isProtected);

    internal static bool TryReadServiceComponentIsRetired(string? name, out bool retired)
        => ReadToolVerdict(ProtectedNamesAbi, name, spanky_service_component_is_retired, out retired);

    internal static bool TryReadLegacyRootNameIsRecognized(string? name, out bool recognized)
        => ReadToolVerdict(ProtectedNamesAbi, name, spanky_legacy_root_name_is_recognized, out recognized);

    // Three tier tables stand in front of a switch-off: the task path prefixes
    // that must stay enabled, the service names that are critical or tied to a
    // feature, and the sections the automatic tuner may only read. The core
    // answers these instead of declining non-ASCII text because every entry is
    // ASCII and no managed ignore-case comparer folds a unit at or above U+0080
    // onto an ASCII one - so above that limit both engines find no match, and
    // the probe sweeps the units of these tables to show it. The Czech reason
    // that goes with a tier stays with the caller.
    private const uint SafetyTiersAbi = 0x000D4000;

    internal static bool TryReadTaskPathSafetyLevel(string? path, out int level)
        => ReadToolTier(SafetyTiersAbi, path, spanky_task_path_safety_level, out level);

    internal static bool TryReadServiceNameSafetyLevel(string? name, out int level)
        => ReadToolTier(SafetyTiersAbi, name, spanky_service_name_safety_level, out level);

    internal static bool TryReadAiTweakSectionIsManual(string? section, string? group, out bool manual)
    {
        manual = false;
        if (!IsAvailable || Version < SafetyTiersAbi
            || section is null || group is null
            || section.Contains('\0') || group.Contains('\0'))
            return false;
        try
        {
            int verdict = spanky_ai_tweak_section_is_manual(section, group);
            if (verdict < 0) return false;
            manual = verdict != 0;
            return true;
        }
        catch (EntryPointNotFoundException) { return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
    }

    internal static bool TryReadAiTweakIdIsOwned(string? id, out bool owned)
        => ReadToolVerdict(SafetyTiersAbi, id, spanky_ai_tweak_id_is_owned, out owned);

    // Four arguments a machine write is handed: which bus a device id may name
    // before `pnputil /remove-device` runs, which manifest may be verified
    // before its asset is downloaded and run, which startup entry belongs to a
    // launcher whose enabled state is about to be written, and which card the
    // driver helper may be offered to. Every needle these rules search for is
    // ASCII, and the measured fact behind them is that the running ignore-case
    // comparer never folds a unit at or above U+0080 onto an ASCII one - so an
    // accented device name or a Czech path is answered here, not declined. A
    // line feed inside a process name would be read as the end of that name, a
    // NUL is something a C string cannot carry, and text the reader cannot take
    // in whole all keep the managed rule.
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
    // still in the read-back. The guard script text and the create arguments
    // stay managed - they are product, not a decision.
    private const uint PowerGuardGatesAbi = 0x000D4200;

    internal static bool TryReadGuardExecOwnership(
        string? command, string? trustedCmd, string? arguments, string? script,
        out bool owned, out string? guid)
    {
        owned = false;
        guid = null;
        if (!CanAskAbout(PowerGuardGatesAbi, command, trustedCmd, arguments, script)) return false;
        char[] buffer = new char[37];
        try
        {
            int verdict = spanky_guard_exec_owned_guid_utf16(
                command!, trustedCmd!, arguments!, script!, buffer, (uint)buffer.Length);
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

    private static int _powershellMessageHint = 4 * 1024;
    private static int _cacheNameHint = 64;
    private static int _startupExecutableHint = 512;

    internal static bool TryCleanPowerShellMessage(string? text, out string message)
        => ReadNativeCodec(text, spanky_clean_powershell_message_utf8,
            ref _powershellMessageHint, MessageCodecAbi, out message);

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
