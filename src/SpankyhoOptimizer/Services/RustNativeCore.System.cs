// System probes, PDH telemetry, tool text rules and identity reads.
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
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_bcd_current_rows_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_resolve_indirect_string_utf8(string source, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_get_version_info_utf8(string path, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_format_interrupt_policy_utf8(
        int policy, int hasValue, nint buffer, nuint capacity);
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
    private static extern nint spanky_normalize_nvidia_version_utf8(string raw, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_gpu_version_newer(int c0, int c1, int c2, int c3,
        int i0, int i1, int i2, int i3);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_make_absolute_guru3d_utf8(string href, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_read_startup_executable_utf8(
        string command, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_read_tool_text_capture_utf8(
        string text, uint rule, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern nint spanky_read_set_ac_value_args_utf8(
        string args, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_inventory_health_counts_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_physical_disk_snapshot_utf8(nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_smbios_memory_inventory_utf8(nint buffer, uint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_net_adapter_cim_utf8(
        [MarshalAs(UnmanagedType.LPWStr)] string description, [MarshalAs(UnmanagedType.LPWStr)] string name,
        nint buffer, nuint capacity);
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
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_find_hid_controller_path_utf8(ushort vendorId, ushort productId, nint buffer, nuint capacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_lianli_read_fan_rpms(nint handle, [Out] int[] rpms, out uint detailA, out uint detailB);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_read_nvml_utilization(out uint gpuPercent);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern void spanky_shutdown_nvml();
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
    private static extern nint spanky_get_process_snapshot_utf8(nint buffer, nuint capacity, int includeCounters);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_named_process_aggregate_utf8(
        nint buffer, nuint capacity, nint names, nuint nameCapacity, int includeCounters);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_named_process_ids_utf8(
        nint buffer, nuint capacity, nint names, nuint nameCapacity);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_gpu_supports_exostenza(string vendor, string name);
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern int spanky_try_read_local_printer_usage(out int localQueues, out int pendingJobs);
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
}
