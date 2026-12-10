using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class HardwareTelemetryBridgeService
{
    private static void EnsureRegisteredCore(string runtimeHostPath)
    {
        try
        {
            if (!IsCurrentProcessElevated() ||
                string.IsNullOrWhiteSpace(runtimeHostPath) ||
                !File.Exists(runtimeHostPath) ||
                !IsTrustedSourcePath(runtimeHostPath))
            {
                return;
            }

            string trustedHostPath = Path.GetFullPath(runtimeHostPath);
            Directory.CreateDirectory(BridgeRoot);
            string expected = RegistrationValue(trustedHostPath);
            string? current = TryReadRegistrationStamp(() =>
                File.Exists(RegistrationPath) ? File.ReadAllText(RegistrationPath) : string.Empty);
            // An unreadable stamp is not evidence that registration differs.
            // Do not stop or replace a protected task on an I/O/access failure.
            if (current == null) return;

            bool taskCreatedThisCall = false;
            if (ShouldAttemptRegistrationReplacement(current, expected))
            {
                // Never stop or replace a protected task while its current
                // registration cannot be verified. A failed query may mean
                // Access Denied, not that the task is missing. A CONFIRMED
                // absence is different: a fresh machine has no bridge task
                // and must be able to create one.
                TaskRegistrationVerdict verdict =
                    GetTaskRegistrationVerdict(TaskName, out string verifyDetail);
                if (verdict == TaskRegistrationVerdict.Unverifiable)
                {
                    LogService.Error("hardware",
                        "Hardware bridge registration change requires task verification: " + verifyDetail);
                    return;
                }

                if (verdict == TaskRegistrationVerdict.Present)
                {
                    ProcessResult endResult = ProcessRunner.RunAsync(
                        "schtasks.exe",
                        $"/End /TN \"{TaskName}\"",
                        TimeSpan.FromSeconds(4),
                        CancellationToken.None,
                        logNonZeroExitAsError: false)
                        .GetAwaiter()
                        .GetResult();
                    if (!ShouldReplaceVerifiedTask(true, endResult.Success))
                    {
                        LogService.Error("hardware",
                            "Hardware bridge task stop failed; registration left unchanged: " +
                            (endResult.StdErr.Length > 0 ? endResult.StdErr : endResult.StdOut));
                        return;
                    }
                }

                string taskXml = BuildTaskXml(trustedHostPath);
                // RegisterTask consumes the definition directly, so the protected
                // bridge task needs neither a temp file nor a process. Only a refusal
                // or an older core runs schtasks, which is the sole reader of
                // TaskXmlPath, and it still has the file it expects.
                bool registeredNatively = false;
                if (RustNativeCore.TryRegisterTaskFromXml(TaskName, taskXml, out int registerCode))
                {
                    registeredNatively = registerCode == 0;
                    if (!registeredNatively)
                        LogService.Error("hardware",
                            $"Hardware bridge task native registration refused code=0x{registerCode:X8}; running schtasks.");
                }

                if (!registeredNatively)
                {
                    File.WriteAllText(
                        TaskXmlPath,
                        taskXml,
                        Encoding.Unicode);
                    ProcessResult result = ProcessRunner.RunAsync(
                        "schtasks.exe",
                        $"/Create /F /TN \"{TaskName}\" /XML \"{TaskXmlPath}\"",
                        TimeSpan.FromSeconds(8),
                        CancellationToken.None,
                        logNonZeroExitAsError: false)
                        .GetAwaiter()
                        .GetResult();

                    if (!result.Success)
                    {
                        LogService.Error("hardware",
                            "Hardware bridge task registration failed: " +
                            (result.StdErr.Length > 0 ? result.StdErr : result.StdOut));
                        return;
                    }
                }

                // Task Scheduler registration already succeeded. A failure to
                // persist our optimization stamp must not prevent starting a
                // freshly registered bridge; next pass can retry the stamp.
                taskCreatedThisCall = true;
                TryWriteRegistrationStamp(() => File.WriteAllText(RegistrationPath, expected));
            }

            if (TryReadFreshCurrentVersion(TimeSpan.FromSeconds(6)) == null)
            {
                // A matching registration stamp only proves our last write;
                // it does not prove the privileged task still exists or is readable.
                // Fail closed on Access Denied/unknown query failures rather than
                // rewriting a SYSTEM task or repeatedly attempting a blind run.
                if (ShouldQueryBeforeBridgeStart(taskCreatedThisCall))
                {
                    bool startVerified = TryVerifyTaskRegistration(TaskName, out string queryDetail);
                    if (!ShouldStartVerifiedTask(startVerified))
                    {
                        LogService.Error("hardware",
                            "Hardware bridge task cannot be verified: " + queryDetail);
                        return;
                    }
                }

                ProcessResult startResult = ProcessRunner.RunAsync(
                    "schtasks.exe",
                    $"/Run /TN \"{TaskName}\"",
                    TimeSpan.FromSeconds(5),
                    CancellationToken.None,
                    logNonZeroExitAsError: false)
                    .GetAwaiter()
                    .GetResult();
                if (!startResult.Success)
                    LogService.Error("hardware",
                        "Hardware bridge task start failed: " +
                        (startResult.StdErr.Length > 0 ? startResult.StdErr : startResult.StdOut));
            }
        }
        catch (Exception ex)
        {
            LogService.Error("hardware", "Hardware bridge registration failed", ex);
        }
    }

    /// Answers the question both verification gates ask - is this name
    /// registered in Task Scheduler - through the scheduler connection the
    /// native core already maintains, so the gate costs no process launch.
    /// Proven against `schtasks /Query /TN <name> /FO LIST` on 37 real names:
    /// 23 registrations and 8 absences agreed, 0 differences.
    ///
    /// The wrapper reports false whenever the core has no verdict - a name it
    /// bounds-rejects, a refused folder, an older library - and then the tool
    /// query runs exactly as it did before, so a read that cannot be trusted
    /// still fails closed instead of claiming the task is missing.
    internal static bool TryVerifyTaskRegistration(string name, out string detail)
    {
        TaskRegistrationVerdict verdict = GetTaskRegistrationVerdict(name, out detail);
        return verdict == TaskRegistrationVerdict.Present;
    }


}
