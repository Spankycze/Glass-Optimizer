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

    private static async Task<bool> EnsureFanAgentTaskRegisteredBestEffortAsyncPhase(string exe)
    {
        try
        {
            string sid = WindowsIdentity.GetCurrent().User?.Value ?? string.Empty;
            if (sid.Length == 0) return false;
            string taskPath = @"\" + AgentTaskName;
            if (FanAgentTaskPresent(taskPath, exe))
                return true;

            string taskXml = BuildFanAgentTaskXml(exe, sid);
            // RegisterTask takes the definition directly, so the task needs no
            // temp file and no process. A refused or unsupported call still runs
            // `schtasks /Create /F /XML`, which reads that file today.
            if (RustNativeCore.TryRegisterTaskFromXml(AgentTaskName, taskXml, out int registerCode) &&
                registerCode == 0 &&
                FanAgentTaskPresent(taskPath, exe))
                return true;

            Directory.CreateDirectory(StateDirectory);
            string xmlPath = Path.Combine(StateDirectory, "fan-agent-task.xml");
            File.WriteAllText(xmlPath, taskXml, System.Text.Encoding.Unicode);
            ProcessResult result = await ProcessRunner.RunAsync(
                    "schtasks.exe",
                    $"/Create /F /TN \"{AgentTaskName}\" /XML \"{xmlPath}\"",
                    TimeSpan.FromSeconds(8),
                    CancellationToken.None,
                    logNonZeroExitAsError: false).ConfigureAwait(false);
            if (!result.Success)
            {
                LogService.Error("lianli", "Fan agent scheduled task registration failed: " +
                    (result.StdErr.Length > 0 ? result.StdErr : result.StdOut));
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            LogService.Error("lianli", "Fan agent scheduled task registration failed", ex);
            return false;
        }
    }
}

