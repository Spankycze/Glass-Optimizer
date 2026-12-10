using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakMaintenanceService
{

    public static async Task<EventLogCleanupReport> ClearEventLogsAsyncPhase(CancellationToken token, string[] channels, int cleared, int failed)
    {
        foreach (string channel in channels)
        {
            token.ThrowIfCancellationRequested();
            // EvtClearLog blocks in the log service, so it runs off the calling
            // thread exactly as the child process did.
            (bool Answered, int Code) answer = await Task.Run(() =>
            {
                bool answered = RustNativeCore.TryClearEventLogChannel(channel, out int code);
                return (answered, code);
            }, token).ConfigureAwait(false);
            if (answer.Answered)
            {
                if (answer.Code == 0) cleared++;
                else failed++;
                continue;
            }

            var result = await ProcessRunner.RunAsync("wevtutil.exe", $"cl \"{channel}\"", TimeSpan.FromSeconds(20), token)
                .ConfigureAwait(false);
            if (result.Success) cleared++;
            else failed++;
        }
        return new EventLogCleanupReport(channels.Length, cleared, failed);
    }
}
