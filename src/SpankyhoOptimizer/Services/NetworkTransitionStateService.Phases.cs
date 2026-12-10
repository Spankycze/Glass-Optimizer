using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class NetworkTransitionStateService
{

    internal static async Task RunBatchParitySmokeAsyncPhase(CancellationToken token)
    {
        for (int pass = 0; pass < 3; pass++)
        {
            token.ThrowIfCancellationRequested();
            // Match the OLD implementation precisely: five concurrently
            // launched netsh processes, not five sequential launches.
            var referenceWatch = System.Diagnostics.Stopwatch.StartNew();
            var reference = await Task.WhenAll(ReadOnlyCommands.Select(command =>
                ProcessRunner.RunAsync("netsh.exe", command, TimeSpan.FromSeconds(15), token)))
                .ConfigureAwait(false);
            referenceWatch.Stop();
            var batchWatch = System.Diagnostics.Stopwatch.StartNew();
            var batch = await RunBatchedNetshAsync(token).ConfigureAwait(false);
            batchWatch.Stop();
            if (!batch.Success || string.IsNullOrWhiteSpace(batch.StdOut) ||
                reference.Any(r => !r.Success || string.IsNullOrWhiteSpace(r.StdOut)))
                throw new InvalidOperationException("Read-only network transition netsh status unavailable.");
            // Compare characteristic non-volatile native output lines, not
            // English/Czech labels or dynamically changing timers.
            foreach (var standalone in reference)
            {
                if (RustNativeCore.TryCheckNetTransitionBatchParity(
                        standalone.StdOut, batch.StdOut,
                        out int parityCode, out string? missingMarker))
                {
                    if (parityCode != RustNativeCore.NetParityMatch)
                        throw new InvalidOperationException("Batched netsh output does not match standalone command: " +
                            missingMarker);
                    continue;
                }
                string? marker = standalone.StdOut
                    .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Trim())
                    .FirstOrDefault(x => x.Length >= 7 &&
                        !x.Contains("Querying", StringComparison.OrdinalIgnoreCase) &&
                        !x.Contains("Dotaz", StringComparison.OrdinalIgnoreCase) &&
                        !x.Contains("Random Time", StringComparison.OrdinalIgnoreCase) &&
                        !x.StartsWith("---", StringComparison.Ordinal));
                if (marker == null ||
                    !batch.StdOut.Contains(marker, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Batched netsh output does not match standalone command: " +
                        marker);
            }
            LogService.Info("performance",
                "NETWORK_TRANSITION_BATCH_PARITY_OK pass=" + (pass + 1) +
                " separateProcesses=5 batchProcesses=1 parallelFiveMs=" +
                referenceWatch.ElapsedMilliseconds + " batchMs=" + batchWatch.ElapsedMilliseconds);
        }
    }
}

