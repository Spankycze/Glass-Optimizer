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

    private static (string TaskName, string Xml, string Sid, int RegisterCode) RunTaskMutationRegisterPhase()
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
        return (TaskName, xml, sid, registerCode);
    }

    private static async Task<(Exception? ProbeFailure, string ToggleEvidence, string PrincipalEvidence)> RunTaskMutationProbePhaseAsync(string TaskName, string xml, string sid)
    {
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
        return (probeFailure, toggleEvidence, principalEvidence);
    }
}

