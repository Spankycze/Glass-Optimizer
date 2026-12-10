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
    private static async Task RunAgentCoreAsync(bool aiOnly, CancellationToken token)
    {
        if (!aiOnly && !LianLiSlInfinityService.Detect().Present)
        {
            await RunAiAgentAsync(token).ConfigureAwait(false);
            return;
        }

        using var mutex = new Mutex(false, aiOnly ? AiAgentMutexName : AgentMutexName);
        bool owns;
        try { owns = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { owns = true; }
        if (!owns) return;

        var state = new FanAgentLoopState { AiOnly = aiOnly, Token = token };
        try
        {
            await FanAgentInitializeAsync(state);
            await using var aiMaintenanceLane = state.AiMaintenanceLane;
            await using var healthStatusPublisher = state.HealthPublisher;
            while (!token.IsCancellationRequested)
            {
                if (await FanLoopHeadPhaseAsync(state)) break;
                FanLoopSensePhase(state);
                FanLoopTempPhase(state);
                FanLoopControlPhase(state);
                await FanLoopPostPhaseAsync(state);
            }
        }
        finally
        {
            state.Tray?.Dispose();
            CpuTemperatureService.Dispose();
            try { mutex.ReleaseMutex(); } catch { }
            if (!state.AiOnly)
            {
                try { File.Delete(HeartbeatPath); } catch { }
                try { File.Delete(AgentHealthPath); } catch { }
            }

            if (state.RestartRequested && !state.AiOnly)
            {
                await Task.Delay(350, CancellationToken.None).ConfigureAwait(false);
                StartAgentIfNeeded();
            }
        }
    }
}
