using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class PowerPlanGuardService
{

    internal static bool RunGuardHost198SmokePhase(string staged)
    {
        if (HardwareTelemetryBridgeService.IsTrustedSourcePath(staged) ||
            HardwareTelemetryBridgeService.IsTrustedSourcePath(
                Path.Combine(Path.GetTempPath(), "SpankyhoOptimizer.RuntimeHost.exe")) ||
            HardwareTelemetryBridgeService.IsTrustedSourcePath(
                Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.ProgramFiles), "OtherVendor",
                    "SpankyhoOptimizer.RuntimeHost.exe")))
            return false;
        if (IsGuardHostVersionCurrent(
                Path.Combine(Environment.SystemDirectory, "cmd.exe"), out _))
            return false;
        if (IsGuardHostVersionCurrent(
                Path.Combine(Path.GetTempPath(), "spanky-absent-host-smoke.exe"), out _))
            return false;
        // The path rule must fail closed for a directory and for a missing file
        // instead of treating either as an executable host.
        bool directoryRejected = false, missingRejected = false;
        try { EnsureGuardHostPathSafe(Environment.GetFolderPath(Environment.SpecialFolder.Windows)); }
        catch (InvalidOperationException) { directoryRejected = true; }
        try { EnsureGuardHostPathSafe(Path.Combine(Path.GetTempPath(), "spanky-absent-host-smoke.exe")); }
        catch (InvalidOperationException) { missingRejected = true; }
        return directoryRejected && missingRejected;
    }
}
