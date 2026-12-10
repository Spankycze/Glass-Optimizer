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

    private static void FanLoopTargetPhasePhase(FanAgentLoopState state, DateTime applyCheckUtc, bool shouldApplyAuto65)
    {
        if (!RustNativeCore.TryFanProfileShouldApplyRpm(
                state.LastAppliedRpm[0],
                state.TargetModeRpm,
                state.LastApplyUtc[0],
                applyCheckUtc,
                TimeSpan.FromSeconds(20),
                out shouldApplyAuto65))
        {
            bool materiallyChanged =
                state.LastAppliedRpm[0] < 0 ||
                Math.Abs(state.TargetModeRpm - state.LastAppliedRpm[0]) >= 75;
            bool stale =
                FanWatchdogLoopPolicy.IsPeriodicWorkDue(
                    state.LastApplyUtc[0], applyCheckUtc, TimeSpan.FromSeconds(20));
            shouldApplyAuto65 = materiallyChanged || stale;
        }

        if (shouldApplyAuto65)
        {
            try
            {
                state.FanWriteAttempts++;
                state.FanWriteChannels += 4;
                LianLiSlInfinityService.SetAllFanRpm(state.TargetModeRpm);
                for (int channel = 0; channel < 4; channel++)
                {
                    state.LastAppliedRpm[channel] = state.TargetModeRpm;
                    state.LastApplyUtc[channel] = DateTime.UtcNow;
                }
            }
            catch (Exception ex)
            {
                state.TrayState = FanTrayState.Error;
                LogService.Error("lianli", "CPU target temperature fan control failed", ex);
            }
        }
    }
}
