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

    /// Proves the native power, DNS and task mutation calls against the live
    /// system and leaves it exactly as found. Values are written only on a scheme
    /// and a task this smoke created itself, both deleted afterwards; the active
    /// plan is never activated, so no live power setting changes.
    internal static async Task RunNativeMutationSmokeAsync()
    {
        if (!RustNativeCore.IsAvailable)
            throw new InvalidOperationException("Nativní jádro není dostupné.");

        var aliases = await ReadPowerAliasesAsync(CancellationToken.None).ConfigureAwait(false);
        if (!RustNativeCore.TryGetActivePowerScheme(out Guid activeBefore))
            throw new InvalidOperationException("Nelze přečíst aktivní power plán.");
        Guid[] schemesBefore = await ListPowerSchemeGuidsAsync().ConfigureAwait(false);

        if (!TryDuplicateBalancedSchemeNative(aliases, out string tempScheme))
            throw new InvalidOperationException("PowerDuplicateScheme nevytvoil ověřovací schéma.");
        Guid temp = Guid.Parse(tempScheme);

        var samples = new (string Subgroup, string Setting, int Value)[]
        {
            ("SUB_DISK", "DISKIDLE", 0),
            ("SUB_VIDEO", "VIDEOIDLE", 0),
            ("SUB_SLEEP", "STANDBYIDLE", 0),
            ("SUB_PROCESSOR", "PROCTHROTTLEMAX", 100)
        };
        Exception? probeFailure = null;
        try
        {
            foreach (var sample in samples)
            {
                if (!TryWritePlanAcValueNative(tempScheme, sample.Subgroup, sample.Setting, sample.Value, aliases))
                    throw new InvalidOperationException(
                        $"PowerWriteACValueIndex {sample.Subgroup}/{sample.Setting} selhal.");
                if (!TryReadPlanAcValueNative(temp, sample.Subgroup, sample.Setting, aliases, out int read) ||
                    read != sample.Value)
                    throw new InvalidOperationException(
                        $"Read-back {sample.Subgroup}/{sample.Setting} vrátil {read}, očekáváno {sample.Value}.");
            }

            var nativeWatch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < samples.Length; i++)
                _ = TryWritePlanAcValueNative(tempScheme, samples[i].Subgroup, samples[i].Setting, samples[i].Value, aliases);
            nativeWatch.Stop();

            var toolWatch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < samples.Length; i++)
                await RequirePowerCfgAsync(
                    $"/setacvalueindex {tempScheme} {samples[i].Subgroup} {samples[i].Setting} {samples[i].Value}",
                    CancellationToken.None).ConfigureAwait(false);
            toolWatch.Stop();
            LogService.Info("power",
                $"NATIVE_POWER_AB writes={samples.Length} nativeMs={nativeWatch.ElapsedMilliseconds} toolMs={toolWatch.ElapsedMilliseconds}");

            // The apply path reads the scheme inventory twice, so price that read
            // against the tool here and prove the two agree on the same set.
            var schemeNativeWatch = System.Diagnostics.Stopwatch.StartNew();
            Guid[] nativeSchemes = await ListPowerSchemeGuidsAsync().ConfigureAwait(false);
            schemeNativeWatch.Stop();
            var schemeToolWatch = System.Diagnostics.Stopwatch.StartNew();
            Guid[] toolSchemes = await ListPowerSchemeGuidsWithToolAsync().ConfigureAwait(false);
            schemeToolWatch.Stop();
            bool schemeParity = nativeSchemes.Order().SequenceEqual(toolSchemes.Order());
            LogService.Info("power",
                $"NATIVE_SCHEME_LIST nativeMs={schemeNativeWatch.ElapsedMilliseconds} " +
                $"toolMs={schemeToolWatch.ElapsedMilliseconds} schemes={nativeSchemes.Length} " +
                $"toolSchemes={toolSchemes.Length} parity={(schemeParity ? "ok" : "MISMATCH")}");
            if (!schemeParity)
                throw new InvalidOperationException("Native inventura schémat neodpovídá powercfg /list.");

            // The restore paths now re-apply the active scheme natively. Proving
            // that without changing the live plan means writing the GUID that is
            // already active, which is the idempotent case: the read-back has to
            // answer the same GUID and the machine stays as found.
            if (!RustNativeCore.TrySetActivePowerScheme(activeBefore) ||
                !RustNativeCore.TryGetActivePowerScheme(out Guid reapplied) ||
                reapplied != activeBefore)
                throw new InvalidOperationException("Idempotentní aktivace stejného schématu neprošla.");
            LogService.Info("power", "NATIVE_SETACTIVE reapplied=ok");

            // The apply path takes its preflight from the native inventory now, so the
            // two must name the same active scheme and the same duplicates; the tool
            // preflight is the fail-closed reference it has to match.
            var preflightNativeWatch = System.Diagnostics.Stopwatch.StartNew();
            PerformanceApplyPreflight? preflightNative = TryBuildPerformanceApplyPreflightNative();
            preflightNativeWatch.Stop();
            var preflightToolWatch = System.Diagnostics.Stopwatch.StartNew();
            var toolActive = await ProcessRunner.RunAsync(
                "powercfg.exe", "/getactivescheme", TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);
            var toolList = await ProcessRunner.RunAsync(
                "powercfg.exe", "/list", TimeSpan.FromSeconds(15), CancellationToken.None).ConfigureAwait(false);
            preflightToolWatch.Stop();
            PerformanceApplyPreflight preflightTool = BuildPerformanceApplyPreflight(
                toolActive.Success, toolActive.StdOut + toolActive.StdErr,
                toolList.Success, toolList.StdOut + "\n" + toolList.StdErr);
            bool preflightParity = preflightNative != null &&
                string.Equals(preflightNative.ActiveGuid, preflightTool.ActiveGuid, StringComparison.OrdinalIgnoreCase) &&
                preflightNative.ReusableGuids.Order()
                    .SequenceEqual(preflightTool.ReusableGuids.Order(), StringComparer.OrdinalIgnoreCase);
            LogService.Info("power",
                $"NATIVE_PREFLIGHT nativeMs={preflightNativeWatch.ElapsedMilliseconds} " +
                $"toolMs={preflightToolWatch.ElapsedMilliseconds} " +
                $"reusable={(preflightNative is null ? "unreadable" : preflightNative.ReusableGuids.Length.ToString())} " +
                $"toolReusable={preflightTool.ReusableGuids.Length} active={preflightTool.ActiveGuid} " +
                $"parity={(preflightParity ? "ok" : "MISMATCH")}");
            if (!preflightParity)
                throw new InvalidOperationException("Nativní preflight neodpovídá preflightu z powercfg.");

            // Same comparison the apply path now makes after activating a plan: the
            // native read-back has to confirm the scheme that is genuinely active.
            if (!TryEnsureAppliedPowerSchemeReadbackNative(activeBefore.ToString("D")))
                throw new InvalidOperationException("Nativní read-back aktivního schématu nebyl dostupný.");
            LogService.Info("power", "NATIVE_READBACK active=ok");

            if (!RustNativeCore.TryFlushDnsCache(out int dnsCode) || dnsCode != 0)
                throw new InvalidOperationException($"DnsFlushResolverCache vrátil {dnsCode}.");
        }
        catch (Exception ex) { probeFailure = ex; }

        // Cleanup runs before any reported failure so a half-finished probe can
        // never leave the temporary scheme behind, and the first failure stays
        // authoritative instead of being replaced from a finally block.
        string? cleanupError = await TryRemoveProbeSchemeAndVerifyAsync(
            temp, schemesBefore, activeBefore).ConfigureAwait(false);
        if (probeFailure is not null) throw probeFailure;
        if (cleanupError is not null) throw new InvalidOperationException(cleanupError);

        await RunTaskMutationSmokeAsync().ConfigureAwait(false);
        LogService.Info("power", "NATIVE_MUTATION_SMOKE_OK scheme=temporary-deleted dns=flushed task=registered-deleted");
    }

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
        const string TaskName = "SpankyhoOptimizer-NativeMutationSmoke";
        // RegisterTask rejects a ServiceAccount principal from a non-SYSTEM
        // author, so the probe uses the same InteractiveToken shape the fan
        // agent task ships with. The 2099 trigger never fires.
        string sid = System.Net.WebUtility.HtmlEncode(
            System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value ?? string.Empty);
        string xml =
            $$"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Spankyho Optimizer native mutation smoke</Description></RegistrationInfo>
              <Triggers><CalendarTrigger><StartBoundary>2099-01-01T00:00:00</StartBoundary><Enabled>true</Enabled><ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay></CalendarTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{{sid}}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><AllowHardTerminate>true</AllowHardTerminate><StartWhenAvailable>false</StartWhenAvailable><RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable><IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings><AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled><Hidden>true</Hidden><RunOnlyIfIdle>false</RunOnlyIfIdle><WakeToRun>false</WakeToRun><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>7</Priority></Settings>
              <Actions Context="Author"><Exec><Command>cmd.exe</Command><Arguments>/c rem</Arguments></Exec></Actions>
            </Task>
            """;

        if (!RustNativeCore.TryRegisterTaskFromXml(TaskName, xml, out int registerCode) || registerCode != 0)
            throw new InvalidOperationException($"RegisterTask vrátil 0x{registerCode:X8}.");

        Exception? probeFailure = null;
        string toggleEvidence = "toggle=skipped";
        string principalEvidence = "systemPrincipal=not-run";
        try
        {
            if (!RustNativeCore.TryGetTaskState(TaskName, out bool registered, out bool enabled))
                throw new InvalidOperationException("Native probe Task Scheduler nedostal odpověď.");
            if (!registered)
                throw new InvalidOperationException("Native probe nevidí právě registrovanou úlohu.");

            TaskRuntimeState viaCom = await Task.Run(
                () => TaskSchedulerComService.GetRuntimeState(TaskName, CancellationToken.None))
                .ConfigureAwait(false);
            if (viaCom.Enabled != enabled)
                throw new InvalidOperationException(
                    $"Parita stavu úlohy se liší: native={enabled} COM={viaCom.Enabled}.");

            // The guard task stays on schtasks: RegisterTask refuses a SYSTEM
            // principal written by a non-SYSTEM author, so the power plan guard
            // cannot be registered natively. Recorded, not asserted, because the
            // same call run as SYSTEM is allowed and leaves a task to clean up.
            const string PrincipalTaskName = "SpankyhoOptimizer-NativePrincipalProbe";
            string systemXml = xml
                .Replace("<UserId>" + sid + "</UserId>", "<UserId>S-1-5-18</UserId>")
                .Replace("<LogonType>InteractiveToken</LogonType>", "<LogonType>ServiceAccount</LogonType>")
                .Replace("<RunLevel>HighestAvailable</RunLevel>", "<RunLevel>Limited</RunLevel>");
            bool asked = RustNativeCore.TryRegisterTaskFromXml(PrincipalTaskName, systemXml, out int principalCode);
            if (asked && principalCode == 0)
            {
                if (!RustNativeCore.TryDeleteTask(PrincipalTaskName, out int probeDeleteCode) ||
                    probeDeleteCode != 0 || TaskSchedulerComService.TryGetTaskXml(PrincipalTaskName) is not null)
                    throw new InvalidOperationException(
                        $"Odstranění sondovací SYSTEM úlohy nebylo potvrzeno (0x{probeDeleteCode:X8}).");
            }
            principalEvidence = asked
                ? $"systemPrincipal=0x{(uint)principalCode:X8}" + (principalCode == 0 ? " cleaned=ok" : " refused")
                : "systemPrincipal=no-native";

            // SetEnabled is the same scheduler property schtasks /Change writes, so
            // the native write must show up in both readers and the tool must still
            // be able to hand the task back. Timed in one process, one build.
            var nativeWatch = System.Diagnostics.Stopwatch.StartNew();
            if (!RustNativeCore.TrySetTaskEnabled(TaskName, false, out int disableCode) || disableCode != 0)
                throw new InvalidOperationException($"SetEnabled(false) vrátil 0x{disableCode:X8}.");
            nativeWatch.Stop();
            if (!RustNativeCore.TryGetTaskState(TaskName, out _, out bool afterNativeDisable) ||
                afterNativeDisable)
                throw new InvalidOperationException("Native zakázání se neodrazilo ve stavu úlohy.");
            TaskRuntimeState comAfterDisable = await Task.Run(
                () => TaskSchedulerComService.GetRuntimeState(TaskName, CancellationToken.None))
                .ConfigureAwait(false);
            if (comAfterDisable.Enabled)
                throw new InvalidOperationException("COM vidí úlohu povolenou po native zákazu.");

            var toolWatch = System.Diagnostics.Stopwatch.StartNew();
            var toolEnable = await ProcessRunner.RunAsync(
                "schtasks.exe", $"/Change /TN \"{TaskName}\" /Enable",
                TimeSpan.FromSeconds(20), CancellationToken.None).ConfigureAwait(false);
            toolWatch.Stop();
            if (!toolEnable.Success)
                throw new InvalidOperationException("schtasks /Change /Enable selhal: " +
                    (toolEnable.StdErr + toolEnable.StdOut).Trim());
            if (!RustNativeCore.TryGetTaskState(TaskName, out _, out bool afterToolEnable) ||
                !afterToolEnable)
                throw new InvalidOperationException("Nástrojové povolení se neodrazilo ve stavu úlohy.");
            toggleEvidence =
                $"toggle nativeMs={nativeWatch.ElapsedMilliseconds} toolMs={toolWatch.ElapsedMilliseconds}";
        }
        catch (Exception ex) { probeFailure = ex; }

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
