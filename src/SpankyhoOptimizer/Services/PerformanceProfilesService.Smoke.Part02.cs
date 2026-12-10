using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class PerformanceProfilesService
{
    private static async Task<string?> TryRemoveProbeSchemeAndVerifyAsync(
        Guid temp, Guid[] schemesBefore, Guid activeBefore)
    {
        try
        {
            bool removed = RustNativeCore.TryDeletePowerScheme(temp, out int deleteCode) && deleteCode == 0;
            Guid[] schemesAfter = await ListPowerSchemeGuidsAsync().ConfigureAwait(false);
            bool activeUnchanged = RustNativeCore.TryGetActivePowerScheme(out Guid activeAfter)
                && activeAfter == activeBefore;
            return !removed || !activeUnchanged ||
                !schemesBefore.Order().SequenceEqual(schemesAfter.Order())
                ? $"Úklid ověřovacího schéma neprošel removed={removed} active={activeUnchanged} " +
                  $"before={schemesBefore.Length} after={schemesAfter.Length} code=0x{deleteCode:X8}"
                : null;
        }
        catch (Exception ex)
        {
            return "Úklid ověřovacího schéma selhal: " + ex.Message;
        }
    }

    private static bool TryReadPlanAcValueNative(
        Guid scheme,
        string subgroup,
        string setting,
        IReadOnlyDictionary<string, string> aliases,
        out int value)
    {
        value = -1;
        if (!TryResolvePowerGuid(subgroup, aliases, out Guid sub)) return false;
        if (!TryResolvePowerGuid(setting, aliases, out Guid set)) return false;
        if (!RustNativeCore.TryReadAcPowerValueIndex(scheme, sub, set, out uint read) ||
            read > int.MaxValue)
        {
            // 0xffffffff je platný uint, ale jako záporné číslo by se uložilo do
            // rollbacku a powercfg by takovou hodnotu odmítl.
            return false;
        }
        value = (int)read;
        return true;
    }

    private static async Task<Guid[]> ListPowerSchemeGuidsAsync()
    {
        // One PowerEnumerate pass returns the same scheme set the tool prints, so
        // the twice-per-apply inventory no longer needs a process. The refusal of
        // an older native core keeps the verified tool path.
        IReadOnlyList<(Guid Guid, bool Active, string Name)>? native =
            RustNativeCore.TryGetPowerSchemeSnapshot();
        if (native != null)
        {
            Guid[] ids = new Guid[native.Count];
            for (int i = 0; i < native.Count; i++) ids[i] = native[i].Guid;
            return ids;
        }

        return await ListPowerSchemeGuidsWithToolAsync().ConfigureAwait(false);
    }

    /// Tool-only inventory, kept for an older native core and as the A/B baseline
    /// of the native scheme list in <see cref="RunNativeMutationSmokeAsync"/>.
    private static async Task<Guid[]> ListPowerSchemeGuidsWithToolAsync()
    {
        var list = await ProcessRunner.RunAsync(
            "powercfg.exe", "/list", TimeSpan.FromSeconds(15), CancellationToken.None).ConfigureAwait(false);
        if (!list.Success) throw new InvalidOperationException("powercfg /list selhal.");

        var ids = new List<Guid>();
        foreach (string line in (list.StdOut + "\n" + list.StdErr)
            .Split(LineSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (TryParsePowerSchemeInventoryRow(line, out Guid scheme, out _)) ids.Add(scheme);
        }
        if (ids.Count == 0) throw new InvalidOperationException("powercfg /list nevrátil žádný power plán.");
        return ids.ToArray();
    }

    /// Registers one never-firing task, compares the native probe with the COM
    /// runtime state and deletes it again, so the scheduler ends with the same
    /// set of tasks it started with.
    private static async Task RunTaskMutationSmokeAsync()
    {
        var (TaskName, xml, sid, registerCode) = RunTaskMutationRegisterPhase();
        var (probeFailure, toggleEvidence, principalEvidence) = await RunTaskMutationProbePhaseAsync(TaskName, xml, sid);
        string? cleanupError = null;
        if (!RustNativeCore.TryDeleteTask(TaskName, out int deleteCode) || deleteCode != 0)
            cleanupError = $"DeleteTask vrátil 0x{deleteCode:X8}.";
        else if (TaskSchedulerComService.TryGetTaskXml(TaskName) is not null)
            cleanupError = "Ověřovací úloha po odstranění stále existuje.";
        if (probeFailure is not null) throw probeFailure;
        if (cleanupError is not null) throw new InvalidOperationException(cleanupError);

        LogService.Info("tasks",
            $"NATIVE_TASK_MUTATION_SMOKE register=0x{registerCode:X8} parity=com read-back=ok {principalEvidence} {toggleEvidence} deleted=ok");
    }
}
