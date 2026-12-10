using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private async Task ShowUpstreamSourcesAsync(CancellationToken token, bool force)
    {
        try
        {
        var progressResult = await RunCancellableWithProgressAsync(
            "Source Auto-Updater",
            force ? "Kontroluji GitHub zdroje…" : "Načítám stav zdrojů…",
            async progressToken =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, progressToken);
                var data = await UpstreamSourceUpdateService.CheckAllAsync(force, linked.Token);
                return data.Select(x => x.Error == null ? string.Empty : $"{x.Name}: {x.Error}").Where(x => x.Length > 0).ToArray();
            },
            result => result.Length == 0,
            result => result.Length == 0 ? string.Empty : string.Join(" • ", result.Take(2)));
        if (!progressResult.Completed)
        {
            LogService.Info("upstream", "Source Auto-Updater cancelled by user/navigation.");
            return;
        }
        var statuses = progressResult.Result;
        await ShowUpstreamSourcesBuildPhaseAsync(statuses);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            LogService.Info("upstream", "Source Auto-Updater cancelled by navigation.");
        }
    }

    private async Task CheckUpstreamUpdatesOnStartupAsync()
    {
        if (_windowLifetimeCts.IsCancellationRequested) return;
        if (Interlocked.Exchange(ref _startupUpstreamCheckStarted, 1) != 0) return;
        _upstreamUpdateCts?.Cancel();
        _upstreamUpdateCts?.Dispose();
        _upstreamUpdateCts = CancellationTokenSource.CreateLinkedTokenSource(_windowLifetimeCts.Token);
        CancellationToken token = _upstreamUpdateCts.Token;

        try
        {
            // Isolated smoke/benchmark runs must remain network-quiescent, otherwise the GitHub
            // sockets/HTTP handles would contaminate retention and leak measurements.
            if (Environment.GetCommandLineArgs().Any(x =>
                x.Contains("smoke", StringComparison.OrdinalIgnoreCase) ||
                x.Contains("perf-run", StringComparison.OrdinalIgnoreCase)))
                return;

            // Keep GitHub network I/O away from first paint and the initial Overview warm path.
            await Task.Delay(TimeSpan.FromSeconds(8), token);
            if (!UpstreamSourceUpdateService.AutoCheckEnabled) return;

            var updates = await UpstreamSourceUpdateService.ProbeUpdatesAsync(force: false, token);
            if (updates.Count == 0)
            {
                LogService.Info("upstream", "STARTUP_GITHUB_UPDATE_CHECK_OK updates=0 popup=false");
                return;
            }

            string names = string.Join(", ", updates.Select(x => x.Name));
            Action<string> liveStatus = _ => { };
            var progress = await RunCancellableWithProgressAsync(
                "Aktualizace GitHub komponent",
                $"Nalezeno {updates.Count} aktualizací • {names}",
                async progressToken =>
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, progressToken);
                    return await UpstreamSourceUpdateService.UpdateSourcesAsync(
                        updates.Select(x => x.Id),
                        linked.Token,
                        (index, total, name) => liveStatus($"{index}/{total} • Stahuji {name}…"));
                },
                result => result.All(x => x.Error == null),
                result =>
                {
                    var errors = result.Where(x => x.Error != null).Select(x => $"{x.Name}: {x.Error}").Take(2);
                    return string.Join(" • ", errors);
                },
                liveStatusBinder: setter => liveStatus = setter);

            if (!progress.Completed) return;

            int failed = progress.Result.Count(x => x.Error != null);
            LogService.Info("upstream",
                $"STARTUP_GITHUB_UPDATE_APPLY_OK requested={updates.Count} updated={progress.Result.Count - failed} failed={failed} popup=true");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            LogService.Error("upstream", "Startup GitHub update check failed", ex);
        }
    }
}
