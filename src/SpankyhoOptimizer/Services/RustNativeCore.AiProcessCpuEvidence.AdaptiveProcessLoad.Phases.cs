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

    internal static bool TryReadAdaptiveProcessLoadSummaryPhase(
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
}

