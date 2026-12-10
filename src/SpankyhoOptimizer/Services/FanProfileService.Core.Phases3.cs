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

    private static void FanLoopControlPhase(FanAgentLoopState state)
    {
        if (state.TempValid)
        {
            state.FilteredTemp = state.NextFilteredTemp;
            state.PreviousFilteredTemp = state.FilteredTemp;
            if (state.Profile.CpuTempTargetEnabled)
            {
                FanLoopTargetPhase(state);
                FanLoopReadbackPhase(state);
            }
            else
            {
                FanLoopCurvePhase(state);
            }
        }
        else
        {
            state.TrayState = state.TrayState == FanTrayState.Error ? state.TrayState : FanTrayState.Warning;
        }
    }

}
