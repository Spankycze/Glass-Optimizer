using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed record PowerPlanGuardStatus(
    string? ConfiguredGuid,
    bool LogonConfigured,
    bool BootConfigured,
    string LastResult,
    bool LastRunOk);

public static partial class PowerPlanGuardService
{

    public const string TaskName = @"\SpankyhoOptimizer-PowerPlanGuard";

    public const string BootTaskName = @"\SpankyhoOptimizer-PowerPlanGuard-Boot";

    // The guard is a mode of the installed RuntimeHost, not a staged script.
    // This literal must match `power_plan_guard::FLAG` in the Rust host: the
    // scheduled task and the ownership reader below compare it verbatim. It is a
    // private protocol of this service, so it stays out of the public API.
    internal const string GuardHostFlag = "--power-plan-guard";

    private static string GuardDataRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SpankyhoOptimizer");

    // Removed implementations: only cleanup may touch these leftovers. The CMD
    // guard ran as SYSTEM from a world-writable-by-administrators folder, so a
    // stale copy is a real risk even after the tasks are gone.
    private static string LegacyGuardScriptPath => Path.Combine(GuardDataRoot, "power-plan-guard.cmd");

    private static string LegacyPowerShellGuardScriptPath => Path.Combine(GuardDataRoot, "power-plan-guard.ps1");

    public static string GuardStatusPath => Path.Combine(
        GuardDataRoot,
        "power-plan-guard-status.log");

    // Read Task Scheduler XML from the actual Exec action, never metadata.
    // Built from the constant so the registered command and this reader can never
    // drift apart, which is exactly how the CMD guard lost its ownership proof.
    private static readonly Regex GuardHostSwitches = new(
        @"\A[ \t]*" + Regex.Escape(GuardHostFlag) + @"(?:[ \t]|\z)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Read the Exec action through the same six values the host parses.
    private const int GuardArgumentCount = 6;

    // The switch run the RETIRED guard task carried, kept only so the fallback of
    // the migration gate can still recognise it. Folded case, because cmd.exe
    // accepts /d - unlike the host flag above, which is matched exactly.
    private static readonly Regex GuardCmdSwitches = new(
        @"\A[ \t]*/D[ \t]+/S[ \t]+/C[ \t]+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // The host appends indefinitely. A UI status refresh must NOT read
    // all prior history or trust a partial final record as a successful run.
    internal const int GuardStatusTailLimitBytes = 16 * 1024;

    private const int GuardStatusLineDisplayLimitBytes = 1024;

    private static readonly Regex GuardSuccessLineRegex = new(
        @"\A\[[^\]\r\n]{1,100}\] OK guid=(?<guid>[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}) repaired=[0-9]{1,10} attempt=[1-3]\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Path of the RuntimeHost that a SYSTEM boot/logon task is allowed to run.
    // Only the installed copy qualifies: a build output or a staged per-user
    // copy is writable by its owner, so pointing a LocalSystem task at it would
    // turn the guard into a local privilege escalation.
    internal static string? GuardHostPath()
    {
        string candidate = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Spankyho Optimizer",
            "SpankyhoOptimizer.RuntimeHost.exe");
        return HardwareTelemetryBridgeService.IsTrustedSourcePath(candidate)
            ? Path.GetFullPath(candidate)
            : null;
    }

    internal static string BuildCreateArguments(string guid, bool boot)
    {
        if (!Guid.TryParse(guid, out var parsed))
            throw new ArgumentException("Power plan GUID není platný.", nameof(guid));

        string host = GuardHostPath()
            ?? throw new InvalidOperationException(
                "Power Plan guard vyžaduje nainstalovaného RuntimeHost v Program Files; registrace byla zablokována.");
        if (!IsGuardHostVersionCurrent(host, out string hostVersion))
            throw new InvalidOperationException(
                $"Power Plan guard nemá ověřenou verzi RuntimeHostu (host={hostVersion}, app={RuntimeHostStagePath.CurrentVersion}); registrace byla zablokována.");

        var adaptive = PerformanceProfilesService.GetAdaptivePowerProfile();
        return BuildCreateArguments(parsed.ToString("D"), host, boot, adaptive);
    }

    // The shape alone, with the host path supplied by the caller, so the release
    // smoke can verify the registered string without touching the live task.
    internal static string BuildCreateArguments(
        string normalizedGuid, string hostPath, bool boot,
        PerformanceProfilesService.AdaptivePowerProfile adaptive)
    {
        if (RustNativeCore.TryBuildGuardCreateArguments(
                normalizedGuid, hostPath, boot,
                adaptive.Epp, adaptive.CoreMin, adaptive.IncThreshold,
                adaptive.DecThreshold, adaptive.PerfCheckMs,
                out string nativeArgs))
            return nativeArgs;

        // schtasks splits a quoted first token into <Command> and the rest into
        // <Arguments>, so the host receives the flag and its values verbatim.
        // The old CMD task carried each value twice (decimal + hex) because a
        // batch file could not convert; the host parses decimals itself.
        string taskCommand =
            $"\"{hostPath}\" {GuardHostFlag} {normalizedGuid} " +
            $"{adaptive.Epp} {adaptive.CoreMin} " +
            $"{adaptive.IncThreshold} {adaptive.DecThreshold} {adaptive.PerfCheckMs}";

        string taskName = boot ? BootTaskName : TaskName;
        string trigger = boot ? "/SC ONSTART /DELAY 0000:15" : "/SC ONLOGON /DELAY 0000:30";
        return $"/Create /F /TN \"{taskName}\" {trigger} /RU SYSTEM /RL HIGHEST /TR \"{taskCommand.Replace("\"", "\\\"")}\"";
    }

    // A host older than this application does not know the guard flag: it would
    // fall through to the fan/AI agent mode - as LocalSystem, at every boot.
    // Require at least the version that emitted the task; a newer installed host
    // still understands the flag, so an upgraded host is not a reason to stop
    // protecting the plan.
    internal static bool IsGuardHostVersionCurrent(string hostPath, out string hostVersion)
    {
        hostVersion = string.Empty;
        try
        {
            hostVersion = FileVersionInfo.GetVersionInfo(hostPath).FileVersion ?? string.Empty;
            if (RustNativeCore.TryIsGuardHostVersionCurrent(
                    hostVersion, RuntimeHostStagePath.CurrentVersion, out bool nativeCurrent))
                return nativeCurrent;
            // Compare Major/Minor/Build only: the resource carries a fourth part
            // the assembly version does not, and a -1 revision would otherwise
            // rank below 17.x.y.0 and refuse a matching host.
            if (!Version.TryParse(hostVersion, out var host)) return false;
            if (!Version.TryParse(RuntimeHostStagePath.CurrentVersion, out var app)) return false;
            return host.Major > app.Major ||
                (host.Major == app.Major &&
                 (host.Minor > app.Minor ||
                  (host.Minor == app.Minor && host.Build >= app.Build)));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException
                                      || ex is IOException || ex is UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Automatic ONLOGON/ONSTART tasks execute as SYSTEM, so the binary they
    // point at must be the installed one and must be reachable through no
    // reparse point. Attribute checks narrow the risk; they cannot make a
    // concurrent filesystem change by another principal transactional.
    internal static void EnsureGuardHostMayBeRun()
    {
        string host = GuardHostPath()
            ?? throw new InvalidOperationException(
                "Power Plan guard není nainstalován v Program Files; operace bylo zablokována.");
        EnsureGuardHostPathSafe(host);
        if (!IsGuardHostVersionCurrent(host, out string hostVersion))
            throw new InvalidOperationException(
                $"Power Plan guard má zastaralý RuntimeHost (host={hostVersion}, app={RuntimeHostStagePath.CurrentVersion}); operace bylo zablokována.");
    }
}
