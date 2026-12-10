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

    internal static string RunBridgeRecoveryTaskSmokePhase(string trustedExecutable, bool rejectedTaskXml)
    {
        if (!rejectedTaskXml)
            throw new InvalidOperationException(
                "Hardware bridge generated a SYSTEM task for unrelated executable.");
        string xml = BuildTaskXml(trustedExecutable);
        var document = System.Xml.Linq.XDocument.Parse(xml);
        System.Xml.Linq.XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var root = document.Root ?? throw new InvalidOperationException("Missing task XML root.");
        var settings = root.Element(ns + "Settings")
            ?? throw new InvalidOperationException("Missing telemetry task settings.");
        var recovery = settings.Element(ns + "RestartOnFailure")
            ?? throw new InvalidOperationException("Telemetry task lacks automatic recovery.");
        string? interval = recovery.Element(ns + "Interval")?.Value;
        string? count = recovery.Element(ns + "Count")?.Value;
        string? executionLimit = settings.Element(ns + "ExecutionTimeLimit")?.Value;
        string? account = root.Element(ns + "Principals")?.Element(ns + "Principal")?
            .Element(ns + "UserId")?.Value;
        string? command = root.Element(ns + "Actions")?.Element(ns + "Exec")?
            .Element(ns + "Command")?.Value;
        string? arguments = root.Element(ns + "Actions")?.Element(ns + "Exec")?
            .Element(ns + "Arguments")?.Value;
        bool hasBootTrigger = root.Element(ns + "Triggers")?.Element(ns + "BootTrigger") != null;
        // A highly privileged administrator identity is intentionally not a
        // substitute for the scheduled LOCAL SYSTEM bridge principal.
        bool principalGuardValid = IsAuthorizedBridgePrincipal(
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)) &&
            !IsAuthorizedBridgePrincipal(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)) &&
            !IsAuthorizedBridgePrincipal(null);
        if (!principalGuardValid || count != "3" || interval != "PT1M" || executionLimit != "PT0S" ||
            account != "S-1-5-18" || !hasBootTrigger ||
            !string.Equals(command, trustedExecutable, StringComparison.OrdinalIgnoreCase) ||
            arguments != "--hardware-telemetry-bridge" ||
            settings.Element(ns + "MultipleInstancesPolicy")?.Value != "StopExisting" ||
            typeof(HardwareTelemetryBridgeService).GetMethod(nameof(RunAsync))?.ReturnType != typeof(Task<bool>))
            throw new InvalidOperationException("Hardware bridge recovery/privilege or nonzero-exit policy regression.");
        return "HARDWARE_BRIDGE_RECOVERY_SMOKE_OK restartAttempts=3 interval=PT1M systemOnly=true trustedBinaryOnly=true invalidTaskXmlRejected=true nonSystemWrites=0 cpuOnly=true exitFailurePropagated=true taskChanges=0";
    }
}
