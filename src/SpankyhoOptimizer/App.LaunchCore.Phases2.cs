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

    private async Task<bool> TryRunShortcutOverlaySmokeAsync(string[] cli)
    {
        if (HasArg(cli, "--shortcut-overlay-smoke"))
        {
            try
            {
                using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30));
                bool managed = ShortcutAppearanceService.ManagedOverlayConfiguredForSmoke();
                string realStateBefore = ShortcutAppearanceService.ReadRealOverlayFingerprintForSmoke();
                int[] before = System.Diagnostics.Process.GetProcessesByName("explorer").Select(p => { try { return p.Id; } finally { p.Dispose(); } }).OrderBy(x => x).ToArray();

                // Release smoke must never run the production icon write, legacy HKLM/HKCU
                // migration or shell/icon-cache refresh against the live user profile.
                string isolated = await ShortcutAppearanceService.RunIsolatedPersistenceSmokeAsync();
                if (!isolated.Contains("actualUserSettingsTouched=false", StringComparison.Ordinal) ||
                    !isolated.Contains("shellRefreshSkipped=true", StringComparison.Ordinal))
                    throw new InvalidOperationException("Isolated shortcut overlay smoke did not confirm isolation.");

                await Task.Delay(350, cts.Token);
                int[] after = System.Diagnostics.Process.GetProcessesByName("explorer").Select(p => { try { return p.Id; } finally { p.Dispose(); } }).OrderBy(x => x).ToArray();
                if (managed && !before.SequenceEqual(after))
                    throw new InvalidOperationException($"Startup shortcut migration restarted Explorer. before={string.Join(',', before)} after={string.Join(',', after)}");

                string realStateAfter = ShortcutAppearanceService.ReadRealOverlayFingerprintForSmoke();
                if (!string.Equals(realStateBefore, realStateAfter, StringComparison.Ordinal))
                    throw new InvalidOperationException("Shortcut overlay smoke changed real shell state.");

                string iconProbe = Path.Combine(Path.GetTempPath(), "SpankyShortcutIconSmoke-" + Guid.NewGuid().ToString("N") + ".ico");
                try
                {
                    await File.WriteAllBytesAsync(iconProbe, ShortcutAppearanceService.BuildTransparentIconForSmoke(), cts.Token);
                    var transparent = ProbeIconAlpha(iconProbe);
                    if (transparent.Width != 32 || transparent.Height != 32 ||
                        transparent.NonTransparentPixels > 1 || transparent.MaximumAlpha > 1)
                        throw new InvalidOperationException(
                            $"Transparent shortcut ICO Windows decode failed. size={transparent.Width}x{transparent.Height} bpp={transparent.BitCount} nonTransparentPixels={transparent.NonTransparentPixels} maximumAlpha={transparent.MaximumAlpha}");

                    // Positive control: the shipped tray icon is opaque, so the same probe must
                    // report visible alpha. Without it a probe that always reads zero would pass.
                    var opaque = ProbeIconAlpha(Path.Combine(AppContext.BaseDirectory, "Assets", "App.ico"));
                    if (opaque.BitCount != 32 || opaque.NonTransparentPixels < 64 ||
                        opaque.MaximumAlpha <= transparent.MaximumAlpha)
                        throw new InvalidOperationException(
                            $"Icon alpha probe lost its positive control. bpp={opaque.BitCount} nonTransparentPixels={opaque.NonTransparentPixels} maximumAlpha={opaque.MaximumAlpha}");
                }
                finally
                {
                    try { if (File.Exists(iconProbe)) File.Delete(iconProbe); } catch { }
                }

                LogService.Info("explorer", $"SHORTCUT_OVERLAY_SMOKE_OK managed={managed} explorerStable={!managed || before.SequenceEqual(after)} realStateUnchanged=true realIconWrites=0 temporaryIconDecode=true {isolated}");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("explorer", "SHORTCUT_OVERLAY_SMOKE_FAIL", ex);
                Environment.Exit(62);
            }
            return true;
        }
        return false;
    }

    private async Task<bool> TryRunRemainingSmokeDispatchesAsync(string[] cli)
    {
        if (HasArg(cli, "--overview-gauge-hotpath-smoke") && _window is MainWindow gaugeMw)
        {
            await Task.Delay(350);
            try { await gaugeMw.RunOverviewGaugeHotpathSmokeAsync(includeNativeBenchmark: true); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("OVERVIEW_GAUGE_HOTPATH_SMOKE_FAIL", ex); Environment.Exit(86); }
            return true;
        }

        if (HasArg(cli, "--performance-smoke") && _window is MainWindow perfMw)
        {
            await Task.Delay(350);
            try { await perfMw.RunPerformanceSmokeAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("PERFORMANCE_SMOKE_FAIL", ex); Environment.Exit(50); }
            return true;
        }

        if (HasArg(cli, "--idle-cpu-smoke") && _window is MainWindow idleCpuMw)
        {
            await Task.Delay(350);
            try { await idleCpuMw.RunIdleCpuAuditAsync(); Environment.Exit(0); }
            catch (Exception ex) { LogService.Error("IDLE_CPU_SMOKE_FAIL", ex); Environment.Exit(50); }
            return true;
        }

        if (HasArg(cli, "--ai-progress-ui-smoke") && _window is MainWindow aiProgressMw)
        {
            try
            {
                await Task.Delay(350);
                await aiProgressMw.RunAiProgressUiSmokeAsync();
                LogService.Info("ai", "AI_PROGRESS_UI_SMOKE_OK");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("ai", "AI_PROGRESS_UI_SMOKE_FAIL", ex);
                Environment.Exit(61);
            }
            return true;
        }

        if (HasArg(cli, "--ai-runtime-hardening-smoke"))
        {
            try
            {
                await RunAiRuntimeHardeningSmokeCoreAsync();
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                LogService.Error("ai", "AI_RUNTIME_HARDENING_SMOKE_FAIL", ex);
                Environment.Exit(60);
            }
            return true;
        }

        if (HasArg(cli, "--ai-cache-smoke"))
        {
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                string p1 = await ZoicwareToolsService.RefreshRemoveWindowsAiAsync();
                long firstMs = sw.ElapsedMilliseconds;
                string h1 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(p1)));
                sw.Restart();
                string p2 = await ZoicwareToolsService.RefreshRemoveWindowsAiAsync();
                long secondMs = sw.ElapsedMilliseconds;
                string h2 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(p2)));
                LogService.Info($"AI_CACHE_SMOKE_OK firstMs={firstMs} secondMs={secondMs} samePath={p1 == p2} sameHash={h1 == h2} bytes={new FileInfo(p2).Length}");
                Environment.Exit(p1 == p2 && h1 == h2 ? 0 : 54);
            }
            catch (Exception ex) { LogService.Error("AI_CACHE_SMOKE_FAIL", ex); Environment.Exit(54); }
            return true;
        }
        return false;
    }
}

