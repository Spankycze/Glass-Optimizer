using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class StorageOptimizationService
{

    private static async Task<StorageOptimizationSnapshot> ReadStorageProbePhaseAsync(CancellationToken token)
    {
        Interlocked.Increment(ref _actualProbeCount);
        // Both behaviours live in one registry key the native reader resolves without a
        // process. The fsutil query survives as the fallback for a machine where that key
        // is unreadable, because the parsed tool text is the value the UI has always shown.
        bool nativeTrim = RustNativeCore.TryReadNtfsTrimState(out bool trimState);
        bool nativeLast = RustNativeCore.TryReadLastAccessMode(out int lastAccessMode);
        Task<ProcessResult>? trimTask = nativeTrim ? null : ProcessRunner.RunAsync(
            "fsutil.exe", "behavior query DisableDeleteNotify", TimeSpan.FromSeconds(12), token);
        Task<ProcessResult>? lastTask = nativeLast ? null : ProcessRunner.RunAsync(
            "fsutil.exe", "behavior query disablelastaccess", TimeSpan.FromSeconds(12), token);
        // 8.3 names are a per-volume fact that needs elevation and has no
        // registry equivalent, so this query stays a tool read: measured here, an
        // elevated process opens MountedDevices and still finds no subkey under
        // \DosDevices\C: where a per-volume setting could live, and the same
        // query costs 12 ms on a warm volume against 344 ms on a cold one.
        var eightTask = ProcessRunner.RunAsync(
            "fsutil.exe", "8dot3name query C:", TimeSpan.FromSeconds(12), token);
        var taskState = ReadScheduledOptimizeAsync(token);

        var pending = new List<Task> { eightTask, taskState };
        if (trimTask != null) pending.Add(trimTask);
        if (lastTask != null) pending.Add(lastTask);
        await Task.WhenAll(pending).ConfigureAwait(false);

        ProcessResult eight = await eightTask.ConfigureAwait(false);

        bool? trimEnabled;
        if (nativeTrim) trimEnabled = trimState;
        else
        {
            ProcessResult trim = await trimTask!.ConfigureAwait(false);
            trimEnabled = trim.Success ? ParseTrimEnabled(trim.StdOut + trim.StdErr) : null;
        }

        int? lastMode;
        if (nativeLast) lastMode = lastAccessMode;
        else
        {
            ProcessResult last = await lastTask!.ConfigureAwait(false);
            lastMode = last.Success
                ? ParseFirstInt(last.StdOut + last.StdErr, @"DisableLastAccess\s*=\s*(\d+)",
                    RustNativeCore.TryReadLastAccessDigits)
                : null;
        }
        string? eightVerdict = eight.Success
            ? ParseEightDotThreeVerdict(eight.StdOut + eight.StdErr)
            : null;

        var snapshot = new StorageOptimizationSnapshot(
            trimEnabled,
            lastMode,
            FormatLastAccess(lastMode),
            eightVerdict,
            FormatEightDotThree(eightVerdict),
            await taskState.ConfigureAwait(false),
            "Windows / driver managed • buffer flushing ponechat zapnutý");
        if (!token.IsCancellationRequested)
        {
            lock (SnapshotLock)
            {
                _recentSnapshot = snapshot;
                _recentSnapshotStamp = Stopwatch.GetTimestamp();
            }
        }
        return snapshot;
    }
}

