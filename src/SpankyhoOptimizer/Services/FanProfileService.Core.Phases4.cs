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

    private static async Task FanLoopPostPhaseAsync(FanAgentLoopState state)
    {
        var tooltipRpms = await FanLoopPowerTickPhaseAsync(state);
        await FanLoopHealthPhaseAsync(state, tooltipRpms);
    }
}

