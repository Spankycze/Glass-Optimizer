using System;
using System.Globalization;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private bool TryRunCursorApplySmoke(string[] cli)
    {
        string? cursorApplySmokeArg = cli.FirstOrDefault(x => x.Equals("--community-cursor-apply-smoke", StringComparison.OrdinalIgnoreCase) ||
            x.StartsWith("--community-cursor-apply-smoke=", StringComparison.OrdinalIgnoreCase));
        if (cursorApplySmokeArg != null)
        {
            try
            {
                string? requestedId = cursorApplySmokeArg.Contains('=') ? cursorApplySmokeArg.Split('=', 2)[1] : null;
                string? activeId = requestedId ?? CursorCommunityPackService.CurrentCommunityPackId;
                CommunityCursorPack? pack = CursorCommunityPackService.LoadBundledPacks()
                    .FirstOrDefault(p => string.Equals(p.Id, activeId, StringComparison.OrdinalIgnoreCase));
                if (pack == null) throw new InvalidOperationException("Active cursor pack is not available.");
                CursorCommunityPackService.Apply(pack);
                LogService.Info("cursor", "CURSOR_APPLY_SMOKE_OK id=" + pack.Id);
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("cursor", "CURSOR_APPLY_SMOKE_FAIL", ex);
                Environment.Exit(114);
            }
            return true;
        }
        return false;
    }

    private async Task<bool> TryApplyMtuVerifiedAsync(string[] cli)
    {
        string? mtuApplyArg = cli.FirstOrDefault(x => x.StartsWith("--mtu-apply-verified=", StringComparison.OrdinalIgnoreCase));
        if (mtuApplyArg != null)
        {
            try
            {
                if (!int.TryParse(
                        mtuApplyArg["--mtu-apply-verified=".Length..],
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out int verifiedMtu))
                    throw new InvalidOperationException("Neplatná MTU hodnota.");
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
                var applied = await MtuOptimizerService.ApplyAsync(verifiedMtu, applyIpv6: false, cts.Token);
                LogService.Info($"MTU_APPLY_VERIFIED_SMOKE_OK adapter={applied.Name} ipv4={applied.Ipv4Mtu} ipv6={applied.Ipv6Mtu}");
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("MTU_APPLY_VERIFIED_SMOKE_FAIL", ex); Environment.Exit(44); }
            return true;
        }
        return false;
    }

    private async Task<bool> TryRunSectionSoakAsync(string[] cli)
    {
        string? sectionSoak = Array.Find(cli, x => x.StartsWith("--section-soak=", StringComparison.OrdinalIgnoreCase));
        if (sectionSoak != null && _window is MainWindow sectionSoakMw)
        {
            string section = sectionSoak.Substring("--section-soak=".Length);
            await Task.Delay(500);
            try { await sectionSoakMw.RunSingleSectionSoakAuditAsync(section); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("SECTION_SOAK_FAIL " + section, ex); Environment.Exit(53); }
            return true;
        }
        return false;
    }

    private async Task<bool> TryRunPerfTraceSmokeAsync(string[] cli)
    {
        string? perfTraceArg = cli.FirstOrDefault(x =>
            x.StartsWith("--elevated-perf-trace-smoke-b64=", StringComparison.OrdinalIgnoreCase));
        if ((HasArg(cli, "--elevated-perf-trace-smoke") || perfTraceArg != null) && _window is MainWindow traceMw)
        {
            try
            {
                string outputDir = Path.Combine(Path.GetTempPath(), "SpankyOptimizerPerfTrace");
                if (perfTraceArg != null)
                {
                    string encoded = perfTraceArg["--elevated-perf-trace-smoke-b64=".Length..];
                    outputDir = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
                }
                else
                {
                    outputDir = Environment.GetEnvironmentVariable("SPANKY_PERF_TRACE_DIR") ?? outputDir;
                }
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(40));
                var session = await PerformanceTraceService.StartAsync(outputDir, cts.Token);
                await Task.Delay(500, cts.Token);
                await traceMw.RunTraceWorkloadAsync();
                string result = await PerformanceTraceService.StopAsync(session, cts.Token);
                await File.WriteAllTextAsync(Path.Combine(outputDir, "trace.complete"), result, cts.Token);
                LogService.Info("performance", result);
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("PERF_TRACE_SMOKE_FAIL", ex); Environment.Exit(50); }
            return true;
        }
        return false;
    }
}

