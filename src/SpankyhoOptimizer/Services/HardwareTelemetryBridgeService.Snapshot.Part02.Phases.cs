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

    private static bool EnsureRegisteredVerifyPhase(string? current, string expected)
    {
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
                return true;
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
                return true;
                }
            }
        }
        return false;
    }

    private static (bool Handled, bool Created) EnsureRegisteredRegisterPhase(string trustedHostPath, string expected)
    {
        bool createdThisCall = false;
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
                    return (true, createdThisCall);
                }
            }

            // Task Scheduler registration already succeeded. A failure to
            // persist our optimization stamp must not prevent starting a
            // freshly registered bridge; next pass can retry the stamp.
                createdThisCall = true;
            TryWriteRegistrationStamp(() => File.WriteAllText(RegistrationPath, expected));
        return (false, createdThisCall);
    }
}

