using System;
using System.Globalization;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App
{

    private static async Task RunPendingTransactionRecoveryAsyncPhase(System.Threading.CancellationToken token)
    {
        await Task.Delay(3500, token).ConfigureAwait(false);
        try
        {
            int recovered = await WriteAheadTransactionService.RecoverPendingAsync(token)
                .ConfigureAwait(false);
            if (recovered > 0)
                LogService.Info("transaction",
                    $"WRITE_AHEAD_STARTUP_RECOVERY_OK recovered={recovered}");
        }
        finally
        {
            // RecoveryFailed and incomplete transactions are never silently
            // dismissed at the next startup. Reuse the existing transaction
            // error log; no new UI controls, notifications or Windows writes.
            if (!token.IsCancellationRequested)
            {
                try
                {
                    var attention = WriteAheadTransactionService.ReadRecoveryAttention();
                    if (attention.Total > 0)
                        LogService.Error("transaction",
                            $"WRITE_AHEAD_MANUAL_REVIEW_REQUIRED total={attention.Total} " +
                            $"pending={attention.Pending} recoveryFailed={attention.RecoveryFailed} " +
                            $"rollbackFailed={attention.RollbackFailed} failed={attention.Failed} " +
                            $"pendingRestart={attention.PendingRestart} unreadable={attention.Unreadable}");
                }
                catch (Exception ex)
                {
                    LogService.Error("transaction",
                        "Cannot inspect unresolved write-ahead transactions", ex);
                }
            }
        }
    }
}

