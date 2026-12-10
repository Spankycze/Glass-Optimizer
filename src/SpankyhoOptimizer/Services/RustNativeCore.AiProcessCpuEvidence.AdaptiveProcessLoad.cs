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
        summary = default!;
        preparationId = 0;
        if (!AdaptiveProcessLoadAvailable || handle.IsInvalid || handle.IsClosed ||
            foregroundPid < 0 || !double.IsFinite(elapsedSeconds) || elapsedSeconds <= 0 ||
            logicalProcessors <= 0)
            return false;

        const int maxSummaryBytes = 1024 * 1024;
        try
        {
            ulong nativePreparationId = 0;
            int summaryLength = 0;
            int summaryCapacity = _adaptiveProcessLoadSummaryHint;
            byte[] summaryBuffer = _adaptiveProcessLoadSummaryBuffer ?? Array.Empty<byte>();
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (summaryCapacity <= 0 || summaryCapacity > maxSummaryBytes)
                    return false;
                if (summaryBuffer.Length < summaryCapacity)
                {
                    summaryBuffer = new byte[summaryCapacity];
                    _adaptiveProcessLoadSummaryBuffer = summaryBuffer;
                }
                GCHandle bufferHandle = GCHandle.Alloc(summaryBuffer, GCHandleType.Pinned);
                nint written;
                try
                {
                    written = spanky_get_adaptive_process_load_summary_binary(
                        handle, bufferHandle.AddrOfPinnedObject(), (nuint)summaryCapacity,
                        (byte)(comparableWindow ? 1 : 0), (byte)(refreshNames ? 1 : 0),
                        foregroundPid, elapsedSeconds, logicalProcessors, out nativePreparationId);
                }
                finally
                {
                    bufferHandle.Free();
                }
                if (written < -1)
                {
                    long needed = -written;
                    if (needed > maxSummaryBytes)
                        return false;
                    if (needed > _adaptiveProcessLoadSummaryHint)
                        _adaptiveProcessLoadSummaryHint = (int)needed;
                    summaryCapacity = (int)needed;
                    continue;
                }
                if (written <= 0 || written > summaryCapacity)
                    return false;
                summaryLength = (int)written;
                break;
            }
            if (summaryLength <= 0 || nativePreparationId == 0)
                return false;

            if (!TryParseAdaptiveProcessLoadSummary(
                    summaryBuffer.AsSpan(0, summaryLength), retainedBuffer, targetBuffer, out var parsed))
                return false;
            summary = parsed;
            preparationId = nativePreparationId;
            return true;
        }
        catch (EntryPointNotFoundException) { _adaptiveProcessLoadAbi = 0; return false; }
        catch (DllNotFoundException) { _available = false; return false; }
        catch (BadImageFormatException) { _available = false; return false; }
        catch (ObjectDisposedException) { return false; }
        catch (OverflowException) { return false; }
    }

    private const uint AdaptiveProcessLoadMagic = 0x324C5041;

    private static readonly UTF8Encoding StrictSummaryUtf8 = new(false, true);

    internal static bool TryParseAdaptiveProcessLoadSummary(
        ReadOnlySpan<byte> bytes, out AdaptiveProcessLoadSummary summary) =>
        TryParseAdaptiveProcessLoadSummary(bytes, null, null, out summary);


}
