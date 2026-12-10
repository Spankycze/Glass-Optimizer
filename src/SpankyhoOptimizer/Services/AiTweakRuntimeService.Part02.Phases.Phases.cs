using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiTweakRuntimeService
{

    private async Task<(TweakDefinition[] Defs, bool Enabled, bool Handled)> TickDispatchBranchesPhaseAsync(
        AiSystemRuntimeConfig config, bool realIdle, double load, bool gameActive, AiSystemPerformanceSample? suppliedSample, CancellationToken token)
    {
            var defs = _definitions ??= _catalog().ToArray();
            // The central self-optimization switch also controls whether
            // new automatic registry tweaks are admitted. On AI-off we still
            // enter the existing owned-value restoration branch below.
            bool enabled = AiTweakRuntimePolicy.AllowsNewTweakWrite(config);
            if (_feedbackRequired && enabled)
                await EvaluateMeasuredSafeAsync(config, defs, realIdle, load, gameActive, suppliedSample, token).ConfigureAwait(false);
            else if (!enabled)
            {
                if (_feedbackRequired) await EndMeasuredTrialAsync(defs, "AI scope disabled", token).ConfigureAwait(false);
                _observed.Clear();
                foreach (var row in _owned.Values.Where(x => x.Managed).ToArray())
                {
                    token.ThrowIfCancellationRequested();
                    var t = defs.FirstOrDefault(x => SameTweakId(x.Id, row.Id) && SameOwnedTarget(x, row.Target));
                    if (t == null) { _lastError = "Catalog target unavailable: " + row.Id; continue; }
                    try { await RestoreOwnedAsync(t, row, token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { _lastError = "Restore " + t.Id + ": " + ex.GetBaseException().Message; }
                }
            }
        return (defs, enabled, true);
    }

    private async Task TickDispatchScanPhaseAsync(AiSystemRuntimeConfig config, TweakDefinition[] defs, CancellationToken token)
    {
            // Both reads and mutations are bounded: scan up to 12, apply up to 3 each maintenance cycle.
            int actions = 0;
            for (int i = 0; i < Math.Min(12, defs.Length); i++)
            {
                token.ThrowIfCancellationRequested();
                var t = defs[_cursor++ % defs.Length];
                if (AiTweakRuntimePolicy.DeferredReason(t).Length != 0 || _backend.DeferredReason(t).Length != 0) continue;
                try
                {
                if (_owned.TryGetValue(t.Id, out var row))
                {
                    if (row.Suppressed) continue;
                    if (!SameOwnedTarget(t, row.Target)) { _lastError = "Catalog target changed: " + t.Id; continue; }
                    if (row.Managed)
                    {
                        if (await _backend.CaptureAsync(t, token).ConfigureAwait(false) != row.Applied)
                            await PreserveOverrideAsync(row, token).ConfigureAwait(false);
                        continue;
                    }
                }
                DateTime now = DateTime.UtcNow; // journal record only
                long observationStamp = Stopwatch.GetTimestamp();
                if (!_observed.TryGetValue(t.Id, out var since))
                    _observed[t.Id] = since = observationStamp;
                if (!AiTweakMonotonicTimingPolicy.HasElapsed(since, observationStamp,
                    Stopwatch.Frequency, TimeSpan.FromSeconds(Math.Clamp(
                        config.ObservationSeconds > 0 ? config.ObservationSeconds : 180, 0, 3600))))
                    continue;
                if (await _backend.IsEnabledAsync(t, token).ConfigureAwait(false)) continue; // never claim pre-existing manual settings
                using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
                budget.CancelAfter(TimeSpan.FromSeconds(20));
                string original = await _backend.CaptureAsync(t, budget.Token).ConfigureAwait(false);
                row = new(t.Id, Target(t), "ai." + t.Id + "." + Guid.NewGuid().ToString("N"),
                    original, _backend.ExpectedSignature(t), true, false, false, now, "Pending transaction");
                _owned.TryGetValue(t.Id, out var precedingOwner);
                _owned[t.Id] = row;
                try
                {
                    await PersistAsync(budget.Token).ConfigureAwait(false); // ownership BEFORE backend mutation
                }
                catch
                {
                    // No backend write was attempted. A failed ownership
                    // journal cannot authorize an in-memory managed row.
                    if (precedingOwner is null) _owned.Remove(t.Id);
                    else _owned[t.Id] = precedingOwner;
                    throw;
                }
                try
                {
                    RequireLiveTweakWriteScope();
                    await EnsureOwnershipJournalUnchangedAsync(budget.Token).ConfigureAwait(false);
                    await _backend.ApplyAsync(t, row.BackupId, budget.Token).ConfigureAwait(false);
                    if (await _backend.CaptureAsync(t, budget.Token).ConfigureAwait(false) != row.Applied)
                        throw new InvalidOperationException("AI tweak read-back failed: " + t.Id);
                    _owned[t.Id] = row with { Reason = "Catalog recommended policy", ChangedUtc = DateTime.UtcNow };
                    _lastAction = "Applied " + t.Id + " (catalog policy)";
                }
                catch (Exception ex)
                {
                    _lastError = ex.GetBaseException().Message;
                    using var rollback = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                    try
                    {
                        string current = await _backend.CaptureAsync(t, rollback.Token).ConfigureAwait(false);
                        // AI only owns its exact applied signature. A
                        // different value indicates a user/external write,
                        // not an invitation to overwrite it on failure.
                        if (current != row.Applied && current != row.Original)
                        {
                            await PreserveOverrideAsync(row, rollback.Token).ConfigureAwait(false);
                            throw new InvalidOperationException(
                                "AI rollback skipped: externally changed tweak preserved");
                        }
                        if (current == row.Applied && current != row.Original)
                        {
                            await EnsureOwnershipJournalUnchangedAsync(rollback.Token).ConfigureAwait(false);
                            await _backend.RestoreAsync(t, row.BackupId, row.Original, rollback.Token).ConfigureAwait(false);
                        }
                        if (await _backend.CaptureAsync(t, rollback.Token).ConfigureAwait(false) != row.Original)
                            throw new InvalidOperationException("Rollback read-back failed");
                        _owned[t.Id] = row with { Managed = false, Suppressed = true, Reason = "Apply failed; restored; manual review" };
                    }
                    catch (Exception restoreError) { _lastError += "; " + restoreError.Message; }
                    await PersistAsync(CancellationToken.None).ConfigureAwait(false);
                    if (ex is OperationCanceledException) throw;
                }
                await PersistAsync(CancellationToken.None).ConfigureAwait(false);
                if (++actions >= 3) break;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    _lastError = t.Id + ": " + ex.GetBaseException().Message;
                    if (!_owned.TryGetValue(t.Id, out var failed) || !failed.Managed)
                    {
                        _owned[t.Id] = new(t.Id, Target(t), "", "", "", false, true, false,
                            DateTime.UtcNow, "Deferred after probe/preflight failure: " + ex.GetBaseException().Message);
                        await PersistAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                }
            }
            if (actions > 0) _cooldown = DateTime.UtcNow.AddSeconds(Math.Clamp(config.ActionCooldownSeconds, 0, 3600));
    }
}

