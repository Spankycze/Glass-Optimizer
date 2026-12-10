using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class PowerPlanGuardService
{

    public static async Task<PowerPlanGuardStatus> ReadStatusAsyncPhase(CancellationToken token, long minimumStatusRecordOffset, string? configuredGuid, string normalizedExpected, bool logonOk, bool bootOk)
    {
        string last = "Guard zatím nemá uložený výsledek.";
        bool completeStatusRecord = false;
        try
        {
            if (File.Exists(GuardStatusPath))
            {
                await using var stream = new FileStream(
                    GuardStatusPath, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, 4096,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                var status = await ReadGuardStatusTailAsync(
                    stream, token, minimumStatusRecordOffset).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(status.Line))
                    last = status.Line;
                completeStatusRecord = status.Complete;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogService.Error("power", "Power plan guard status read failed", ex);
        }

        bool lastOk = IsSuccessfulGuardStatusLine(
            last, completeStatusRecord, normalizedExpected);
        return new PowerPlanGuardStatus(configuredGuid, logonOk, bootOk, last, lastOk);
    }
}
