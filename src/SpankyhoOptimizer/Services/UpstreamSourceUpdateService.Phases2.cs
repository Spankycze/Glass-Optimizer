using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class UpstreamSourceUpdateService
{

    public static async Task<IReadOnlyList<UpstreamUpdateCandidate>> ProbeUpdatesAsyncPhase(bool force, CancellationToken token, System.Threading.SemaphoreSlim concurrency)
    {
        var tasks = GetSources().Select(async source =>
        {
            await concurrency.WaitAsync(token).ConfigureAwait(false);
            var sourceGate = SourceGates[source.Id]; bool acquired = false;
            try
            {
                await sourceGate.WaitAsync(token).ConfigureAwait(false); acquired = true;
                RecoverInterruptedSnapshotSwap(Path.Combine(Root, source.Id));
                var state = LoadState(source.Id);
                bool snapshot = HasVerifiedSnapshot(source.Id, state?.Commit);
                if (!UpstreamUpdatePolicy.ShouldProbe(force, AutoCheckEnabled, snapshot, state?.LastCheckedUtc, DateTime.UtcNow))
                    return null;
                string latest = await GetHeadCommitAsync(source.Repo, token).ConfigureAwait(false);
                // Observing HEAD is not downloading or activating it. Keep these revisions separate.
                var observed = state == null
                    ? new UpstreamState("-", DateTime.UtcNow, null, latest)
                    : state with { LastCheckedUtc = DateTime.UtcNow, LatestCommit = latest };
                SaveState(source.Id, observed);
                if (snapshot && string.Equals(observed.Commit, latest, StringComparison.OrdinalIgnoreCase) && observed.LastError == null)
                    return null;
                return new UpstreamUpdateCandidate(source.Id, source.Name, source.Repo, observed.Commit, latest);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            { LogService.Info("upstream", "Source probe timed out: " + source.Name); return null; }
            catch (Exception ex) when (ex is not OperationCanceledException)
            { LogService.Error("upstream", "Source probe failed: " + source.Name, ex); return null; }
            finally { if (acquired) sourceGate.Release(); concurrency.Release(); }
        }).ToArray();
        var result = await Task.WhenAll(tasks).ConfigureAwait(false);
        return result.Where(x => x != null).Cast<UpstreamUpdateCandidate>().ToArray();
    }
}
