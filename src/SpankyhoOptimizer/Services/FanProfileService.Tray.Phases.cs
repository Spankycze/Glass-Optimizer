using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class FanProfileService
{

    public static async Task ApplySavedProfileAsyncPhase(CancellationToken token, FanProfile profile)
    {
        for (int attempt = 0; attempt < 12; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var controller = LianLiSlInfinityService.Detect();
                if (!controller.Present)
                {
                    await Task.Delay(2500, token).ConfigureAwait(false);
                    continue;
                }

                if (profile.MotherboardPwm)
                {
                    LianLiSlInfinityService.SetAllMotherboardPwm();
                }
                else if (profile.CpuTempTargetEnabled)
                {
                    var temp = HardwareTelemetryBridgeService.ReadBestTemperature();
                    int rpm = temp.Celsius is double c
                        ? CalculateTargetTemperatureRpm(Math.Clamp(profile.TargetRpm, 700, LianLiSlInfinityService.MaximumRpm), c, profile.CpuTempTargetC)
                        : Math.Clamp(profile.TargetRpm, 700, LianLiSlInfinityService.MaximumRpm);
                    LianLiSlInfinityService.SetAllFanRpm(rpm);
                }
                else
                {
                    var temp = HardwareTelemetryBridgeService.ReadBestTemperature();
                    bool anyPerChannelCurve = Array.IndexOf(profile.ChannelCurveEnabled, true) >= 0;

                    if (!profile.AutoCurveEnabled && !anyPerChannelCurve)
                    {
                        LianLiSlInfinityService.SetAllFanRpm(profile.TargetRpm);
                    }
                    else
                    {
                        for (int channel = 0; channel < 4; channel++)
                        {
                            int rpm = profile.ChannelCurveEnabled[channel] && temp.Celsius is double c1
                                ? CalculateChannelCurveRpm(profile, channel, c1)
                                : profile.AutoCurveEnabled && temp.Celsius is double c2
                                    ? CalculateCurveRpm(profile, c2)
                                    : profile.TargetRpm;

                            LianLiSlInfinityService.SetFanRpm(channel, rpm, profile.ChannelMaxRpms[channel]);
                        }
                    }
                }

                if (profile.ArgbSync)
                {
                    LianLiSlInfinityService.SetArgbSync(true);
                }
                else if (TryParseHex(profile.HexColor, out byte r, out byte g, out byte b))
                {
                    LianLiSlInfinityService.SetAllEffect(
                        profile.EffectMode,
                        profile.EffectSpeed,
                        profile.EffectDirection,
                        r, g, b,
                        profile.BrightnessPercent);
                }
                return;
            }
            catch (Exception ex)
            {
                LogService.Error("lianli", $"Fan agent apply attempt {attempt + 1} failed", ex);
                if (attempt >= 11) return;
                await Task.Delay(2500, token).ConfigureAwait(false);
            }
        }
    }
}
