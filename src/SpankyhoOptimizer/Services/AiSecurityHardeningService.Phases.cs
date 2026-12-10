using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSecurityHardeningService
{

    public async Task TickAsyncPhase(bool enabled, CancellationToken token)
    {
        try
        {
            _lastError = string.Empty;
            Directory.CreateDirectory(Root);
            if (File.Exists(StatePath))
                _owned = JsonSerializer.Deserialize<Dictionary<string, Ownership>>(
                    await File.ReadAllTextAsync(StatePath, token).ConfigureAwait(false))
                    ?? new(StringComparer.OrdinalIgnoreCase);

            if (!enabled)
            {
                foreach (Target target in Targets)
                    if (_owned.TryGetValue(target.Id, out var own) && own.Managed && !own.Suppressed)
                        await RestoreOwnedAsync(target, own, token).ConfigureAwait(false);
                _lastAction = "Security scope disabled; AI-owned values restored";
                await PublishAsync(false, token).ConfigureAwait(false);
                return;
            }

            if (!IsElevated())
            {
                _lastAction = "Security guard waits for elevated runtime";
                _nextAuditUtc = DateTime.UtcNow.AddMinutes(2);
                await PublishAsync(true, token).ConfigureAwait(false);
                return;
            }

            int actions = 0;
            foreach (Target target in Targets)
            {
                token.ThrowIfCancellationRequested();
                var current = Read(target);
                if (_owned.TryGetValue(target.Id, out var own))
                {
                    if (own.Suppressed) continue;
                    if (own.Managed && (!current.Exists || current.Value != own.AppliedValue))
                    {
                        _owned[target.Id] = own with
                        {
                            Managed = false,
                            Suppressed = true,
                            ManualOverrides = own.ManualOverrides + 1
                        };
                        _lastAction = "Preserved manual security override: " + target.Id;
                        await PersistAsync(token).ConfigureAwait(false);
                        continue;
                    }
                }

                if (current.Exists && current.Value == target.Value) continue;
                if (actions >= 2) break;

                own = new(target.Id, current.Exists, current.Value, target.Value, true, false,
                    own?.ManualOverrides ?? 0);
                _owned[target.Id] = own;
                await PersistAsync(token).ConfigureAwait(false);

                try
                {
                    Write(target, target.Value);
                    var verify = Read(target);
                    if (!verify.Exists || verify.Value != target.Value)
                        throw new InvalidOperationException("Security read-back failed: " + target.Id);
                    _lastAction = "Hardened " + target.Id;
                    actions++;
                }
                catch (Exception ex)
                {
                    _lastError = ex.GetBaseException().Message;
                    try { await RestoreOwnedAsync(target, own, CancellationToken.None).ConfigureAwait(false); }
                    catch (Exception rollback) { _lastError += "; rollback: " + rollback.GetBaseException().Message; }
                }
            }

            await PersistAsync(CancellationToken.None).ConfigureAwait(false);
            _nextAuditUtc = DateTime.UtcNow.AddMinutes(actions > 0 ? 1 : 5);
            await PublishAsync(true, CancellationToken.None).ConfigureAwait(false);
        }
        finally { Gate.Release(); }
    }
}
