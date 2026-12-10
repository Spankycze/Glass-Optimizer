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

    private static async Task HandleTrayActionAsyncPhase(FanTrayAction action, CancellationToken token, FanProfile current, int rpm)
    {
        if (rpm > 0)
        {
            Save(current with
            {
                TargetRpm = rpm,
                CpuTempTargetEnabled = false,
                AutoCurveEnabled = false,
                ChannelCurveEnabled = new[] { false, false, false, false },
                MotherboardPwm = false
            });
            LianLiSlInfinityService.SetAllFanRpm(rpm);
            return;
        }

        if (action == FanTrayAction.OpenFans)
        {
            string exe = ResolveMainAppPath();
            if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
            {
                _ = ProcessRunner.StartDetached(
                    exe,
                    useShellExecute: true);
            }
        }

        await Task.CompletedTask;
        token.ThrowIfCancellationRequested();
    }
}
