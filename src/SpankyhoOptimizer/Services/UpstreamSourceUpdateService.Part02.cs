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

    private static async Task DownloadSnapshotAsync(string repo, string commit, string dir, CancellationToken token)
    {
        string zip = Path.Combine(dir, "snapshot.zip");
        string staging = Path.Combine(dir, "staging");
        string next = Path.Combine(dir, "next");

        try
        {
            RecoverInterruptedSnapshotSwap(dir);
            TryDeleteFile(zip);
            TryDeleteDirectory(staging);
            TryDeleteDirectory(next);

            using var downloadCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            downloadCts.CancelAfter(TimeSpan.FromSeconds(90));
            using (var response = await Http.GetAsync(
                $"https://api.github.com/repos/{repo}/zipball/{commit}",
                HttpCompletionOption.ResponseHeadersRead,
                downloadCts.Token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is long contentLength &&
                    contentLength > MaxSnapshotDownloadBytes)
                    throw new InvalidDataException($"GitHub snapshot je příliš velký ({contentLength / 1024 / 1024} MB).");

                await using var input = await response.Content.ReadAsStreamAsync(downloadCts.Token).ConfigureAwait(false);
                await using var output = File.Create(zip);
                var buffer = new byte[128 * 1024];
                long total = 0;
                while (true)
                {
                    int read = await input.ReadAsync(buffer, downloadCts.Token).ConfigureAwait(false);
                    if (read == 0) break;
                    total += read;
                    if (total > MaxSnapshotDownloadBytes)
                        throw new InvalidDataException("GitHub snapshot překročil maximální povolenou velikost.");
                    await output.WriteAsync(buffer.AsMemory(0, read), downloadCts.Token).ConfigureAwait(false);
                }
            }

            ValidateSnapshotZip(zip);
            Directory.CreateDirectory(staging);
            await ZipFile.ExtractToDirectoryAsync(zip, staging, overwriteFiles: true, token).ConfigureAwait(false);
            string[] roots = Directory.GetDirectories(staging);
            string extracted = roots.Length == 1 && !Directory.EnumerateFiles(staging).Any()
                ? roots[0]
                : staging;

            if (string.Equals(extracted, staging, StringComparison.OrdinalIgnoreCase))
            {
                Directory.Move(staging, next);
            }
            else
            {
                Directory.Move(extracted, next);
                TryDeleteDirectory(staging);
            }

            if (!Directory.EnumerateFileSystemEntries(next).Any())
                throw new InvalidDataException("Stažený GitHub snapshot je prázdný.");

            token.ThrowIfCancellationRequested();
            AtomicWriteAllText(Path.Combine(next, ".spanky-source-commit"), commit);
            CommitSnapshotSwap(dir);
        }
        finally
        {
            TryDeleteFile(zip);
            TryDeleteDirectory(staging);
            TryDeleteDirectory(next);
        }
    }

    // Prepare everything before touching the known-good snapshot. If the final
    // swap fails, restore the old current directory so a cancelled/failed update
    // cannot corrupt cache state. Once the new revision is activated the
    // superseded copy is reclaimed in the same call: recovery promotes
    // 'previous' only while 'current' is missing, so after a committed swap no
    // code path reads it again, yet it kept the whole previous revision on disk
    // (tens of MiB per source) until the next update happened to delete it.
    internal static void CommitSnapshotSwap(string directory)
    {
        string next = Path.Combine(directory, "next");
        string current = Path.Combine(directory, "current");
        string previous = Path.Combine(directory, "previous");

        TryDeleteDirectory(previous);
        bool currentMoved = false;
        try
        {
            if (Directory.Exists(current))
            {
                Directory.Move(current, previous);
                currentMoved = true;
            }

            Directory.Move(next, current);
        }
        catch
        {
            if (!Directory.Exists(current) && currentMoved && Directory.Exists(previous))
                Directory.Move(previous, current);
            throw;
        }

        if (currentMoved)
            TryDeleteDirectory(previous);
    }

    private static void ValidateSnapshotZip(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        if (archive.Entries.Count == 0)
            throw new InvalidDataException("GitHub snapshot ZIP je prázdný.");
        if (archive.Entries.Count > MaxSnapshotEntries)
            throw new InvalidDataException($"GitHub snapshot obsahuje příliš mnoho položek ({archive.Entries.Count}).");

        long expandedBytes = 0;
        int files = 0;
        foreach (var entry in archive.Entries)
        {
            bool pathSafe;
            if (RustNativeCore.TryUpstreamIsZipEntryPathSafe(entry.FullName, out bool nativeSafe))
            {
                pathSafe = nativeSafe;
            }
            else
            {
                string normalized = entry.FullName.Replace('\\', '/');
                pathSafe = !normalized.StartsWith("/", StringComparison.Ordinal) &&
                    !normalized.Split('/', StringSplitOptions.RemoveEmptyEntries).Any(part => part == "..");
            }
            if (!pathSafe)
                throw new InvalidDataException("GitHub snapshot obsahuje neplatnou cestu.");

            expandedBytes = checked(expandedBytes + entry.Length);
            if (expandedBytes > MaxSnapshotExpandedBytes)
                throw new InvalidDataException("Rozbalený GitHub snapshot překročil bezpečný velikostní limit.");
            if (!string.IsNullOrEmpty(entry.Name))
                files++;
        }

        if (files == 0)
            throw new InvalidDataException("GitHub snapshot neobsahuje žádné soubory.");
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { }
    }

    private static UpstreamState? LoadState(string id)
    {
        try
        {
            string file = Path.Combine(Root, id, "state.json");
            if (!File.Exists(file)) file = Path.Combine(LegacyRoot, id, "state.json");
            return File.Exists(file) ? JsonSerializer.Deserialize<UpstreamState>(File.ReadAllText(file)) : null;
        }
        catch { return null; }
    }

    private static void SaveState(string id, UpstreamState state)
    {
        string dir = Path.Combine(Root, id);
        Directory.CreateDirectory(dir);
        AtomicWriteAllText(Path.Combine(dir, "state.json"), JsonSerializer.Serialize(state, IndentedJson));
    }

    private static void AtomicWriteAllText(string path, string content)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, content); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SpankyhoOptimizer", "1.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }
}
