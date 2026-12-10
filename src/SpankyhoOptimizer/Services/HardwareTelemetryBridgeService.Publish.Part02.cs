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
    // Real temp-directory atomic rename, injected transient denial and
    // persistent failure. No Program Files, scheduled task, sensor, driver
    // or elevated hardware access. Called in full-smoke only.
    internal static string RunBridgeSnapshotAtomicRetrySmoke()
    {
        var (folder, source, destination) = RunBridgeAtomicFixturePhase();
        try
        {
            return RunBridgeAtomicRetryPhase(source, destination);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static string? ExpectedCurrentRegistration()
    {
        try
        {
            string? currentPath = Environment.ProcessPath;
            return string.IsNullOrWhiteSpace(currentPath)
                ? null : RegistrationValue(currentPath);
        }
        catch { return null; }
    }

    private static bool RegistrationMatchesExpected(string? expectedRegistration)
    {
        try
        {
            if (expectedRegistration == null) return true;
            // Deliberately re-read the registration file each cycle. A newly
            // registered bridge must replace this process without delay. One
            // open answers existence and content; the separate File.Exists was
            // a second syscall on every two-second tick.
            return RegistrationMatchesValue(
                File.ReadAllText(RegistrationPath).Trim(), expectedRegistration);
        }
        catch { return true; }
    }

    // Explicit gate keeps privileged task execution fail-closed when Task Scheduler
    // denies visibility or a task cannot be verified. The registration stamp
    // cannot override this requirement.
    internal static string? TryReadRegistrationStamp(Func<string> read)
    {
        try { return read().Trim(); }
        catch (IOException ex)
        {
            LogService.Error("hardware", "Hardware bridge stamp read failed", ex);
            return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            LogService.Error("hardware", "Hardware bridge stamp read access denied", ex);
            return null;
        }
    }

    internal static bool TryWriteRegistrationStamp(Action write)
    {
        try
        {
            write();
            return true;
        }
        catch (IOException ex)
        {
            LogService.Error("hardware", "Hardware bridge stamp write failed", ex);
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            LogService.Error("hardware", "Hardware bridge stamp access denied", ex);
            return false;
        }
    }

    // Null represents an unreadable stamp, not an absent stamp. Never replace
    // a protected SYSTEM task on uncertain local registration evidence.
    internal static bool ShouldAttemptRegistrationReplacement(string? current, string expected) =>
        RustNativeCore.TryTelemetryBridgeShouldAttemptRegistrationReplacement(
            current, expected, out bool shouldAttempt)
            ? shouldAttempt
            : current != null && !string.Equals(current, expected, StringComparison.OrdinalIgnoreCase);

    internal static bool ShouldStartVerifiedTask(bool querySucceeded) =>
        RustNativeCore.TryTelemetryBridgeEvaluateTaskGate(
            taskCreatedThisCall: false, querySucceeded: querySucceeded, stopSucceeded: false,
            out int gateMask)
            ? (gateMask & RustNativeCore.TelemetryBridgeGateStartVerifiedTask) != 0
            : querySucceeded;

    // A successful Create in this invocation already verified task registration.
    // A pre-existing task must still pass the read-only query before Run.
    internal static bool ShouldQueryBeforeBridgeStart(bool taskCreatedThisCall) =>
        RustNativeCore.TryTelemetryBridgeEvaluateTaskGate(
            taskCreatedThisCall: taskCreatedThisCall, querySucceeded: false, stopSucceeded: false,
            out int gateMask)
            ? (gateMask & RustNativeCore.TelemetryBridgeGateQueryBeforeStart) != 0
            : !taskCreatedThisCall;

    // Require both an authoritative task query and a successful stop before
    // replacing any privileged task definition.
    internal static bool ShouldReplaceVerifiedTask(bool querySucceeded, bool stopSucceeded) =>
        RustNativeCore.TryTelemetryBridgeEvaluateTaskGate(
            taskCreatedThisCall: false, querySucceeded: querySucceeded, stopSucceeded: stopSucceeded,
            out int gateMask)
            ? (gateMask & RustNativeCore.TelemetryBridgeGateReplaceVerifiedTask) != 0
            : querySucceeded && stopSucceeded;

    internal static bool RegistrationMatchesValue(string actual, string expected) =>
        RustNativeCore.TryTelemetryBridgeRegistrationMatches(actual, expected, out bool matches)
            ? matches
            : string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);

    // Read-only measured comparison of the original two-second bridge
    // identity checks and caching them once at bridge initialization.
    // Registration is *not* cached: the process still notices upgrades
    // on its very next sample. This test never writes to Program Files.
    internal static string RunBridgeIdentityReuseSmoke()
    {
        return RunBridgeIdentityReuseSmokePhase();
    }

    private static string RegistrationValue(string runtimeHostPath) =>
        CurrentVersion() + "|" + Path.GetFullPath(runtimeHostPath);

    private static string CurrentVersion() => ProcessAssemblyVersion;

    private static bool IsCurrentProcessElevated()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity)
                .IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}
