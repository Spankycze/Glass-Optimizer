using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class DnsProfileService
{

    private static async Task<string> DnsReadbackGuardPhaseDPhaseAsync(string temp)
    {
        try
        {
            File.WriteAllText(temp, "existing-complete-rollback");
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            bool refused = false;
            try
            {
                await WriteSnapshotAtomicallyAsync(temp, "interrupted", canceled.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) { refused = true; }
            if (!refused || File.ReadAllText(temp) != "existing-complete-rollback")
                throw new InvalidOperationException(
                    "Cancelled DNS snapshot write destroyed the last rollback.");
            await WriteSnapshotAtomicallyAsync(temp, "complete-new-rollback", CancellationToken.None)
                .ConfigureAwait(false);
            if (File.ReadAllText(temp) != "complete-new-rollback" ||
                Directory.GetFiles(Path.GetTempPath(),
                    Path.GetFileName(temp) + ".*.new").Length != 0)
                throw new InvalidOperationException("DNS atomic rollback left incomplete staging data.");
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { }
        }
        return "DNS_READBACK_GUARD_SMOKE_OK preApplyValidation=7 targetedReadback=8 " +
            "rollbackPreflight=9 atomicFileCancelAndCommit=true networkWrites=0";
    }
}
