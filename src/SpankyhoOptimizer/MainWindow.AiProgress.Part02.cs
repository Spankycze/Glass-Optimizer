using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private static AiWorkerRequest BuildAiWorkerRequest(AiChoice choice, bool revert, bool excludeOptions)
    {
        const string classicPrefix = "InstallClassicApps:";
        if (choice.Key.StartsWith(classicPrefix, StringComparison.OrdinalIgnoreCase))
            return new AiWorkerRequest(string.Empty, revert, !revert, new[] { choice.Key[classicPrefix.Length..] });
        return choice.Key switch
        {
            "AllOptions" => new AiWorkerRequest(string.Empty, revert, !revert, AllOptions: true),
            "RunWinUpdateRepair" => new AiWorkerRequest(string.Empty, revert, !revert, RunWinUpdateRepair: true),
            _ => new AiWorkerRequest(choice.Key, revert, !revert, ExcludeOptions: excludeOptions)
        };
    }

    private async Task RunAiHeartbeatAsync(AiChoice choice, Stopwatch sw, TextBlock current,
        Func<TimeSpan> getOutputIdle, CancellationToken token)
    {
        bool trustedInstallerHeavy = choice.Key is "RemoveCBSPackages" or "RemoveAIFiles";
        while (true)
        {
            await Task.Delay(TimeSpan.FromSeconds(12), token);
            TimeSpan idle = getOutputIdle();
            string backend = await Task.Run(ZoicwareToolsService.GetAiBackendActivitySummary, token).ConfigureAwait(false);
            bool suspiciousSilence = idle >= TimeSpan.FromMinutes(2) && backend.Contains("žádný známý", StringComparison.OrdinalIgnoreCase);
            string phase = trustedInstallerHeavy ? "TrustedInstaller / CBS" : "RemoveWindowsAI";
            string message = suspiciousSilence
                ? $"{choice.Label} — čekám na další výstup ({idle.TotalSeconds:0}s)"
                : $"{choice.Label} — {phase} běží • poslední výstup před {idle.TotalSeconds:0}s • {sw.Elapsed.TotalSeconds:0}s";
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!token.IsCancellationRequested) current.Text = message;
            });
        }
    }

    private static async Task<ProcessResult> SimulateAiStepAsync(AiChoice choice, CancellationToken token, Action<string> output)
    {
        output("[ + ] Dry-run: " + choice.Label);
        await Task.Delay(80, token);
        output("[ + ] Ověřuji průběh UI a streaming výstupu");
        await Task.Delay(80, token);
        return new ProcessResult(0, "dry-run ok", string.Empty);
    }

    public async Task RunAiProgressUiSmokeAsync(CancellationToken token = default)
    {
        _lastAiProgressFinalSummary = null;
        await RunAiModulesProgressAsync(new[] { AiChoices[0], AiChoices[1] }, false, token, true);
        if (string.IsNullOrWhiteSpace(_lastAiProgressFinalSummary) ||
            !_lastAiProgressFinalSummary.Contains("OK 2", StringComparison.Ordinal) ||
            !_lastAiProgressFinalSummary.Contains("Nezpracováno 0", StringComparison.Ordinal))
            throw new InvalidOperationException("AI progress smoke is missing a valid final summary.");
        LogService.Info("ai", "AI_PROGRESS_FINAL_SUMMARY_SMOKE_OK " + _lastAiProgressFinalSummary);
    }
}
