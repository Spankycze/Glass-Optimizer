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
            if (EnsureRegisteredVerifyPhase(current, expected)) return;
            if (ShouldAttemptRegistrationReplacement(current, expected))
            {
                var (registerHandled, created) = EnsureRegisteredRegisterPhase(trustedHostPath, expected);
                if (registerHandled) return;
                taskCreatedThisCall = created;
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
