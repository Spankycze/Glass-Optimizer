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
    public static async Task<IReadOnlyList<UpstreamSourceStatus>> UpdateSourcesAsync(
        IEnumerable<string> ids,
        CancellationToken token = default,
        Action<int, int, string>? progress = null)
    {
        var wanted = ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var selected = GetSources().Where(source => wanted.Contains(source.Id)).ToArray();
        var result = new List<UpstreamSourceStatus>(selected.Length);

        for (int i = 0; i < selected.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var source = selected[i];
            progress?.Invoke(i + 1, selected.Length, source.Name);
            result.Add(await CheckOneAsync(source.Id, source.Name, source.Repo, force: true, token).ConfigureAwait(false));
        }

        return result;
    }

    public static async Task<IReadOnlyList<UpstreamSourceStatus>> CheckAllAsync(bool force, CancellationToken token = default)
    {
        Directory.CreateDirectory(Root);
        if (!force && !AutoCheckEnabled) return ReadCachedStatuses();
        var sources = GetSources();
        var result = new List<UpstreamSourceStatus>(sources.Count);
        foreach (var source in sources)
        {
            token.ThrowIfCancellationRequested();
            result.Add(await CheckOneAsync(source.Id, source.Name, source.Repo, force, token));
        }
        return result;
    }

    public static IReadOnlyList<UpstreamSourceStatus> ReadCachedStatuses()
    {
        return GetSources().Select(source => Status(source.Id, source.Name, source.Repo, LoadState(source.Id))).ToArray();
    }

    private static async Task<UpstreamSourceStatus> CheckOneAsync(string id, string name, string repo, bool force, CancellationToken token)
    {
        var gate = SourceGates[id];
        await gate.WaitAsync(token).ConfigureAwait(false);
        UpstreamState? state = null;
        try
        {
            string dir = Path.Combine(Root, id); Directory.CreateDirectory(dir);
            RecoverInterruptedSnapshotSwap(dir);
            state = LoadState(id);
            bool snapshot = HasVerifiedSnapshot(id, state?.Commit);
            if (!UpstreamUpdatePolicy.ShouldProbe(force, AutoCheckEnabled, snapshot, state?.LastCheckedUtc, DateTime.UtcNow))
                return Status(id, name, repo, state);
            string latest = await GetHeadCommitAsync(repo, token).ConfigureAwait(false);
            state = state == null ? new UpstreamState("-", DateTime.UtcNow, null, latest)
                : state with { LastCheckedUtc = DateTime.UtcNow, LatestCommit = latest };
            SaveState(id, state);
            bool changed = !snapshot || !string.Equals(state.Commit, latest, StringComparison.OrdinalIgnoreCase);
            if (changed)
            {
                await DownloadSnapshotAsync(repo, latest, dir, token).ConfigureAwait(false);
                state = state with { Commit = latest, LastUpdatedUtc = DateTime.UtcNow };
            }
            state = state with { LastError = null };
            SaveState(id, state); // Snapshot truth survives even if a consumer rejects its new schema.
            token.ThrowIfCancellationRequested();
            if (id == "winutil")
                WinUtilServicePolicy.Activate(Path.Combine(dir, "current"), latest);
            return Status(id, name, repo, state);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            LogService.Error("upstream", "Source/adapter update failed: " + name, ex);
            if (state != null)
            {
                state = state with { LastError = ex.Message };
                SaveState(id, state);
            }
            return Status(id, name, repo, state, ex.Message);
        }
        finally { gate.Release(); }
    }

    private static async Task<string> GetHeadCommitAsync(string repo, CancellationToken token)
    {
        using var requestCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        requestCts.CancelAfter(TimeSpan.FromSeconds(8));

        using var response = await Http.GetAsync(
            $"https://api.github.com/repos/{repo}/commits?per_page=1",
            HttpCompletionOption.ResponseHeadersRead,
            requestCts.Token).ConfigureAwait(false);

        if ((int)response.StatusCode == 403 &&
            response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) &&
            remaining.FirstOrDefault() == "0")
            throw new HttpRequestException("GitHub API rate limit byl vyčerpán.");

        response.EnsureSuccessStatusCode();
        string json = await response.Content.ReadAsStringAsync(requestCts.Token).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
            throw new InvalidDataException("GitHub nevrátil commit.");
        return root[0].GetProperty("sha").GetString()
            ?? throw new InvalidDataException("Chybí SHA commitu.");
    }


}
