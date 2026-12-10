using System;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{

    private bool RunWindowsDefaultGuardSmoke(string[] cli)
    {
            try
            {
                LogService.Info("regression", WindowsDefaultGuardService.RunPolicySmoke());
                LogService.Info("regression", WindowsDefaultGuardService.RunJournalContentionSmoke());
                LogService.Info("regression", "DEFAULT_GUARD_TARGETED_SMOKE_OK liveRegistryWrites=0 nicChanges=0");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("regression", "DEFAULT_GUARD_TARGETED_SMOKE_FAIL", ex);
                Environment.Exit(157);
            }
            return true;
    }

    private async Task<bool> RunGithubIntegrationSmokeAsync(string[] cli)
    {
            try { await GithubIntegrationSmoke.RunAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("GITHUB_INTEGRATION_SMOKE_FAIL", ex); Environment.Exit(56); }
            return true;
    }

    private async Task<bool> RunRefreshGithubSourcesAsync(string[] cli)
    {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(5));
                if (HasArg(cli, "--refresh-github-sources"))
                {
                    string[] ids = cli.Where(x => x.StartsWith("--source=", StringComparison.Ordinal)).Select(x => x[9..]).ToArray();
                    if (ids.Length == 0) ids = new[] { "winutil" };
                    var statuses = await UpstreamSourceUpdateService.UpdateSourcesAsync(ids, cts.Token);
                    await System.IO.File.WriteAllTextAsync(System.IO.Path.Combine(LogService.Root, "github-refresh-result.json"),
                        System.Text.Json.JsonSerializer.Serialize(new { statuses, activeWinUtilData = WinUtilServicePolicy.ActiveCommit,
                            nativeWinUtilReview = WinUtilServicePolicy.ReviewedBehaviorCommit })).ConfigureAwait(false);
                    if (statuses.Count == 0 || statuses.Any(x => x.Error != null)) throw new InvalidOperationException("GitHub source/adapter update failed; see github-refresh-result.json");
                }
                else
                {
                    await UpstreamSourceUpdateService.ProbeUpdatesAsync(true, cts.Token);
                    await System.IO.File.WriteAllTextAsync(System.IO.Path.Combine(LogService.Root, "github-probe-result.json"),
                        System.Text.Json.JsonSerializer.Serialize(UpstreamSourceUpdateService.ReadCachedStatuses())).ConfigureAwait(false);
                }
                Environment.Exit(0);
            }
            catch (Exception ex) { LogService.Error("GITHUB_EXPLICIT_REFRESH_FAIL", ex); Environment.Exit(56); }
            return true;
    }

    private bool RunTrayGlassSmoke(string[] cli)
    {
            try
            {
                LogService.Info("release-smoke",
                    FanTrayIconService.RunHoverGlassOpacitySmoke());
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("release-smoke", "TRAY_GLASS_SMOKE_FAIL", ex);
                Environment.Exit(73);
            }
            return true;
    }

    private bool RunTrayRenderCapture(string[] cli)
    {
            try
            {
                string captureDir = System.IO.Path.Combine(AppContext.BaseDirectory,
                    "tray-render-captures");
                LogService.Info("release-smoke",
                    FanTrayIconService.RunHoverGdiResourceSmoke(captureDir) +
                    " folder=" + captureDir);
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("release-smoke", "TRAY_RENDER_CAPTURE_FAIL", ex);
                Environment.Exit(72);
            }
            return true;
    }

    private bool RunReleaseServicePolicySmoke(string[] cli)
    {
            // Pure synthetic policy checks; never invoke the stateful full
            // service smoke when only isolated release validation is wanted.
            Environment.Exit(RunReadOnlyServicePolicySmoke());
            return true;
    }

    private async Task<bool> RunReleaseServiceSmokeAsync(string[] cli)
    {
            int code = await RunReleaseServiceSmokeBundleAsync();
            Environment.Exit(code);
            return true;
    }

    private bool RunCrashloopGuardSmoke(string[] cli)
    {
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                _ = CrashLoopGuardService.BeginStartup(AppVersion);
                long firstBeginMs = sw.ElapsedMilliseconds;
                sw.Restart();
                CrashLoopGuardService.CompleteStartup(AppVersion);
                long firstCompleteMs = sw.ElapsedMilliseconds;

                sw.Restart();
                _ = CrashLoopGuardService.BeginStartup(AppVersion);
                long hotBeginMs = sw.ElapsedMilliseconds;
                sw.Restart();
                CrashLoopGuardService.CompleteStartup(AppVersion);
                long hotCompleteMs = sw.ElapsedMilliseconds;

                LogService.Info(
                    $"CRASHLOOP_GUARD_SMOKE_OK firstBeginMs={firstBeginMs} firstCompleteMs={firstCompleteMs} hotBeginMs={hotBeginMs} hotCompleteMs={hotCompleteMs}");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("CRASHLOOP_GUARD_SMOKE_FAIL", ex);
                Environment.Exit(67);
            }
            return true;
    }

    private bool RunCrashDumpSmoke(string[] cli)
    {
            string? dump = CrashDumpService.TryWrite("smoke");
            if (string.IsNullOrWhiteSpace(dump) || !File.Exists(dump) || new FileInfo(dump).Length < 4096)
            {
                LogService.Error("CRASH_DUMP_SMOKE_FAIL");
                Environment.Exit(53);
                return true;
            }
            long bytes = new FileInfo(dump).Length;
            try { File.Delete(dump); } catch { }
            // A report written from a catch block must carry the reason, not
            // only machine state; the fault here is an in-process object.
            string? faulted = CrashDumpService.TryWrite(
                "smoke-fault", new InvalidOperationException("synthetic crash reason"));
            bool faultRecorded = !string.IsNullOrWhiteSpace(faulted)
                && File.Exists(faulted)
                && File.ReadAllText(faulted).Contains("synthetic crash reason");
            try { if (faulted != null) File.Delete(faulted); } catch { }
            if (!faultRecorded)
            {
                LogService.Error("CRASH_DUMP_SMOKE_FAIL", "diagnostic report omitted the fault");
                Environment.Exit(53);
                return true;
            }
            LogService.Info($"CRASH_DUMP_SMOKE_OK bytes={bytes} faultRecorded=true");
            Environment.Exit(0);
            return true;
    }

    private async Task<bool> RunHardwareIdentitySmokeAsync(string[] cli)
    {
            try
            {
                await RunHardwareIdentitySmokePhaseAsync();
            }
            catch (Exception ex) { LogService.Error("HARDWARE_IDENTITY_SMOKE_FAIL", ex); Environment.Exit(65); }
            return true;
    }
}

