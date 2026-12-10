using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class HardwareTelemetryBridgeService
{
    // Only the final rename is retried. Never replace a valid last-good
    // snapshot with a partial document. On persistent failure the temp file
    // stays available for next tick's safe overwrite and another attempt.
    private static int MoveSnapshotWithRetry(string tempPath, string finalPath,
        Action<string, string, bool> move, Action<int> backoff)
    {
        for (int attempt = 1; attempt <= SnapshotRenameAttempts; attempt++)
        {
            try
            {
                move(tempPath, finalPath, true);
                return attempt;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                int backoffMs = RustNativeCore.TryTelemetryBridgeRetryBackoffMs(
                    attempt, SnapshotRenameAttempts, out int nativeBackoffMs)
                    ? nativeBackoffMs
                    : (attempt == SnapshotRenameAttempts ? 0 : attempt * 40);
                if (backoffMs <= 0)
                    throw;
                backoff(backoffMs);
            }
        }
        throw new InvalidOperationException("Unreachable snapshot move retry state.");
    }

    // Pure file-system workload in a temporary directory. Confirms that the
    // two-second bridge path avoids unnecessary directory syscalls yet repairs
    // an unexpectedly removed directory before writing. Never uses BridgeRoot.
    internal static string RunBridgeDirectoryHotpathSmoke()
    {
        string root = Path.Combine(Path.GetTempPath(),
            "SpankyBridgeFolderSmoke-" + Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(root, "snapshot");
        string tempFile = Path.Combine(folder, "snapshot.tmp");
        Directory.CreateDirectory(root);
        try
        {
            var writer = new SnapshotDirectoryWriter();
            byte[] payload = Encoding.UTF8.GetBytes("{\"status\":\"valid\"}");
            writer.WriteTemp(folder, tempFile, payload);
            for (int i = 0; i < 16; i++)
                writer.WriteTemp(folder, tempFile, payload);
            if (writer.DirectoryPrepareCount != 1 ||
                !File.ReadAllBytes(tempFile).AsSpan().SequenceEqual(payload))
                throw new InvalidOperationException(
                    "Bridge directory cache did not reuse the initial directory preparation.");

            Directory.Delete(folder, recursive: true);
            writer.WriteTemp(folder, tempFile, payload);
            if (writer.DirectoryPrepareCount != 2 ||
                !File.ReadAllBytes(tempFile).AsSpan().SequenceEqual(payload))
                throw new InvalidOperationException(
                    "Bridge directory deletion was not recovered on the next write.");

            string occupiedPath = Path.Combine(root, "occupied");
            File.WriteAllText(occupiedPath, "not a directory");
            bool stageReported = false;
            try
            {
                new SnapshotDirectoryWriter().WriteTemp(
                    Path.Combine(occupiedPath, "child"),
                    Path.Combine(occupiedPath, "child", "snapshot.tmp"), payload);
            }
            catch (IOException ex)
            {
                stageReported = ex.Message.Contains("stage=ensure-directory",
                    StringComparison.Ordinal) && ex.InnerException != null;
            }
            if (!stageReported)
                throw new InvalidOperationException(
                    "Bridge directory failure omitted its actionable IO stage.");

            bool moveStageReported = false;
            try
            {
                CommitSnapshotWithRetry(tempFile, Path.Combine(folder, "snapshot.json"),
                    (_, _, _) => throw new UnauthorizedAccessException("synthetic move denial"),
                    _ => { });
            }
            catch (IOException ex)
            {
                moveStageReported = ex.Message.Contains("stage=atomic-move",
                    StringComparison.Ordinal) && ex.InnerException is UnauthorizedAccessException;
            }
            if (!moveStageReported)
                throw new InvalidOperationException(
                    "Atomic move denial omitted its actionable IO stage and original cause.");

            // Benchmark ONLY the directory preparation operation, not disk
            // writes or CPU sensors, so the comparison is apples-to-apples.
            const int checks = 2500;
            long allocationBefore = GC.GetAllocatedBytesForCurrentThread();
            long stopwatchBefore = Stopwatch.GetTimestamp();
            for (int i = 0; i < checks; i++) Directory.CreateDirectory(folder);
            double baselineMs = Stopwatch.GetElapsedTime(stopwatchBefore).TotalMilliseconds;
            long baselineBytes = GC.GetAllocatedBytesForCurrentThread() - allocationBefore;

            allocationBefore = GC.GetAllocatedBytesForCurrentThread();
            stopwatchBefore = Stopwatch.GetTimestamp();
            for (int i = 0; i < checks; i++) writer.EnsureReady(folder);
            double reusedMs = Stopwatch.GetElapsedTime(stopwatchBefore).TotalMilliseconds;
            long reusedBytes = GC.GetAllocatedBytesForCurrentThread() - allocationBefore;

            if (writer.DirectoryPrepareCount != 2)
                throw new InvalidOperationException(
                    "Bridge directory cache reentered the filesystem unexpectedly.");

            return $"HARDWARE_BRIDGE_DIRECTORY_REUSE_SMOKE_OK checks={checks} " +
                $"prepareCalls={writer.DirectoryPrepareCount} deletionRecovered=true " +
                $"failureStages=ensure-directory,atomic-move baselineMs={baselineMs:F3} reusedMs={reusedMs:F3} " +
                $"baselineAllocB={baselineBytes} reusedAllocB={reusedBytes} protectedWrites=0";
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); }
            catch { /* Isolated diagnostic cleanup is best effort. */ }
        }
    }


}
