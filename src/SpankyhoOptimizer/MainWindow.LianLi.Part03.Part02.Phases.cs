using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SpankyhoOptimizer.Services;
using Windows.UI;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task<bool> RunFanTelemetryIterationPhaseAsync(CancellationToken token, int generation)
    {
            FanAgentHealth? health = await Task.Run(FanProfileService.ReadHealthStatus, token).ConfigureAwait(false);
            bool healthFresh = health != null && DateTime.UtcNow - health.UpdatedUtc <= TimeSpan.FromSeconds(10);

            CpuTemperatureService.CpuTemperatureSample? fallbackSample = null;
            int[]? fallbackRpms = null;

            if (!healthFresh)
            {
                fallbackSample = await Task.Run(HardwareTelemetryBridgeService.ReadBestTemperature, token).ConfigureAwait(false);
                try { fallbackRpms = await Task.Run(LianLiSlInfinityService.ReadFanRpms, token).ConfigureAwait(false); }
                catch { }
            }

            if (token.IsCancellationRequested) return false;

            DispatcherQueue.TryEnqueue(() =>
            {
                if (generation != _navigationGeneration || _section != "lianli" || _lianLiCpuTempText == null) return;

                double? tempC = healthFresh ? health!.CpuTempC : fallbackSample?.Celsius;
                int[]? rpms = healthFresh ? health!.Rpms : fallbackRpms;

                _lianLiCpuTempText.Text = tempC.HasValue ? $"{tempC.Value:0.0} °C" : "N/A";
                _lianLiCpuTempText.Foreground = tempC.HasValue ? TextPrimaryBrush() : WarningBrush();

                if (_lianLiCpuSensorText != null)
                {
                    _lianLiCpuSensorText.Text = healthFresh
                        ? "Fan Agent telemetry"
                        : fallbackSample?.Celsius.HasValue == true
                            ? fallbackSample.Sensor
                            : "CPU senzor nedostupný";
                }

                if (rpms != null)
                {
                    for (int i = 0; i < Math.Min(4, rpms.Length); i++)
                    {
                        if (_lianLiRpmTexts[i] != null)
                        {
                            _lianLiRpmTexts[i]!.Text = rpms[i] > 0 ? $"{rpms[i]} RPM" : "0 RPM";
                            _lianLiRpmTexts[i]!.Foreground = rpms[i] > 0 ? TextPrimaryBrush() : TextSecondaryBrush();
                        }
                    }
                }

                if (_lianLiAgentStatusText != null)
                {
                    if (healthFresh)
                    {
                        string mode = health!.GameActive
                            ? "DIABLO PERFORMANCE"
                            : health.Auto65
                                ? "AUTO65"
                                : health.PowerMode;
                        string hid = health.HidOk ? "HID OK" : "HID problém";
                        string idle = health.RealIdle ? "IDLE" : $"load {health.LoadPercent:0}%";
                        string packagePower = health.PackagePowerW is double watts ? $"{watts:0} W" : "— W";
                        string ai = health.AiEnabled
                            ? $"AI {health.AiMode} • conf {health.AiConfidence:0}% • 10s {health.AiPredictedTemp10s:0.0}°C • anomaly {health.AiAnomalyScore:0}"
                            : "AI OFF";
                        _lianLiAgentStatusText.Text =
                            $"Fan Agent {health.Version} • PID {health.ProcessId} • {mode} • {idle} • {packagePower} • {ai} • {hid}";
                        _lianLiAgentStatusText.Foreground = health.Healthy ? SuccessBrush() : WarningBrush();
                    }
                    else
                    {
                        _lianLiAgentStatusText.Text = "Fan Agent: stav je zastaralý • používám přímý fallback";
                        _lianLiAgentStatusText.Foreground = WarningBrush();
                    }
                }
            });

            await Task.Delay(2000, token).ConfigureAwait(false);
        return true;
    }
}

