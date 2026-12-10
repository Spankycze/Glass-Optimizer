using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;
namespace SpankyhoOptimizer.Services;

public sealed record SnapshotTweak(string Id, bool Value);
public sealed record SnapshotServiceState(string Name, int StartType);
public sealed record SnapshotTaskState(string Path, bool Enabled);
public sealed record OptimizerSystemSnapshot(string Id, DateTimeOffset Created, int WindowsBuild, string PowerPlan,
    SnapshotTweak[] Tweaks, SnapshotServiceState[] Services, SnapshotTaskState[] Tasks, string[] KeepFeatures);
public sealed record SnapshotRestoreOptions(bool Tweaks = true, bool Services = true, bool Tasks = true, bool Power = true);
public static partial class SystemStateSnapshotService
{
    private static string Root => Path.Combine(LogService.Root, "snapshots");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public static async Task<string> CaptureAsync(CancellationToken token = default)
    {
        UserFeatureProfile featureProfile = UserFeatureProfileService.Load();
        if (featureProfile.IsUntrusted)
            throw new InvalidOperationException(
                "Snapshot nelze vytvořit: uložené používané funkce nejsou bezpečně čitelné.");
        Directory.CreateDirectory(Root); string id = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6];
        string dir = Path.Combine(Root, id); Directory.CreateDirectory(dir);
        var tweaks = BuildAllTweaks(); await new TweakEngine().DetectAsync(tweaks, token);
        // Tweak detection above already touches the service catalog. Prefer its fresh cache and
        // only scan when absent/stale instead of forcing a second registry enumeration.
        var servicesTask = new ServiceCatalogService().GetAsync(false, token);
        // Snapshot persists only Path + Enabled. Reuse the fresh inventory produced by tweak
        // detection above; forcing another Task Scheduler enumeration adds no snapshot fidelity.
        var tasksTask = new TaskSchedulerService().GetBasicAsync(false, token);
        await Task.WhenAll(servicesTask, tasksTask);
        var snap = new OptimizerSystemSnapshot(id, DateTimeOffset.Now, Environment.OSVersion.Version.Build,
            NativeCore.GetActivePowerScheme().ToString("D"), tweaks.Where(x => x.IsLoaded).Select(x => new SnapshotTweak(x.Id, x.Current)).ToArray(),
            (await servicesTask).Select(x => new SnapshotServiceState(x.Name, x.StartType)).ToArray(),
            (await tasksTask).Select(x => new SnapshotTaskState(x.Path, x.Enabled)).ToArray(), featureProfile.KeepFeatures);
        string file = Path.Combine(dir, "snapshot.json"); await AtomicFileService.WriteTextAsync(file, JsonSerializer.Serialize(snap, Json), token); return file;
    }
    public static OptimizerSystemSnapshot[] List() => ListRecent(int.MaxValue);

    public static OptimizerSystemSnapshot[] ListRecent(int maxCount)
    {
        try
        {
            if (maxCount <= 0 || !Directory.Exists(Root))
                return Array.Empty<OptimizerSystemSnapshot>();

            var snapshots = new List<OptimizerSystemSnapshot>();
            foreach (string directory in Directory.EnumerateDirectories(Root))
            {
                try
                {
                    string id = Path.GetFileName(directory);
                    string file = GetSnapshotFile(id);
                    if (File.Exists(file))
                        snapshots.Add(DeserializeSnapshot(File.ReadAllText(file), id));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
                {
                    // One invalid entry must not hide the remaining snapshots.
                }
            }
            return snapshots.OrderByDescending(x => x.Created).Take(maxCount).ToArray();
        }
        catch { return Array.Empty<OptimizerSystemSnapshot>(); }
    }
    private static string GetSnapshotFile(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id is "." or ".." ||
            id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            id.EndsWith('.') || id.EndsWith(' ') || Path.IsPathRooted(id))
            throw new InvalidDataException("Identifikátor snapshotu není platný název složky.");

        string directory = Path.Combine(Root, id);
        string file = Path.Combine(directory, "snapshot.json");
        foreach (string path in new[] { Root, directory, file })
        {
            if ((Directory.Exists(path) || File.Exists(path)) &&
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Snapshot nesmí odkazovat mimo vlastní složku.");
        }
        return file;
    }

    private static OptimizerSystemSnapshot DeserializeSnapshot(string json, string id)
    {
        var snap = JsonSerializer.Deserialize<OptimizerSystemSnapshot>(json);
        if (snap is null || !string.Equals(snap.Id, id, StringComparison.Ordinal) ||
            snap.Tweaks is null || snap.Services is null || snap.Tasks is null ||
            snap.KeepFeatures is null ||
            snap.Tweaks.Any(x => x is null || string.IsNullOrWhiteSpace(x.Id)) ||
            snap.Services.Any(x => x is null || string.IsNullOrWhiteSpace(x.Name) || x.StartType is < 0 or > 4) ||
            snap.Tasks.Any(x => x is null || string.IsNullOrWhiteSpace(x.Path)))
            throw new InvalidDataException("Snapshot má neplatná data nebo nesouhlasí s vybranou složkou.");
        return snap;
    }

    public static async Task<string[]> RestoreAsync(string id, SnapshotRestoreOptions options, CancellationToken token = default)
    {
        var (gateHandled, gateResult, snap, plan) = await RestoreSnapshotGatePhaseAsync(id, options, token);
        if (gateHandled) return gateResult;
        var errors = new List<string>();
        await RestoreSnapshotTweaksPhaseAsync(snap, options, errors, token);
        await RestoreSnapshotServicesPhaseAsync(snap, options, errors, token);
        token.ThrowIfCancellationRequested();
        await RestoreSnapshotTasksPowerPhaseAsync(snap, options, errors, token, plan);
        // KEEP preferences are not one of the selected snapshot components.
        // Preserve the user's current protections, even for an older snapshot.
        return errors.ToArray();
    }
    public static List<TweakDefinition> BuildAllTweaks()
    {
        var src = new (string, string?)[] { ("system", null), ("gpu", null), ("memory", null), ("storage", null), ("network", null), ("ui", null), ("update", null), ("privacy", null), ("ai", null), ("defender", null), ("components", "Služby"), ("components", "Ovladače"), ("components", "Task Scheduler") };
        var map = new Dictionary<string, TweakDefinition>(StringComparer.OrdinalIgnoreCase); foreach (var x in src) foreach (var t in CatalogService.GetTweaks(x.Item1, x.Item2)) map.TryAdd(t.Id, t); return map.Values.ToList();
    }
}
