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


    private static int RepairScopedOnce(HashSet<string> approved,
        RepairInvocation invocation, CancellationToken token)
    {
        var policy = InvocationPolicy(invocation);
        bool machineOnly = policy.MachineOnly;
        bool explicitUserAction = !policy.Automatic;
        if (!OperatingSystem.IsWindows() || approved.Count == 0) return 0;
        int applied = 0;
        bool hasAdministratorRights = CanRepairMachineRegistry();
        if (machineOnly && !hasAdministratorRights)
            throw new UnauthorizedAccessException("Správcovské oprávnění chybí.");
        RepairGreenEthernetMonitorPhase(approved, machineOnly, token);
        foreach (var rule in Rules)
        {
            applied += RepairSingleRulePhase(rule, approved, machineOnly, hasAdministratorRights, explicitUserAction, invocation, token);
        }
        return applied;
    }


    private static void SaveRollback(BackupRecord record, CancellationToken token = default) =>
        AppendJournalLine(JournalFile, JsonSerializer.Serialize(record), token);

}
