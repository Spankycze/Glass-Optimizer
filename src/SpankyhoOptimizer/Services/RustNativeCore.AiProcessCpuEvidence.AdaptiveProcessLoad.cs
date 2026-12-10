using System;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal const int AdaptiveProcessLoadAbi = 0x000D6600;

    private static int _adaptiveProcessLoadAbi = -1;

    private static int _adaptiveProcessLoadSummaryHint = 16 * 1024;

    [ThreadStatic] private static byte[]? _adaptiveProcessLoadSummaryBuffer;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_adaptive_process_cpu_snapshot_utf8(
        ProcessCpuHistoryHandle handle, nint buffer, nuint capacity, byte comparableWindow,
        byte refreshNames, int foregroundPid, out ulong preparationId);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint spanky_get_adaptive_process_load_summary_binary(
        ProcessCpuHistoryHandle handle, nint buffer, nuint capacity, byte comparableWindow,
        byte refreshNames, int foregroundPid, double elapsedSeconds, int logicalProcessors,
        out ulong preparationId);

    private static bool AdaptiveProcessLoadAvailable
    {
        get
        {
            if (!IsAvailable)
                return false;
            int available = _adaptiveProcessLoadAbi;
            if (available < 0)
                available = Version >= AdaptiveProcessLoadAbi ? 1 : 0;
            _adaptiveProcessLoadAbi = available;
            return available == 1;
        }
    }

    internal static bool TryReadAdaptiveProcessCpuSnapshot(
        ProcessCpuHistoryHandle handle, bool comparableWindow, bool refreshNames,
        int foregroundPid, out IReadOnlyList<AdaptiveProcessCpuSnapshotRow>? rows,
        out ulong preparationId)
    {
        rows = null;
        preparationId = 0;
        if (!AdaptiveProcessCpuHistoryAvailable || handle.IsInvalid || handle.IsClosed)
            return false;
        try
        {
            ulong nativePreparationId = 0;
            if (!TryReadUtf8Snapshot(
                    (buffer, capacity) => spanky_get_adaptive_process_cpu_snapshot_utf8(
                        handle, buffer, capacity, (byte)(comparableWindow ? 1 : 0),
                        (byte)(refreshNames ? 1 : 0), foregroundPid, out nativePreparationId),
                    ref _adaptiveProcessCpuSnapshotHint, 16 * 1024 * 1024, out byte[] bytes))
                return false;

            if (!TryParseAdaptiveProcessCpuRows(bytes, out var result))
                return false;
            if (nativePreparationId == 0)
                return false;
            preparationId = nativePreparationId;
            rows = result;
            return true;
        }
        catch (EntryPointNotFoundException) { _adaptiveProcessCpuHistoryAbi = 0; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (OverflowException) { return false; }
    }

    internal static bool TryReadAdaptiveProcessLoadSummary(
        ProcessCpuHistoryHandle handle, bool comparableWindow, bool refreshNames,
        int foregroundPid, double elapsedSeconds, int logicalProcessors,
        out AdaptiveProcessLoadSummary summary, out ulong preparationId) =>
        TryReadAdaptiveProcessLoadSummary(
            handle, comparableWindow, refreshNames, foregroundPid, elapsedSeconds,
            logicalProcessors, null, null, out summary, out preparationId);

    internal static bool TryReadAdaptiveProcessLoadSummary(
        ProcessCpuHistoryHandle handle, bool comparableWindow, bool refreshNames,
        int foregroundPid, double elapsedSeconds, int logicalProcessors,
        byte[]? retainedBuffer, AdaptiveProcessLoadTarget[]? targetBuffer,
        out AdaptiveProcessLoadSummary summary, out ulong preparationId)
    {
        return TryReadAdaptiveProcessLoadSummaryPhase(handle, comparableWindow, refreshNames, foregroundPid, elapsedSeconds, logicalProcessors, retainedBuffer, targetBuffer, out summary, out preparationId);
    }

    private const uint AdaptiveProcessLoadMagic = 0x324C5041;

    private static readonly UTF8Encoding StrictSummaryUtf8 = new(false, true);

    internal static bool TryParseAdaptiveProcessLoadSummary(
        ReadOnlySpan<byte> bytes, out AdaptiveProcessLoadSummary summary) =>
        TryParseAdaptiveProcessLoadSummary(bytes, null, null, out summary);


}
