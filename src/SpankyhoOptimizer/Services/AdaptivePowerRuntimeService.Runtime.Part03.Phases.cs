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

    private static async Task<bool> MutateAiSettingAsyncPhase(string guid, string setting, int value, CancellationToken token, int current, System.Collections.Generic.Dictionary<string, AiPowerOwnership> rows, string key, AiPowerOwnership previous)
    {
            try
            {
                await SetVerifiedPowerAsync(guid, setting, value, token).ConfigureAwait(false);
                return true;
            }
            catch (Exception failure)
            {
                using var rollback = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                string? rollbackError = null;
                string? journalError = null;
                try
                {
                    await SetVerifiedPowerAsync(guid, setting, current, rollback.Token).ConfigureAwait(false);
                }
                catch (Exception compensation)
                {
                    rollbackError = compensation.Message;
                }
                // Deník se musí vrátit i když se nepodařilo vrátit živou hodnotu.
                // Jinak řádek zůstává Managed s Applied, které nikdy nesedělo, a
                // příští obnova z toho odvodí ruku uživatele a AI vypne.
                try
                {
                    if (previous == null) rows.Remove(key); else rows[key] = previous;
                    await SaveAiPowerAsync(rows, rollback.Token).ConfigureAwait(false);
                }
                catch (Exception journal)
                {
                    journalError = journal.Message;
                }
                LogService.Error("power",
                    $"AI_POWER_MUTATE_FAILED key={key} value={value} puvodni={current} " +
                    (rollbackError == null ? "navrat=hodnota " : $"navrat=selhal: {rollbackError}; ") +
                    (journalError == null ? "denik=vrcen" : $"denik=nezvrcen: {journalError}"),
                    failure);
                if (rollbackError != null || journalError != null)
                {
                    throw new InvalidOperationException(
                        $"AI zápis {setting} selhal: {failure.Message}; " +
                        (rollbackError != null ? $"návrat hodnoty selhal: {rollbackError}; " : string.Empty) +
                        (journalError != null ? $"návrat deníku selhal: {journalError}" : string.Empty),
                        failure);
                }
                throw;
            }
    }
}
