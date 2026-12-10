using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsDefaultGuardService
{

    private static void RepairGreenEthernetMonitorPhase(HashSet<string> approved, bool machineOnly, CancellationToken token)
    {
    if (!machineOnly && approved.Contains("green-ethernet"))
    {
        // Monitoring only. Mutating an active NIC can sever the user's
        // remote connection even with -NoRestart; never do it on a timer.
        try
        {
            string? state = NativeNicTuningService.ReadRealtekGreenEthernetStatus(token);
            token.ThrowIfCancellationRequested();
            if (state is "Enabled" or "Disabled")
            {
                bool enabled = state == "Enabled";
                bool stateChanged;
                lock (Sync)
                {
                    stateChanged = ShouldReportGreenChange(_lastGreenEthernetEnabled, enabled);
                    _lastGreenEthernetEnabled = enabled;
                }
                if (stateChanged)
                    LogService.Info("default-guard", enabled
                        ? "Green Ethernet enabled; explicit local apply needed"
                        : "Green Ethernet confirmed disabled");
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) { LogService.Info("default-guard", "NIC monitor skipped: " + ex.GetType().Name); }
        }
    }

    private static int RepairSingleRulePhase(Rule rule, HashSet<string> approved, bool machineOnly, bool hasAdministratorRights, bool explicitUserAction, RepairInvocation invocation, CancellationToken token)
    {
        var (gateHandled, gateResult, tokenKey, automatic) = RepairSingleRuleGatePhase(rule, approved, machineOnly, hasAdministratorRights, explicitUserAction, invocation, token);
        if (gateHandled) return gateResult;
        return RepairSingleRuleApplyPhase(rule, approved, machineOnly, explicitUserAction, token, tokenKey, automatic);
    }
}

