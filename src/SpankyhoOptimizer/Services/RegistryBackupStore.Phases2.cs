using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed partial class RegistryBackupStore
{

    public async Task SaveOriginalsAsyncPhase(IReadOnlyList<Target> targets, CancellationToken token)
    {
        try
        {
            Dictionary<string, RegistryBackupValue> dictionary = await LoadAsync();
            var pending = new Dictionary<string, RegistryBackupValue>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (Target target in targets)
                {
                    token.ThrowIfCancellationRequested();
                    // A previously used ID must never silently adopt a different
                    // HKCU/HKLM hive, registry key or value name.
                    if (dictionary.TryGetValue(target.Id, out RegistryBackupValue? existing))
                    {
                        ValidateBackupTargetIdentity(target.Id, target.Hive, target.Path,
                            target.Name, existing);
                        continue;
                    }
                    if (!pending.ContainsKey(target.Id))
                        pending[target.Id] = CaptureOriginal(target);
                }
            }
            catch
            {
                // The per-value path persisted each capture as it went, so a later
                // failure never discarded an earlier original. Keep that guarantee
                // while still writing the file only once.
                await PersistAsync(dictionary, pending, CancellationToken.None)
                    .ConfigureAwait(false);
                throw;
            }
            if (pending.Count > 0)
                await PersistAsync(dictionary, pending, token).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }
}
