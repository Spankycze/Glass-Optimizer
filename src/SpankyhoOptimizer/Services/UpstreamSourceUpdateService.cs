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

public sealed record UpstreamSourceStatus(string Id, string Name, string Repository, string Commit, DateTime? LastCheckedUtc, DateTime? LastUpdatedUtc, bool UpdateDownloaded, string? Error)
{
    public string LatestCommit { get; init; } = "-";
    public string IntegrationMode => UpstreamUpdatePolicy.IntegrationMode(Id);
    public bool NewerSourceAvailable => LatestCommit != "-" && !string.Equals(Commit, LatestCommit, StringComparison.OrdinalIgnoreCase);
}
public sealed record UpstreamUpdateCandidate(string Id, string Name, string Repository, string CurrentCommit, string LatestCommit);
internal sealed record UpstreamState(string Commit, DateTime LastCheckedUtc, DateTime? LastUpdatedUtc, string? LatestCommit = null, string? LastError = null);

public static partial class UpstreamSourceUpdateService
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    private const long MaxSnapshotDownloadBytes = 512L * 1024 * 1024;
    private const long MaxSnapshotExpandedBytes = 1536L * 1024 * 1024;
    private const int MaxSnapshotEntries = 100_000;
    private static readonly (string Id, string Name, string Repo)[] CoreSources =
    {
        ("winutil", "WinUtil", "ChrisTitusTech/winutil"),
        ("sophia", "Sophia Script", "farag2/Sophia-Script-for-Windows"),
        ("win11debloat", "Win11Debloat", "Raphire/Win11Debloat"),
        ("winhance", "Winhance", "memstechtips/Winhance"),
        ("dnshop", "DNS-Hop", "center2055/DNS-Hop"),
        ("spicetify-marketplace", "Spicetify Marketplace", "spicetify/marketplace")
    };

    private static readonly IReadOnlyDictionary<string, SemaphoreSlim> SourceGates =
        CoreSources.ToDictionary(x => x.Id, _ => new SemaphoreSlim(1, 1), StringComparer.OrdinalIgnoreCase);
    private static IReadOnlyList<(string Id, string Name, string Repo)> GetSources() => CoreSources;

    // The crash window between renaming current -> previous and next -> current
    // must be repaired BEFORE touching old snapshots or making a network call.
    private static void RecoverInterruptedSnapshotSwap(string directory)
    {
        string current = Path.Combine(directory, "current");
        string previous = Path.Combine(directory, "previous");
        if (Directory.Exists(current) || !Directory.Exists(previous))
            return;

        // Only a snapshot previously committed by this updater can be
        // restored. A failed/incomplete directory must never replace current.
        string marker = Path.Combine(previous, ".spanky-source-commit");
        string revision = File.Exists(marker) ? File.ReadAllText(marker).Trim() : "";
        bool validRevision = RustNativeCore.TryUpstreamIsValidCommitSha(revision, out bool nativeValid)
            ? nativeValid
            : revision.Length == 40 && !revision.Any(c => !Uri.IsHexDigit(c));
        if (!validRevision ||
            !Directory.EnumerateFileSystemEntries(previous)
                .Any(entry => !string.Equals(entry, marker, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException(
                "Přerušená aktualizace obsahuje neověřenou předchozí kopii; data byla zachována.");

        // Atomic rename within the same snapshot parent. Do not delete the
        // previous backup before restoring the last known-good current state.
        Directory.Move(previous, current);
        LogService.Info("upstream", "Recovered interrupted source snapshot swap: " +
            Path.GetFileName(directory));
    }

    internal static string RunInterruptedSnapshotRecoverySmoke()
    {
        string root = Path.Combine(Path.GetTempPath(),
            "spanky-upstream-swap-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string current = Path.Combine(root, "current");
            string previous = Path.Combine(root, "previous");
            Directory.CreateDirectory(current);
            File.WriteAllText(Path.Combine(current, ".spanky-source-commit"), new string('a', 40));
            File.WriteAllText(Path.Combine(current, "settings.ps1"), "known-good-data");

            // Simulate process death immediately after current -> previous.
            Directory.Move(current, previous);
            RecoverInterruptedSnapshotSwap(root);
            if (!Directory.Exists(current) || Directory.Exists(previous) ||
                File.ReadAllText(Path.Combine(current, "settings.ps1")) != "known-good-data")
                throw new InvalidOperationException(
                    "Interrupted upstream source snapshot swap did not restore known-good current.");

            // Idempotent recovery; a valid current snapshot must never be
            // replaced with an older previous revision.
            Directory.CreateDirectory(previous);
            File.WriteAllText(Path.Combine(previous, ".spanky-source-commit"), new string('b', 40));
            File.WriteAllText(Path.Combine(previous, "settings.ps1"), "older-data");
            RecoverInterruptedSnapshotSwap(root);
            if (File.ReadAllText(Path.Combine(current, "settings.ps1")) != "known-good-data" ||
                File.ReadAllText(Path.Combine(previous, "settings.ps1")) != "older-data")
                throw new InvalidOperationException("Recovery overwrote an existing current snapshot.");

            Directory.Delete(current, recursive: true);
            Directory.Delete(previous, recursive: true);
            Directory.CreateDirectory(previous);
            File.WriteAllText(Path.Combine(previous, "settings.ps1"), "unverified-data");
            bool invalidRejected = false;
            try { RecoverInterruptedSnapshotSwap(root); }
            catch (InvalidDataException) { invalidRejected = true; }
            if (!invalidRejected || Directory.Exists(current) || !Directory.Exists(previous))
                throw new InvalidOperationException("Unverified recovery snapshot was promoted or deleted.");

            // A committed swap must reclaim the superseded revision, including a
            // stale 'previous' left behind by an earlier interrupted cycle.
            TryDeleteDirectory(previous);
            Directory.CreateDirectory(current);
            File.WriteAllText(Path.Combine(current, ".spanky-source-commit"), new string('b', 40));
            File.WriteAllText(Path.Combine(current, "settings.ps1"), "older-committed-data");
            Directory.CreateDirectory(previous);
            File.WriteAllText(Path.Combine(previous, "settings.ps1"), "stale-previous-data");
            string next = Path.Combine(root, "next");
            Directory.CreateDirectory(next);
            File.WriteAllText(Path.Combine(next, ".spanky-source-commit"), new string('c', 40));
            File.WriteAllText(Path.Combine(next, "settings.ps1"), "newer-data");
            CommitSnapshotSwap(root);
            if (Directory.Exists(previous) || Directory.Exists(next) ||
                File.ReadAllText(Path.Combine(current, "settings.ps1")) != "newer-data" ||
                File.ReadAllText(Path.Combine(current, ".spanky-source-commit")) != new string('c', 40))
                throw new InvalidOperationException(
                    "Committed upstream snapshot swap kept the superseded revision.");

            // A swap that cannot activate 'next' must leave the old revision
            // exactly where it was instead of reporting a completed update.
            File.WriteAllText(Path.Combine(current, "settings.ps1"), "known-good-data");
            bool swapFailed = false;
            try { CommitSnapshotSwap(root); }
            catch (DirectoryNotFoundException) { swapFailed = true; }
            if (!swapFailed || !Directory.Exists(current) || Directory.Exists(previous) ||
                File.ReadAllText(Path.Combine(current, "settings.ps1")) != "known-good-data")
                throw new InvalidOperationException(
                    "Failed upstream snapshot swap did not restore the previous current state.");

            return "UPSTREAM_SNAPSHOT_RECOVERY_SMOKE_OK restoredCurrent=true " +
                   "existingCurrentPreserved=true invalidPreviousPreserved=true " +
                   "supersededPreviousReclaimed=true failedSwapRestoredCurrent=true networkCalls=0";
        }
        finally { TryDeleteDirectory(root); }
    }

    private static bool HasVerifiedSnapshot(string id, string? commit)
    {
        if (string.IsNullOrEmpty(commit) || commit == "-") return false;
        try
        {
            string marker = Path.Combine(Root, id, "current", ".spanky-source-commit");
            return File.Exists(marker) && string.Equals(File.ReadAllText(marker).Trim(), commit, StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static UpstreamSourceStatus Status(string id, string name, string repo, UpstreamState? state, string? error = null) =>
        new(id, name, repo, state?.Commit ?? "-", state?.LastCheckedUtc, state?.LastUpdatedUtc,
            HasVerifiedSnapshot(id, state?.Commit), error ?? state?.LastError)
        { LatestCommit = state?.LatestCommit ?? "-" };
    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpankyhoOptimizer", "UpstreamSources");
    internal static string LegacyRoot => Path.Combine(LogService.Root, "UpstreamSources");
    private static string AutoCheckFile => Path.Combine(Root, "auto-check.txt");
    public static bool AutoCheckEnabled
    {
        get
        {
            string current = AutoCheckFile;
            if (File.Exists(current)) return ReadAutoCheckAt(current);
            return ReadAutoCheckAt(Path.Combine(LegacyRoot, "auto-check.txt"));
        }
    }
    public static void SetAutoCheckEnabled(bool enabled)
    {
        Directory.CreateDirectory(Root);
        AtomicWriteAllText(AutoCheckFile, enabled ? "1" : "0");
    }
    private static bool ReadAutoCheckAt(string path)
    {
        try { return !File.Exists(path) || !string.Equals(File.ReadAllText(path).Trim(), "0", StringComparison.Ordinal); }
        catch { return true; }
    }

    // Exercise the same atomic write/read-back backend on a disposable path.
    // Release smoke must NEVER rewrite the user's real auto-check.txt.
    internal static string RunIsolatedPersistenceSmoke()
    {
        string directory = Path.Combine(Path.GetTempPath(), "spanky-upstream-smoke-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "auto-check.txt");
        try
        {
            Directory.CreateDirectory(directory);
            AtomicWriteAllText(path, "0");
            if (ReadAutoCheckAt(path) || File.ReadAllText(path).Trim() != "0")
                throw new InvalidOperationException("Upstream auto-check isolated disable persistence failed.");
            AtomicWriteAllText(path, "1");
            if (!ReadAutoCheckAt(path) || File.ReadAllText(path).Trim() != "1")
                throw new InvalidOperationException("Upstream auto-check isolated enable persistence failed.");
            if (Directory.GetFiles(directory, "*.tmp").Length != 0)
                throw new InvalidOperationException("Upstream auto-check atomic temporary files leaked.");
            return "UPSTREAM_AUTOCHECK_PERSISTENCE_ISOLATED_SMOKE_OK writeReadback=true tempLeak=0 actualUserSettingsTouched=false";
        }
        finally
        {
            try { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); } catch { }
        }
    }

    public static async Task<IReadOnlyList<UpstreamUpdateCandidate>> ProbeUpdatesAsync(bool force, CancellationToken token = default)
    {
        if (!force && !AutoCheckEnabled) return Array.Empty<UpstreamUpdateCandidate>();
        Directory.CreateDirectory(Root);
        using var concurrency = new SemaphoreSlim(3, 3);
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
