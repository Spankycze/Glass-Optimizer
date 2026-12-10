using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AdaptivePowerRuntimeService
{

    private static async Task RestoreAllAiSettingsCoreAsyncPhase(CancellationToken token)
    {
            var rows = await LoadAiPowerAsync(token).ConfigureAwait(false);
            var changedSchemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in rows.Where(x => x.Value.Managed).ToArray())
            {
                token.ThrowIfCancellationRequested();
                var row = pair.Value;
                if (!TryReadAcSetting(row.Guid, row.Setting, out int current))
                {
                    // Není čtena za běhu: jen rozliší, proč selhalo, aby řádek
                    // nezůstal držený bez stopy. Chování se mění jen o zápis do
                    // stávajícího kanálu, continue zůstává stejné.
                    bool addressable = Guid.TryParse(row.Guid, out _) &&
                        Guid.TryParse(row.Setting, out _);
                    LogService.Error("power", (addressable
                        ? "AI_POWER_RESTORE_ROW_UNREADABLE key="
                        : "AI_POWER_RESTORE_ROW_UNPARSEABLE key=") + pair.Key +
                        " ponecháno v režimu AI", null);
                    continue;
                }
                if (current == row.Original)
                    rows[pair.Key] = row with { Managed = false };
                else if (current != row.Applied)
                {
                    rows[pair.Key] = row with { Managed = false, Suppressed = true };
                    LogService.Error("power", "AI_POWER_MANUAL_OVERRIDE suppressed " + pair.Key, null);
                }
                else
                {
                    await SetVerifiedPowerAsync(row.Guid, row.Setting, row.Original, token).ConfigureAwait(false);
                    rows[pair.Key] = row with { Managed = false };
                    changedSchemes.Add(row.Guid);
                }
                await SaveAiPowerAsync(rows, CancellationToken.None).ConfigureAwait(false);
            }
            // Refresh only the already-active Spanky scheme; never activate an old/inactive scheme.
            if (TryGetActiveSpankyScheme(out var active) && active != null && changedSchemes.Contains(active))
            {
                // The refresh re-applies the scheme that is already active, so the
                // read-back is the same PowerGetActiveScheme the snapshot uses and no
                // process is needed to prove it.
                bool reapplied = TryActivateSchemeNative(active) &&
                    Guid.TryParse(active, out Guid activeGuid) &&
                    RustNativeCore.TryGetActivePowerScheme(out Guid confirmed) &&
                    confirmed == activeGuid;
                if (!reapplied)
                {
                    var refresh = await PrivilegedProcessRunner.RunAsync("powercfg.exe", "/setactive " + active,
                        TimeSpan.FromSeconds(8), token).ConfigureAwait(false);
                    if (!refresh.Success) throw new InvalidOperationException("AI power restore refresh failed");
                }
            }
    }
}

