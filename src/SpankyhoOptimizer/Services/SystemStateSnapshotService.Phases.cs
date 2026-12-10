using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;
namespace SpankyhoOptimizer.Services;

public static partial class SystemStateSnapshotService
{

    private static async Task<(bool Handled, string[] Result, OptimizerSystemSnapshot? Snap, Guid Plan)> RestoreSnapshotGatePhaseAsync(string id, SnapshotRestoreOptions options, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!options.Tweaks && !options.Services && !options.Tasks && !options.Power)
            return (true, new[] { "Není vybrána žádná část snapshotu k obnovení." }, null!, Guid.Empty);
        string file = GetSnapshotFile(id);
        if (!File.Exists(file)) return (true, new[] { "Snapshot nebyl nalezen." }, null!, Guid.Empty);
        var snap = DeserializeSnapshot(await File.ReadAllTextAsync(file, token), id);
        Guid plan = Guid.Empty;
        if (options.Power && (!Guid.TryParse(snap.PowerPlan, out plan) || plan == Guid.Empty))
            return (true, new[] { "Snapshot neobsahuje platný plán napájení; obnova nebyla zahájena." }, null!, plan);
        return (false, null!, snap, plan);
    }

    private static async Task RestoreSnapshotTweaksPhaseAsync(OptimizerSystemSnapshot snap, SnapshotRestoreOptions options, List<string> errors, CancellationToken token)
    {
        if (options.Tweaks)
        {
            var map = BuildAllTweaks().ToDictionary(x => x.Id, StringComparer.OrdinalIgnoreCase);
            var selected = new List<TweakDefinition>();
            foreach (var s in snap.Tweaks)
            {
                token.ThrowIfCancellationRequested();
                if (!map.TryGetValue(s.Id, out var t))
                {
                    errors.Add(s.Id + ": definice tweaku nebyla nalezena, položka nebyla obnovena.");
                    continue;
                }
                try
                {
                    t.Current = await t.DetectAsync(token);
                    t.IsLoaded = true;
                    t.Pending = s.Value;
                    if (t.IsDirty) selected.Add(t);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex) { errors.Add(t.Name + ": " + ex.Message); }
            }
            token.ThrowIfCancellationRequested();
            if (selected.Count > 0) errors.AddRange(await new TweakEngine().ApplyAsync(selected, token));
        }
    }

    private static async Task RestoreSnapshotServicesPhaseAsync(OptimizerSystemSnapshot snap, SnapshotRestoreOptions options, List<string> errors, CancellationToken token)
    {
        if (options.Services)
        {
            var serviceChanges = new List<ServiceChangeRequest>();
            foreach (var s in snap.Services)
            {
                if (s.StartType == 4 && !ServiceSafetyService.CanDisable(s.Name))
                    errors.Add(s.Name + ": bezpečnostní pravidla nepovolují vypnutí služby, položka nebyla obnovena.");
                else
                    serviceChanges.Add(new ServiceChangeRequest(s.Name, (uint)s.StartType));
            }
            if (serviceChanges.Count > 0)
            {
                try
                {
                    try
                    {
                        token.ThrowIfCancellationRequested();
                        var serviceErrors = await WorkerClientService.RunAsync<string[]>("service-set-batch",
                            WorkerPayloads.Encode(new ServiceBatchRequest(serviceChanges.ToArray())), TimeSpan.FromMinutes(5), token).ConfigureAwait(false);
                        errors.AddRange(serviceErrors);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                    catch (Exception ex) { errors.Add("Služby: " + ex.Message); }
                }
                finally
                {
                    // Even a lost or timed-out worker answer can mean the batch
                    // already reached the service controller; the cached startup
                    // and service inventory must stop vouching for old values.
                    StartupManagerService.InvalidateCache(invalidateTaskScheduler: false);
                }
            }
        }
    }

    private static async Task RestoreSnapshotTasksPowerPhaseAsync(OptimizerSystemSnapshot snap, SnapshotRestoreOptions options, List<string> errors, CancellationToken token, Guid plan)
    {
        if (options.Tasks)
        {
            var taskChanges = new List<(string Path, bool Enabled)>();
            foreach (var s in snap.Tasks)
            {
                if (!s.Enabled && !TaskSafetyService.CanDisable(s.Path))
                    errors.Add(s.Path + ": bezpečnostní pravidla nepovolují vypnutí úlohy, položka nebyla obnovena.");
                else
                    taskChanges.Add((s.Path, s.Enabled));
            }
            if (taskChanges.Count > 0)
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    errors.AddRange(await new TaskSchedulerService().SetEnabledBatchAsync(taskChanges.ToArray(), token));
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex) { errors.Add("Plánované úlohy: " + ex.Message); }
            }
        }
        token.ThrowIfCancellationRequested();
        if (options.Power)
        {
            try
            {
                NativeCore.SetActivePowerScheme(plan);
                if (NativeCore.GetActivePowerScheme() != plan)
                    errors.Add("Zpětné čtení nepotvrdilo obnovení plánu napájení.");
            }
            catch (Exception ex) { errors.Add("Plán napájení: " + ex.Message); }
            finally
            {
                // The success path used to leave the cached plan readings from
                // before the switch; the power pages then showed a stale scheme.
                PowerPlanStateService.InvalidateCache();
            }
        }
    }
}

