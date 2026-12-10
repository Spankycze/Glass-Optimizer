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

    private async Task TickHealthPhaseAsync(TweakDefinition[] defs, bool enabled, CancellationToken token)
    {
            if (_path == DefaultPath && !enabled)
            {
                Health = new(
                    DateTime.UtcNow,
                    false,
                    0,
                    0,
                    _owned.Values.Count(x => x.Managed),
                    0,
                    _restored,
                    _owned.Values.Count(x => x.ManualOverride),
                    string.IsNullOrWhiteSpace(_lastAction)
                        ? "Production registry-tweak AI retired; manual sections preserved"
                        : _lastAction,
                    _lastError,
                    Array.Empty<AiTweakRuntimeItem>(),
                    "Retired/manual-only",
                    0,
                    _performance.History.Count(x => x.Verdict == "Accepted"),
                    _performance.History.Count(x => x.Verdict != "Accepted"),
                    "System/UI/Explorer/Security registry automation is disabled by policy");
            }
            else
            {
                var items = defs.Select(t =>
                {
                    string reason = AiTweakRuntimePolicy.DeferredReason(t);
                    if (reason.Length == 0) reason = _backend.DeferredReason(t);
                    if (_feedbackRequired && reason.Length == 0)
                        reason = AiSystemPerformancePolicy.CandidateDeferredReason(
                            t, _latestSample?.ActiveComponents ?? "");
                    _owned.TryGetValue(t.Id, out var row);
                    return new AiTweakRuntimeItem(
                        t.Id,
                        t.Section,
                        reason.Length == 0 && row?.Suppressed != true,
                        row?.Managed == true,
                        reason.Length != 0
                            ? reason
                            : row?.Reason ?? "Observed; waits for quiet maintenance window");
                }).ToArray();

                Health = new(
                    DateTime.UtcNow,
                    enabled,
                    items.Length,
                    items.Count(x => x.Eligible),
                    _owned.Values.Count(x => x.Managed),
                    items.Count(x => !x.Eligible),
                    _restored,
                    _owned.Values.Count(x => x.ManualOverride),
                    _lastAction,
                    _lastError,
                    items,
                    _feedbackRequired
                        ? _performance.Trial?.Phase ?? "Observation"
                        : "Catalog policy (test backend)",
                    defs.Count(AiSystemPerformancePolicy.IsMeasuredCandidate),
                    _performance.History.Count(x => x.Verdict == "Accepted"),
                    _performance.History.Count(x => x.Verdict != "Accepted"),
                    _performance.LastEvidence);
            }
            if (_path == DefaultPath)
            {
                await AtomicFileService.WriteTextAsync(HealthPath, JsonSerializer.Serialize(Health), token).ConfigureAwait(false);
            }
    }
}

