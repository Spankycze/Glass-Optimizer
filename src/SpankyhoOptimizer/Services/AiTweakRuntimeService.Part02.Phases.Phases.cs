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
                if (await TickDispatchScanItemPhaseAsync(config, t, token) == 1)
                {
                    actions++;
                    if (actions >= 3) break;
                }
            }
            if (actions > 0) _cooldown = DateTime.UtcNow.AddSeconds(Math.Clamp(config.ActionCooldownSeconds, 0, 3600));
    }
}

