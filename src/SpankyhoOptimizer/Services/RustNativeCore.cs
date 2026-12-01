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
    private const uint CandidateTextAbi = 0x000D8000;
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
    private static extern nint spanky_normalize_nvidia_version_utf8(string raw, nint buffer, nuint capacity);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_gpu_version_newer(int c0, int c1, int c2, int c3,
        int i0, int i1, int i2, int i3);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_make_absolute_guru3d_utf8(string href, nint buffer, nuint capacity);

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

}
