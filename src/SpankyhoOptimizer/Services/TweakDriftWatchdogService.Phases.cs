using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class TweakDriftWatchdogService
{

    public static async Task<TweakDriftReport> CheckAppliedTweaksAsyncPhase(CancellationToken token, System.Collections.Generic.List<TweakDriftItem> drifted, int checkedCount, int failed, int unavailable)
    {
        token.ThrowIfCancellationRequested();
        var report = new TweakDriftReport(DateTimeOffset.UtcNow, Environment.OSVersion.Version.Build,
            checkedCount, drifted.ToArray(), failed, unavailable);
        try
        {
            Directory.CreateDirectory(LogService.Root);
            await AtomicFileService.WriteTextAsync(FileName, JsonSerializer.Serialize(report), token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) { LogService.Error("drift", "Drift report persist failed", ex); }

        if (report.Failed > 0 || report.Unavailable > 0 || report.Checked == 0)
            LogService.Info("drift",
                $"TWEAK_DRIFT_WATCHDOG_INCOMPLETE checked={report.Checked} failed={report.Failed} unavailable={report.Unavailable} drifted={report.Drifted.Length}");
        else if (IsVerifiedClean(report))
            LogService.Info("drift", $"TWEAK_DRIFT_WATCHDOG_OK checked={report.Checked} drifted=0 build={report.WindowsBuild}");
        else
            LogService.Info("drift", $"TWEAK_DRIFT_WATCHDOG_FOUND checked={report.Checked} drifted={report.Drifted.Length} ids={string.Join(",", report.Drifted.Select(x => x.Id))}");

        return report;
    }
}
